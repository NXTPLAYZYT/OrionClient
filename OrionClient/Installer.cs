using System.Windows;
using Microsoft.Win32;

namespace OrionClient
{
    internal class Installer
    {

        private const bool OpenReleaseNotes = false;

        private static string DesktopShortcut => Path.Combine(Paths.Desktop, $"{App.ProjectName}.lnk");

        private static string StartMenuShortcut => Path.Combine(Paths.WindowsStartMenu, $"{App.ProjectName}.lnk");

        public string InstallLocation = Path.Combine(Paths.LocalAppData, App.ProjectName);

        public bool ExistingDataPresent => File.Exists(Path.Combine(InstallLocation, "Settings.json"));

        public bool CreateDesktopShortcuts = true;

        public bool CreateStartMenuShortcuts = true;

        public bool EnableAnalytics = true;

        public bool IsImplicitInstall = false;

        public string InstallLocationError { get; set; } = "";

        public void DoInstall()
        {
            const string LOG_IDENT = "Installer::DoInstall";

            App.Logger.WriteLine(LOG_IDENT, "Beginning installation");

            Directory.CreateDirectory(InstallLocation);

            Paths.Initialize(InstallLocation);

            if (!IsImplicitInstall)
            {
                Filesystem.AssertReadOnly(Paths.Application);

                try
                {
                    File.Copy(Paths.Process, Paths.Application, true);
                }
                catch (Exception ex)
                {
                    App.Logger.WriteLine(LOG_IDENT, "Could not overwrite executable");
                    App.Logger.WriteException(LOG_IDENT, ex);

                    Frontend.ShowMessageBox(Strings.Installer_Install_CannotOverwrite, MessageBoxImage.Error);
                    App.Terminate(ErrorCode.ERROR_INSTALL_FAILURE);
                }
            }

            using (var uninstallKey = Registry.CurrentUser.CreateSubKey(App.UninstallKey))
            {
                uninstallKey.SetValueSafe("DisplayIcon", $"{Paths.Application},0");
                uninstallKey.SetValueSafe("DisplayName", App.ProjectName);

                uninstallKey.SetValueSafe("DisplayVersion", App.Version);

                if (uninstallKey.GetValue("InstallDate") is null)
                    uninstallKey.SetValueSafe("InstallDate", DateTime.Now.ToString("yyyyMMdd"));

                uninstallKey.SetValueSafe("InstallLocation", Paths.Base);
                uninstallKey.SetValueSafe("NoRepair", 1);
                uninstallKey.SetValueSafe("Publisher", App.ProjectOwner);
                uninstallKey.SetValueSafe("ModifyPath", $"\"{Paths.Application}\" -settings");
                uninstallKey.SetValueSafe("QuietUninstallString", $"\"{Paths.Application}\" -uninstall -quiet");
                uninstallKey.SetValueSafe("UninstallString", $"\"{Paths.Application}\" -uninstall");
                uninstallKey.SetValueSafe("HelpLink", App.ProjectHelpLink);
                uninstallKey.SetValueSafe("URLInfoAbout", App.ProjectSupportLink);
                uninstallKey.SetValueSafe("URLUpdateInfo", App.ProjectDownloadLink);
            }

            WindowsRegistry.RegisterPlayer();

            if (App.IsStudioInstalled)
                WindowsRegistry.RegisterStudio();

            if (CreateDesktopShortcuts)
                Shortcut.Create(Paths.Application, "", DesktopShortcut);

            if (CreateStartMenuShortcuts)
                Shortcut.Create(Paths.Application, "", StartMenuShortcut);

            App.Settings.Load(false);
            App.State.Load(false);
            App.FastFlags.Load(false);

            App.Settings.Prop.EnableAnalytics = EnableAnalytics;

            App.Settings.Save();

            App.Logger.WriteLine(LOG_IDENT, "Installation finished");

            if (!IsImplicitInstall)
                App.SendStat("installAction", "install");
        }

        private bool ValidateLocation()
        {

            if (InstallLocation.Length <= 3)
                return false;

            if (InstallLocation.StartsWith("\\\\"))
                return false;

            if (InstallLocation.StartsWith(Path.GetTempPath(), StringComparison.InvariantCultureIgnoreCase)
                || InstallLocation.Contains("\\Temp\\", StringComparison.InvariantCultureIgnoreCase))
                return false;

            if (InstallLocation.Contains("OneDrive", StringComparison.InvariantCultureIgnoreCase))
                return false;

            if (String.Compare(Directory.GetParent(InstallLocation)?.FullName, Paths.UserProfile, StringComparison.InvariantCultureIgnoreCase) == 0)
                return false;

            if (InstallLocation.Contains("Program Files"))
                return false;

            return true;
        }

