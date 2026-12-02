using System.Windows;

using Windows.Win32;
using Windows.Win32.Foundation;

using OrionClient.UI.Elements.Dialogs;
using OrionClient.Enums;

namespace OrionClient
{
    public static class LaunchHandler
    {
        public static void ProcessNextAction(NextAction action, bool isUnfinishedInstall = false)
        {
            const string LOG_IDENT = "LaunchHandler::ProcessNextAction";

            switch (action)
            {
                case NextAction.LaunchSettings:
                    App.Logger.WriteLine(LOG_IDENT, "Opening settings");
                    LaunchSettings();
                    break;

                case NextAction.LaunchRoblox:
                    App.Logger.WriteLine(LOG_IDENT, "Opening Roblox");
                    LaunchRoblox(LaunchMode.Player);
                    break;

                case NextAction.LaunchRobloxStudio:
                    App.Logger.WriteLine(LOG_IDENT, "Opening Roblox Studio");
                    LaunchRoblox(LaunchMode.Studio);
                    break;

                default:
                    App.Logger.WriteLine(LOG_IDENT, "Closing");
                    App.Terminate(isUnfinishedInstall ? ErrorCode.ERROR_INSTALL_USEREXIT : ErrorCode.ERROR_SUCCESS);
                    break;
            }
        }

        public static void ProcessLaunchArgs()
        {
            const string LOG_IDENT = "LaunchHandler::ProcessLaunchArgs";

            if (App.LaunchSettings.UninstallFlag.Active)
            {
                App.Logger.WriteLine(LOG_IDENT, "Opening uninstaller");
                LaunchUninstaller();
            }
            else if (App.LaunchSettings.MenuFlag.Active)
            {
                App.Logger.WriteLine(LOG_IDENT, "Opening settings");
                LaunchSettings();
            }
            else if (App.LaunchSettings.WatcherFlag.Active)
            {
                App.Logger.WriteLine(LOG_IDENT, "Opening watcher");
                LaunchWatcher();
            }
            else if (App.LaunchSettings.MutexHolderFlag.Active)
            {
                App.Logger.WriteLine(LOG_IDENT, "Opening multi-instance mutex holder");
                LaunchMultiInstanceLock();
            }
            else if (App.LaunchSettings.BackgroundUpdaterFlag.Active)
            {
                App.Logger.WriteLine(LOG_IDENT, "Opening background updater");
                LaunchBackgroundUpdater();
            }
            else if (App.LaunchSettings.RobloxLaunchMode != LaunchMode.None)
            {
                App.Logger.WriteLine(LOG_IDENT, $"Opening bootstrapper ({App.LaunchSettings.RobloxLaunchMode})");
                LaunchRoblox(App.LaunchSettings.RobloxLaunchMode);
            }
            else if (!App.LaunchSettings.QuietFlag.Active)
            {
                if (App.Settings.Prop.OpenDashboardOnStartup)
                {
                    App.Logger.WriteLine(LOG_IDENT, "Opening dashboard");
                    LaunchSettings();
                }
                else
                {
                    App.Logger.WriteLine(LOG_IDENT, "Opening menu");
                    LaunchMenu();
                }
            }
            else
            {
                App.Logger.WriteLine(LOG_IDENT, "Closing - quiet flag active");
                App.Terminate();
            }
        }