        public bool CheckInstallLocation()
        {
            if (string.IsNullOrEmpty(InstallLocation))
            {
                InstallLocationError = Strings.Menu_InstallLocation_NotSet;
            }
            else if (!ValidateLocation())
            {
                InstallLocationError = Strings.Menu_InstallLocation_CantInstall;
            }
            else
            {
                if (!IsImplicitInstall
                    && !InstallLocation.EndsWith(App.ProjectName, StringComparison.InvariantCultureIgnoreCase)
                    && Directory.Exists(InstallLocation)
                    && Directory.EnumerateFileSystemEntries(InstallLocation).Any())
                {
                    string suggestedChange = Path.Combine(InstallLocation, App.ProjectName);

                    MessageBoxResult result = Frontend.ShowMessageBox(
                        String.Format(Strings.Menu_InstallLocation_NotEmpty, suggestedChange),
                        MessageBoxImage.Warning,
                        MessageBoxButton.YesNoCancel,
                        MessageBoxResult.Yes
                    );

                    if (result == MessageBoxResult.Yes)
                        InstallLocation = suggestedChange;
                    else if (result == MessageBoxResult.Cancel || result == MessageBoxResult.None)
                        return false;
                }

                try
                {

                    string testFile = Path.Combine(InstallLocation, $"{App.ProjectName}WriteTest.txt");

                    Directory.CreateDirectory(InstallLocation);
                    File.WriteAllText(testFile, "");
                    File.Delete(testFile);
                }
                catch (UnauthorizedAccessException)
                {
                    InstallLocationError = Strings.Menu_InstallLocation_NoWritePerms;
                }
                catch (Exception ex)
                {
                    InstallLocationError = ex.Message;
                }
            }

            return String.IsNullOrEmpty(InstallLocationError);
        }

        public static void DoUninstall(bool keepData)
        {
            const string LOG_IDENT = "Installer::DoUninstall";

            var processes = new List<Process>();

            if (!String.IsNullOrEmpty(App.PlayerState.Prop.VersionGuid))
                processes.AddRange(Process.GetProcessesByName(App.RobloxPlayerAppName));

            if (App.IsStudioInstalled)
                processes.AddRange(Process.GetProcessesByName(App.RobloxStudioAppName));

            if (processes.Any())
            {
                var result = Frontend.ShowMessageBox(
                    Strings.Bootstrapper_Uninstall_RobloxRunning,
                    MessageBoxImage.Information,
                    MessageBoxButton.OKCancel,
                    MessageBoxResult.OK
                );

                if (result != MessageBoxResult.OK)
                {
                    App.Terminate(ErrorCode.ERROR_CANCELLED);
                    return;
                }

                foreach (var process in processes)
                {
                    try
                    {
                        process.Kill();
                        process.Close();
                    }
                    catch (Exception ex)
                    {
                        App.Logger.WriteLine(LOG_IDENT, $"Failed to close process! {ex}");
                    }
                }
            }

            string robloxFolder = Path.Combine(Paths.LocalAppData, "Roblox");
            bool playerStillInstalled = true;
            bool studioStillInstalled = true;

            using var playerKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\roblox-player");
            var playerFolder = playerKey?.GetValue("InstallLocation");

            if (playerKey is null || playerFolder is not string)
            {
                playerStillInstalled = false;

                WindowsRegistry.Unregister("roblox");
                WindowsRegistry.Unregister("roblox-player");
            }
            else
            {
                string playerPath = Path.Combine((string)playerFolder, "RobloxPlayerBeta.exe");

                WindowsRegistry.RegisterPlayer(playerPath, "%1");
            }

            using var studioKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\roblox-studio");
            var studioFolder = studioKey?.GetValue("InstallLocation");

            if (studioKey is null || studioFolder is not string)
            {
                studioStillInstalled = false;

                WindowsRegistry.Unregister("roblox-studio");
                WindowsRegistry.Unregister("roblox-studio-auth");

                WindowsRegistry.Unregister("Roblox.Place");
                WindowsRegistry.Unregister(".rbxl");
                WindowsRegistry.Unregister(".rbxlx");
            }
            else
            {
                string studioPath = Path.Combine((string)studioFolder, "RobloxStudioBeta.exe");
                string studioLauncherPath = Path.Combine((string)studioFolder, "RobloxStudioLauncherBeta.exe");

                WindowsRegistry.RegisterStudioProtocol(studioPath, "%1");
                WindowsRegistry.RegisterStudioFileClass(studioPath, "-ide \"%1\"");
            }

            var cleanupSequence = new List<Action>
            {
                () =>
                {
                    foreach (var file in Directory.GetFiles(Paths.Desktop).Where(x => x.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)))
                    {
                        try
                        {
                            var shortcut = ShellLink.Shortcut.ReadFromFile(file);

                            if (shortcut.ExtraData.EnvironmentVariableDataBlock?.TargetUnicode == Paths.Application)
                                File.Delete(file);
                        }
                        catch (Exception ex)
                        {
                            // a non-shortcut or unreadable .lnk must not abort cleanup of the rest
                            App.Logger.WriteLine("Installer::DoUninstall", $"Skipped shortcut '{file}': {ex.Message}");
                        }
                    }
                },

                () => File.Delete(StartMenuShortcut),

                () => Directory.Delete(Paths.Versions, true),
                () => Directory.Delete(Paths.Downloads, true),

                () => File.Delete(App.State.FileLocation)
            };