        public static void LaunchInstaller()
        {
            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
            using var interlock = new InterProcessLock("Installer");

            if (!interlock.IsAcquired)
            {
                Frontend.ShowMessageBox(Strings.Dialog_AlreadyRunning_Installer, MessageBoxImage.Stop);
                App.Terminate();
                return;
            }

            if (App.LaunchSettings.UninstallFlag.Active)
            {
                Frontend.ShowMessageBox(Strings.Bootstrapper_FirstRunUninstall, MessageBoxImage.Error);
                App.Terminate(ErrorCode.ERROR_INVALID_FUNCTION);
                return;
            }

            if (App.LaunchSettings.QuietFlag.Active)
            {
                var installer = new Installer();

                if (!installer.CheckInstallLocation())
                    App.Terminate(ErrorCode.ERROR_INSTALL_FAILURE);

                installer.DoInstall();

                interlock.Dispose();

                ProcessLaunchArgs();
            }
            else
            {
#if QA_BUILD
                Frontend.ShowMessageBox("You are about to install a QA build of OrionClient. The red window border indicates that this is a QA build.\n\nQA builds are handled completely separately of your standard installation, like a virtual environment.", MessageBoxImage.Information);
#endif

                new LanguageSelectorDialog().ShowDialog();

                var installer = new UI.Elements.Installer.MainWindow();
                installer.ShowDialog();

                interlock.Dispose();

                ProcessNextAction(installer.CloseAction, !installer.Finished);
            }

        }

        public static void LaunchUninstaller()
        {
            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
            using var interlock = new InterProcessLock("Uninstaller");

            if (!interlock.IsAcquired)
            {
                Frontend.ShowMessageBox(Strings.Dialog_AlreadyRunning_Uninstaller, MessageBoxImage.Stop);
                App.Terminate();
                return;
            }

            bool confirmed = false;
            bool keepData = true;

            if (App.LaunchSettings.QuietFlag.Active)
            {
                confirmed = true;
            }
            else
            {
                var dialog = new UninstallerDialog();
                dialog.ShowDialog();

                confirmed = dialog.Confirmed;
                keepData = dialog.KeepData;
            }

            if (!confirmed)
            {
                App.Terminate();
                return;
            }

            Installer.DoUninstall(keepData);

            Frontend.ShowMessageBox(Strings.Bootstrapper_SuccessfullyUninstalled, MessageBoxImage.Information);

            App.Terminate();
        }

        public static void LaunchSettings()
        {
            const string LOG_IDENT = "LaunchHandler::LaunchSettings";

            using var interlock = new InterProcessLock("Settings", TimeSpan.FromSeconds(3));

            if (interlock.IsAcquired)
            {
                bool showAlreadyRunningWarning = Process.GetProcessesByName(App.ProjectName).Length > 1;

                var window = new UI.Elements.Settings.MainWindow(showAlreadyRunningWarning);
                UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(300);

                window.ShowDialog();
            }
            else
            {
                UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
                App.Logger.WriteLine(LOG_IDENT, "Found an already existing menu window");

                var process = Utilities.GetProcessesSafe().Where(x => x.MainWindowTitle == "OrionClient" || x.MainWindowTitle == Strings.Menu_Title || (x.ProcessName == App.ProjectName && x.MainWindowHandle != IntPtr.Zero)).FirstOrDefault();

                if (process is not null)
                    PInvoke.SetForegroundWindow((HWND)process.MainWindowHandle);

                App.Terminate();
            }
        }

        public static void LaunchMenu()
        {
            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
            var dialog = new LaunchMenuDialog();
            dialog.ShowDialog();

            ProcessNextAction(dialog.CloseAction);
        }

        public static bool EnsureMultiInstanceProtection(bool promptToCloseUnprotected = false)
        {
            const string LOG_IDENT = "LaunchHandler::EnsureMultiInstanceProtection";

            if (!App.Settings.Prop.MultiInstanceLaunching)
                return true;

            if (EventWaitHandle.TryOpenExisting("OrionClient-MultiInstanceReady", out var existingEv))
            {
                using (existingEv)
                {
                    if (existingEv.WaitOne(0))
                        return true;
                }
            }

            try
            {
                using var readyEv = new EventWaitHandle(false, EventResetMode.ManualReset, "OrionClient-MultiInstanceReady");

                Process.Start(new ProcessStartInfo
                {
                    FileName = Paths.Process,
                    Arguments = "-mutexholder",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });

                readyEv.WaitOne(TimeSpan.FromSeconds(5));
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, $"Failed to start mutex holder: {ex.Message}");
            }

            return true;
        }

        private static long _lastDetachedLaunchTicks;
        private static long? _lastDetachedLaunchUserId;

        /// <summary>
        /// Spawns a separate OrionClient bootstrapper process to launch Roblox without closing the dashboard window.
        /// </summary>
        public static bool LaunchRobloxDetached(long? accountUserId = null, string? robloxUrl = null)
        {
            const string LOG_IDENT = "LaunchHandler::LaunchRobloxDetached";

            var manager = new Features.AccountSwitcher.AccountManager();
            long? targetUserId = accountUserId ?? manager.ActiveUserId;

            long nowTicks = Environment.TickCount64;
            if (nowTicks - Interlocked.Read(ref _lastDetachedLaunchTicks) < 3000 &&
                _lastDetachedLaunchUserId == targetUserId)
            {
                App.Logger.WriteLine(LOG_IDENT, $"Debounced duplicate launch request for account {targetUserId}");
                return false;
            }
            Interlocked.Exchange(ref _lastDetachedLaunchTicks, nowTicks);
            _lastDetachedLaunchUserId = targetUserId;

            if (!EnsureMultiInstanceProtection(promptToCloseUnprotected: true))
                return false;

            if (accountUserId.HasValue && !manager.SwitchAccount(accountUserId.Value))
            {
                Frontend.ShowMessageBox("Failed to load saved cookie for this account.", MessageBoxImage.Warning);
                return false;
            }

            var argsList = new List<string>();
            if (!string.IsNullOrWhiteSpace(robloxUrl))
                argsList.Add($"\"{robloxUrl}\"");
            else
                argsList.Add("-player");

            if (App.Settings.Prop.MultiInstanceLaunching)
                argsList.Add("-multi");

            if (targetUserId.HasValue && targetUserId.Value > 0)
                argsList.Add($"-account {targetUserId.Value}");

            string args = string.Join(" ", argsList);

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = Paths.Process,
                    Arguments = args,
                    UseShellExecute = false
                });
                App.Logger.WriteLine(LOG_IDENT, $"Spawned detached launch process: {args}");
                return true;
            }
            catch (Exception ex)
            {
                App.Logger.WriteException(LOG_IDENT, ex);
                Frontend.ShowMessageBox($"Failed to launch Roblox: {ex.Message}", MessageBoxImage.Error);
                return false;
            }
        }

        /// <summary>
        /// Spawns a separate OrionClient bootstrapper process to launch or download/update Roblox Studio.
        /// </summary>
        public static bool LaunchRobloxStudioDetached(string? launchArgs = null)
        {
            const string LOG_IDENT = "LaunchHandler::LaunchRobloxStudioDetached";

            UI.Elements.Dialogs.SplashScreenDialog.ShowSplash("Launching Roblox Studio...");

            string args = string.IsNullOrWhiteSpace(launchArgs) ? "-studio" : $"-studio \"{launchArgs}\"";

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = Paths.Process,
                    Arguments = args,
                    UseShellExecute = false
                });
                App.Logger.WriteLine(LOG_IDENT, $"Spawned detached Studio launch process: {args}");
                return true;
            }
            catch (Exception ex)
            {
                App.Logger.WriteException(LOG_IDENT, ex);
                Frontend.ShowMessageBox($"Failed to launch Roblox Studio: {ex.Message}", MessageBoxImage.Error);
                return false;
            }
        }

        public static void LaunchRoblox(LaunchMode launchMode)
        {
            const string LOG_IDENT = "LaunchHandler::LaunchRoblox";

            if (launchMode == LaunchMode.None)
                throw new InvalidOperationException("No Roblox launch mode set");

            Utility.WindowsRegistry.CleanUpRobloxAutoStartup();

            if (!File.Exists(Path.Combine(Paths.System, "mfplat.dll")))
            {
                Frontend.ShowMessageBox(Strings.Bootstrapper_WMFNotFound, MessageBoxImage.Error);

                if (!App.LaunchSettings.QuietFlag.Active)
                    Utilities.ShellExecute("https://support.microsoft.com/en-us/topic/media-feature-pack-list-for-windows-n-editions-c1c6fffa-d052-8338-7a79-a4bb980a700a");

                App.Terminate(ErrorCode.ERROR_FILE_NOT_FOUND);
            }

            if (App.Settings.Prop.ConfirmLaunches && !App.Settings.Prop.MultiInstanceLaunching && !App.LaunchSettings.MultiFlag.Active && Mutex.TryOpenExisting("ROBLOX_singletonMutex", out var singletonMutex))
            {
                using (singletonMutex)
                {
                    var result = Frontend.ShowMessageBox(Strings.Bootstrapper_ConfirmLaunch, MessageBoxImage.Warning, MessageBoxButton.YesNo);

                    if (result != MessageBoxResult.Yes)
                    {
                        App.Terminate();
                        return;
                    }
                }
            }

            App.Logger.WriteLine(LOG_IDENT, "Initializing bootstrapper");
            App.Bootstrapper = new Bootstrapper(launchMode);
            IBootstrapperDialog? dialog = null;

            if (!App.LaunchSettings.QuietFlag.Active)
            {
                string splashMsg = (launchMode == LaunchMode.Studio || launchMode == LaunchMode.StudioAuth)
                    ? "Launching Roblox Studio..."
                    : "Launching Roblox...";
                UI.Elements.Dialogs.SplashScreenDialog.ShowSplash(splashMsg);

                App.Logger.WriteLine(LOG_IDENT, "Initializing bootstrapper dialog");
                dialog = App.Settings.Prop.BootstrapperStyle.GetNew();
                App.Bootstrapper.Dialog = dialog;
                dialog.Bootstrapper = App.Bootstrapper;
            }

            Task.Run(App.Bootstrapper.Run).ContinueWith(t =>
            {
                App.Logger.WriteLine(LOG_IDENT, "Bootstrapper task has finished");

                if (t.IsFaulted)
                {
                    App.Logger.WriteLine(LOG_IDENT, "An exception occurred when running the bootstrapper");

                    if (t.Exception is not null)
                        App.FinalizeExceptionHandling(t.Exception);
                }

                App.Terminate();
            });

            dialog?.ShowBootstrapper();

            App.Logger.WriteLine(LOG_IDENT, "Exiting");
        }

        public static void LaunchWatcher()
        {
            const string LOG_IDENT = "LaunchHandler::LaunchWatcher";

            var watcher = new Watcher();

            Task.Run(watcher.Run).ContinueWith(t =>
            {
                App.Logger.WriteLine(LOG_IDENT, "Watcher task has finished");

                watcher.Dispose();

                if (t.IsFaulted)
                {
                    App.Logger.WriteLine(LOG_IDENT, "An exception occurred when running the watcher");

                    if (t.Exception is not null)
                        App.FinalizeExceptionHandling(t.Exception);
                }

                App.Terminate();
            });
        }

        public static void LaunchMultiInstanceLock()
        {
            // Dedicated diagnostic file (the shared logger goes into NoWriteMode when several OrionClient
            // processes start at once, so the holder's own log lines get dropped — this never does).
            string diagPath;
            try { diagPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrionClient", "Logs", "mutexholder-diag.log"); }
            catch { diagPath = Path.Combine(Path.GetTempPath(), "orionclient-mutexholder.log"); }
            void Diag(string m) { try { File.AppendAllText(diagPath, $"{Environment.TickCount} | {m}\r\n"); } catch { } }

            Diag("=== holder process started ===");

            // Singleton: only one holder should exist at a time (across concurrent launches).
            using var interlock = new InterProcessLock("MultiInstanceMutex");
            if (!interlock.IsAcquired)
            {
                // Another holder already owns ROBLOX_singletonMutex — just unblock the bootstrapper.
                try { using var ev = new EventWaitHandle(false, EventResetMode.ManualReset, "OrionClient-MultiInstanceReady"); ev.Set(); } catch { }
                Diag("another holder already owns the IPL -> signalled ready and exit (normal for 2nd+ launch)");
                App.Terminate();
                return;
            }

            Mutex? mutex = null;
            EventWaitHandle? singletonEvent = null;
            Mutex? globalMutex = null;
            EventWaitHandle? globalEvent = null;
            EventWaitHandle? ready = null;

            try
            {
                // First, detach any singleton handles currently held by any running Roblox process
                // so they cannot kill subsequent launching accounts.
                try
                {
                    int closed = Utility.RobloxHandleCloser.CloseSingletonHandles();
                    Diag($"Initial handle scan closed {closed} handle(s)");
                }
                catch (Exception ex)
                {
                    Diag($"Handle closer exception: {ex.Message}");
                }

                // Own ROBLOX_singletonMutex and ROBLOX_singletonEvent from a NON-Roblox process BEFORE any client starts,
                // so no Roblox client owns it and all accounts coexist.
                mutex = new Mutex(true, "ROBLOX_singletonMutex", out bool created);
                bool owned = created;
                if (!created)
                {
                    try { owned = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
                    catch (AbandonedMutexException) { owned = true; Diag("acquired abandoned mutex"); }

                    if (!owned)
                    {
                        // Try closing remote handles again and re-acquire
                        Utility.RobloxHandleCloser.CloseSingletonHandles();
                        try { owned = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
                        catch (AbandonedMutexException) { owned = true; }
                    }
                }
                Diag($"ROBLOX_singletonMutex created={created} owned={owned}");

                try { singletonEvent = new EventWaitHandle(false, EventResetMode.ManualReset, "ROBLOX_singletonEvent"); } catch { }
                try { globalMutex = new Mutex(true, "Global\\ROBLOX_singletonMutex"); } catch { }
                try { globalEvent = new EventWaitHandle(false, EventResetMode.ManualReset, "Global\\ROBLOX_singletonEvent"); } catch { }

                // Tell the launching bootstrapper the mutex is owned; keep the handle open so the
                // event stays set for later launches while this holder lives.
                ready = new EventWaitHandle(false, EventResetMode.ManualReset, "OrionClient-MultiInstanceReady");
                ready.Set();
                Diag("signalled ready");

                // Wait up to 30s for a client or Dashboard confirmation
                for (int i = 0; i < 30 && !IsAnyRobloxRunning() && !IsDashboardOrLauncherRunning(); i++)
                    Thread.Sleep(1000);
                Diag($"initial grace done, robloxRunning={IsAnyRobloxRunning()}, dashboardOpen={IsDashboardOrLauncherRunning()}");

                int goneStreak = 0;
                int tickCounter = 0;
                // Keep alive as long as Roblox or OrionClient launcher/dashboard is open,
                // plus a 60-second grace streak (30 * 2000ms) after both close.
                while (goneStreak < 30)
                {
                    bool keepAlive = IsAnyRobloxRunning() || IsDashboardOrLauncherRunning();
                    goneStreak = keepAlive ? 0 : goneStreak + 1;

                    // Every ~6 seconds while Roblox is running, ensure no client has opened singleton handles
                    tickCounter++;
                    if (tickCounter % 3 == 0 && IsAnyRobloxRunning())
                    {
                        try { Utility.RobloxHandleCloser.CloseSingletonHandles(); } catch { }
                    }

                    Thread.Sleep(2000);
                }
                Diag("no clients or dashboard for ~60s -> releasing singleton mutex");
            }
            catch (Exception ex)
            {
                Diag("error: " + ex.Message);
            }
            finally
            {
                try { mutex?.ReleaseMutex(); } catch { }
                mutex?.Dispose();
                singletonEvent?.Dispose();
                try { globalMutex?.ReleaseMutex(); } catch { }
                globalMutex?.Dispose();
                globalEvent?.Dispose();
                ready?.Dispose();
            }

            Diag("=== holder process exiting ===");
            App.Terminate();
        }

        private static bool IsDashboardOrLauncherRunning()
        {
            try
            {
                int myPid = Environment.ProcessId;
                var procs = Process.GetProcessesByName(App.ProjectName);
                try
                {
                    if (procs.Any(p => p.Id != myPid))
                        return true;
                }
                finally
                {
                    foreach (var p in procs) p.Dispose();
                }
            }
            catch { }
            return false;
        }

        private static bool IsSettingsDashboardRunning() => IsDashboardOrLauncherRunning();

        private static bool IsAnyRobloxRunning()
        {
            foreach (var name in new[] { "RobloxPlayerBeta", "RobloxStudioBeta" })
            {
                var procs = Process.GetProcessesByName(name);
                try { if (procs.Length > 0) return true; }
                finally { foreach (var p in procs) p.Dispose(); }   // GetProcessesByName leaks handles otherwise
            }
            return false;
        }

        public static void LaunchBackgroundUpdater()
        {
            const string LOG_IDENT = "LaunchHandler::LaunchBackgroundUpdater";

            App.LaunchSettings.QuietFlag.Active = true;
            App.LaunchSettings.NoLaunchFlag.Active = true;

            if (!Enum.TryParse(App.LaunchSettings.BackgroundUpdaterFlag.Data, out LaunchMode launchMode))
                throw new ApplicationException($"Invalid launch mode arg ({App.LaunchSettings.BackgroundUpdaterFlag.Data})");

            if (launchMode != LaunchMode.Player && launchMode != LaunchMode.Studio)
                throw new ApplicationException($"Unsupported launch mode {launchMode} provided");

            App.Logger.WriteLine(LOG_IDENT, "Initializing bootstrapper");
            App.Bootstrapper = new Bootstrapper(launchMode)
            {
                MutexNamePrefix = "OrionClient-BackgroundUpdater",
                QuitIfMutexExists = true
            };

            CancellationTokenSource cts = new CancellationTokenSource();

            Task.Run(() =>
            {
                App.Logger.WriteLine(LOG_IDENT, "Started event waiter");
                using (EventWaitHandle handle = new EventWaitHandle(false, EventResetMode.AutoReset, "OrionClient-BackgroundUpdaterKillEvent"))
                {
                    // Wait on either the kill event or cts cancellation, so cts.Cancel() (raised when the
                    // bootstrapper finishes on its own) actually unblocks this waiter instead of leaving it
                    // parked until process exit.
                    int signalled = WaitHandle.WaitAny(new[] { handle, cts.Token.WaitHandle });

                    if (signalled != 0)
                    {
                        App.Logger.WriteLine(LOG_IDENT, "Event waiter cancelled");
                        return;
                    }
                }

                App.Logger.WriteLine(LOG_IDENT, "Received close event, killing it all!");
                App.Bootstrapper.Cancel();
            }, cts.Token);

            Task.Run(App.Bootstrapper.Run).ContinueWith(t =>
            {
                App.Logger.WriteLine(LOG_IDENT, "Bootstrapper task has finished");
                cts.Cancel();

                if (t.IsFaulted)
                {
                    App.Logger.WriteLine(LOG_IDENT, "An exception occurred when running the bootstrapper");

                    if (t.Exception is not null)
                        App.FinalizeExceptionHandling(t.Exception);
                }

                // NOTE: deliberately not disposing cts here — the waiter task may still be evaluating
                // cts.Token.WaitHandle, and disposing it would throw ObjectDisposedException on that
                // thread (unobserved). App.Terminate() exits the process next, so the OS reclaims it.
                App.Terminate();
            });

            App.Logger.WriteLine(LOG_IDENT, "Exiting");
        }
    }
}