            if (!keepData)
            {
                cleanupSequence.AddRange(new List<Action>
                {
                    () => Directory.Delete(Paths.Modifications, true),
                    () => Directory.Delete(Paths.Logs, true),

                    () => File.Delete(App.Settings.FileLocation)
                });
            }

            bool deleteFolder = !keepData && Directory.GetFiles(Paths.Base).Length <= 3;

            if (deleteFolder)
                cleanupSequence.Add(() => Directory.Delete(Paths.Base, true));

            if (!playerStillInstalled && !studioStillInstalled && Directory.Exists(robloxFolder))
                cleanupSequence.Add(() => Directory.Delete(robloxFolder, true));

            cleanupSequence.Add(() => Registry.CurrentUser.DeleteSubKey(App.UninstallKey));

            foreach (var process in cleanupSequence)
            {
                try
                {
                    process();
                }
                catch (Exception ex)
                {
                    App.Logger.WriteLine(LOG_IDENT, $"Encountered exception when running cleanup sequence (#{cleanupSequence.IndexOf(process)})");
                    App.Logger.WriteException(LOG_IDENT, ex);
                }
            }

            if (Directory.Exists(Paths.Base))
            {

                string deleteCommand;

                if (deleteFolder)
                    deleteCommand = $"rmdir /S /Q \"{Paths.Base}\"";   // /S so kept subfolders don't block removal
                else
                    deleteCommand = $"del /Q \"{Paths.Application}\"";

                Process.Start(new ProcessStartInfo()
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c timeout 5 && {deleteCommand}",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }

            App.SendStat("installAction", "uninstall");
        }

        public static void HandleUpgrade()
        {
            const string LOG_IDENT = "Installer::HandleUpgrade";

            if (string.Equals(Paths.Process, Paths.Application, StringComparison.OrdinalIgnoreCase))
            {
                CleanupTempUpdateArtifacts();
                return;
            }

            if (!File.Exists(Paths.Application))
                return;

            bool isAutoUpgrade = App.LaunchSettings.UpgradeFlag.Active
                || Paths.Process.StartsWith(Path.Combine(Paths.Base, "Updates"), StringComparison.OrdinalIgnoreCase)
                || Paths.Process.StartsWith(Path.Combine(Paths.LocalAppData, "Temp"), StringComparison.OrdinalIgnoreCase)
                || Paths.Process.StartsWith(Paths.TempUpdates, StringComparison.OrdinalIgnoreCase);

            var existingVer = FileVersionInfo.GetVersionInfo(Paths.Application).ProductVersion?.Split('+')[0];
            var currentVer = FileVersionInfo.GetVersionInfo(Paths.Process).ProductVersion?.Split('+')[0];

            if (MD5Hash.FromFile(Paths.Process) == MD5Hash.FromFile(Paths.Application))
                return;

            if (!isAutoUpgrade)
            {
                UI.Elements.Dialogs.SplashScreenDialog.UpdateSplash($"Upgrading OrionClient to v{currentVer ?? App.Version}...");
            }

            App.Logger.WriteLine(LOG_IDENT, $"Doing upgrade ({existingVer ?? "unknown"} -> {currentVer ?? App.Version})");

            Filesystem.AssertReadOnly(Paths.Application);

            using var ipl = new InterProcessLock("AutoUpdater", TimeSpan.FromSeconds(5));
            if (!ipl.IsAcquired)
            {
                App.Logger.WriteLine(LOG_IDENT, "Failed to update! (Could not obtain singleton mutex)");
                return;
            }

            // Close any other processes currently running from Paths.Application (Dashboard, -mutexholder, Watcher)
            // so Windows releases file locks before replacing the binary.
            ReleaseLocksOnInstalledBinary();

            bool replaced = false;
            string oldBackup = Paths.Application + ".old";

            for (int i = 1; i <= 20; i++)
            {
                try
                {
                    if (File.Exists(oldBackup))
                    {
                        try { File.Delete(oldBackup); } catch { }
                    }

                    if (File.Exists(Paths.Application))
                    {
                        try
                        {
                            File.Move(Paths.Application, oldBackup, overwrite: true);
                        }
                        catch
                        {
                            // Fallback to direct overwrite if move was blocked
                        }
                    }

                    File.Copy(Paths.Process, Paths.Application, overwrite: true);
                    replaced = true;
                    break;
                }
                catch (Exception ex)
                {
                    if (i == 1)
                        App.Logger.WriteLine(LOG_IDENT, "Waiting for file lock release to replace OrionClient.exe");
                    else if (i == 20)
                    {
                        App.Logger.WriteLine(LOG_IDENT, "Failed to update! (Could not replace OrionClient.exe after 20 tries)");
                        App.Logger.WriteException(LOG_IDENT, ex);
                    }

                    if (i == 4)
                        ReleaseLocksOnInstalledBinary(forceKill: true);

                    Thread.Sleep(250);
                }
            }

            if (!replaced)
            {
                Frontend.ShowMessageBox(
                    "Could not replace the installed OrionClient.exe because another OrionClient window is still open.\n\nClose all OrionClient windows and run the new version again.",
                    MessageBoxImage.Warning);
                return;
            }

            try { if (File.Exists(oldBackup)) File.Delete(oldBackup); } catch { }

            if (App.LaunchSettings.UpdateMarkerFlag.Active && !string.IsNullOrWhiteSpace(App.LaunchSettings.UpdateMarkerFlag.Data))
                Features.Updates.CustomUpdateService.MarkDriveUpdateInstalled(App.LaunchSettings.UpdateMarkerFlag.Data);

            using (var uninstallKey = Registry.CurrentUser.CreateSubKey(App.UninstallKey))
            {
                uninstallKey.SetValueSafe("DisplayIcon", $"{Paths.Application},0");
                uninstallKey.SetValueSafe("DisplayName", App.ProjectName);
                uninstallKey.SetValueSafe("DisplayVersion", App.Version);
                uninstallKey.SetValueSafe("Publisher", App.ProjectOwner);
                uninstallKey.SetValueSafe("HelpLink", App.ProjectHelpLink);
                uninstallKey.SetValueSafe("URLInfoAbout", App.ProjectSupportLink);
                uninstallKey.SetValueSafe("URLUpdateInfo", App.ProjectDownloadLink);
            }

            WindowsRegistry.RegisterPlayer();
            if (App.IsStudioInstalled)
                WindowsRegistry.RegisterStudio();

            App.SendStat("installAction", "upgrade");

            // If triggered as a background/auto-upgrade from a temp download, relaunch directly from the
            // newly updated installed binary so Paths.Process does not remain inside TempUpdates.
            if (isAutoUpgrade)
            {
                ipl.Dispose();
                RelaunchFromInstalledBinary();
                App.Terminate();
                return;
            }

            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
            ipl.Dispose();
            RelaunchFromInstalledBinary();
            App.Terminate();
        }

        private static void ReleaseLocksOnInstalledBinary(bool forceKill = false)
        {
            int selfPid = Environment.ProcessId;
            try
            {
                foreach (var proc in Process.GetProcessesByName(App.ProjectName))
                {
                    try
                    {
                        if (proc.Id == selfPid)
                            continue;

                        string? procPath = null;
                        try { procPath = proc.MainModule?.FileName; } catch { }

                        if (procPath != null && !string.Equals(procPath, Paths.Application, StringComparison.OrdinalIgnoreCase))
                            continue;

                        // Background helpers (-mutexholder, -watcher) have no window so CloseMainWindow does nothing.
                        if (forceKill || proc.MainWindowHandle == IntPtr.Zero)
                            proc.Kill();
                        else
                            proc.CloseMainWindow();
                    }
                    catch { }
                    finally { proc.Dispose(); }
                }
            }
            catch { }
        }

        private static void RelaunchFromInstalledBinary()
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = Paths.Application,
                UseShellExecute = false
            };

            string[] args = App.LaunchSettings.Args;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "-upgrade", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.Equals(arg, "-updatemarker", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                        i++;
                    continue;
                }

                startInfo.ArgumentList.Add(arg);
            }

            Process.Start(startInfo);
        }

        private static void CleanupTempUpdateArtifacts()
        {
            try
            {
                string oldBackup = Paths.Application + ".old";
                if (File.Exists(oldBackup))
                    File.Delete(oldBackup);
            }
            catch { }

            try
            {
                if (Directory.Exists(Paths.TempUpdates))
                {
                    foreach (var file in Directory.GetFiles(Paths.TempUpdates))
                    {
                        try { File.Delete(file); } catch { }
                    }
                    foreach (var dir in Directory.GetDirectories(Paths.TempUpdates))
                    {
                        try { Directory.Delete(dir, true); } catch { }
                    }
                }
            }
            catch { }
        }
    }
}
