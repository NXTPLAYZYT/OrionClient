using Microsoft.Win32;
using System.Diagnostics;

namespace OrionClient.Utility
{
    static class WindowsRegistry
    {
        private const string RobloxPlaceKey = "Roblox.Place";

        public static readonly List<RegistryKey> Roots = new() { Registry.CurrentUser, Registry.LocalMachine };

        public static void RegisterProtocol(string key, string name, string handler, string handlerParam = "%1")
        {
            string handlerArgs = $"\"{handler}\" {handlerParam}";

            using var uriKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{key}");
            using var uriIconKey = uriKey.CreateSubKey("DefaultIcon");
            using var uriCommandKey = uriKey.CreateSubKey(@"shell\open\command");

            if (uriKey.GetValue("") is null)
            {
                uriKey.SetValueSafe("", $"URL: {name} Protocol");
                uriKey.SetValueSafe("URL Protocol", "");
            }

            if (uriCommandKey.GetValue("") as string != handlerArgs)
            {
                uriIconKey.SetValueSafe("", handler);
                uriCommandKey.SetValueSafe("", handlerArgs);
            }
        }

        public static void RegisterPlayer() => RegisterPlayer(Paths.Application, "-player \"%1\"");

        public static void RegisterPlayer(string handler, string handlerParam)
        {
            RegisterProtocol("roblox", "Roblox", handler, handlerParam);
            RegisterProtocol("roblox-player", "Roblox", handler, handlerParam);
        }

        public static void RegisterStudio()
        {
            RegisterStudioProtocol(Paths.Application, "-studio \"%1\"");
            RegisterStudioFileClass(Paths.Application, "-studio \"%1\"");
            RegisterStudioFileTypes();
        }

        public static void RegisterStudioProtocol(string handler, string handlerParam)
        {
            RegisterProtocol("roblox-studio", "Roblox", handler, handlerParam);
            RegisterProtocol("roblox-studio-auth", "Roblox", handler, handlerParam);
        }

        public static void RegisterStudioFileTypes()
        {
            RegisterStudioFileType(".rbxl");
            RegisterStudioFileType(".rbxlx");
        }

        public static void RegisterStudioFileClass(string handler, string handlerParam)
        {
            const string keyValue = "Roblox Place";
            string handlerArgs = $"\"{handler}\" {handlerParam}";
            string iconValue = $"{handler},0";

            using RegistryKey uriKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + RobloxPlaceKey);
            using RegistryKey uriIconKey = uriKey.CreateSubKey("DefaultIcon");
            using RegistryKey uriOpenKey = uriKey.CreateSubKey(@"shell\Open");
            using RegistryKey uriCommandKey = uriOpenKey.CreateSubKey(@"command");

            if (uriKey.GetValue("") as string != keyValue)
                uriKey.SetValueSafe("", keyValue);

            if (uriCommandKey.GetValue("") as string != handlerArgs)
                uriCommandKey.SetValueSafe("", handlerArgs);

            if (uriOpenKey.GetValue("") as string != "Open")
                uriOpenKey.SetValueSafe("", "Open");

            if (uriIconKey.GetValue("") as string != iconValue)
                uriIconKey.SetValueSafe("", iconValue);
        }

        public static void RegisterStudioFileType(string key)
        {
            using RegistryKey uriKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{key}");
            using RegistryKey shellNewKey = uriKey.CreateSubKey(RobloxPlaceKey + @"\ShellNew");

            if (uriKey.GetValue("") as string != RobloxPlaceKey)
                uriKey.SetValueSafe("", RobloxPlaceKey);
        }

        public static void Unregister(string key)
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{key}");
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine("Protocol::Unregister", $"Failed to unregister {key}: {ex}");
            }
        }

        public static void CleanUpRobloxAutoStartup()
        {
            const string LOG_IDENT = "WindowsRegistry::CleanUpRobloxAutoStartup";
            try
            {
                using (var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true))
                {
                    if (runKey != null)
                    {
                        foreach (string valName in new[] { "RobloxPlayerBeta", "Roblox", "RobloxPlayer" })
                        {
                            try
                            {
                                if (runKey.GetValue(valName) != null)
                                {
                                    runKey.DeleteValue(valName, false);
                                    App.Logger.WriteLine(LOG_IDENT, $"Removed auto-startup registry key: {valName}");
                                }
                            }
                            catch (Exception ex)
                            {
                                App.Logger.WriteLine(LOG_IDENT, $"Failed to remove run key {valName}: {ex.Message}");
                            }
                        }
                    }
                }

                try
                {
                    using var approvedKey = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
                    if (approvedKey != null)
                    {
                        byte[] disabledVal = new byte[] { 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
                        approvedKey.SetValue("RobloxPlayerBeta", disabledVal, RegistryValueKind.Binary);
                        approvedKey.SetValue("Roblox", disabledVal, RegistryValueKind.Binary);
                    }
                }
                catch { }

                KillRogueTrayProcesses();
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, $"AutoStartup cleanup exception: {ex.Message}");
            }
        }

        public static void KillRogueTrayProcesses()
        {
            const string LOG_IDENT = "WindowsRegistry::KillRogueTrayProcesses";
            try
            {
                var procs = Process.GetProcessesByName("RobloxPlayerBeta");
                foreach (var proc in procs)
                {
                    try
                    {
                        if (proc.HasExited)
                            continue;

                        // A Roblox process running in the background without a window is a tray ghost
                        if (proc.MainWindowHandle == IntPtr.Zero)
                        {
                            bool isOldEnough = true;
                            try
                            {
                                if ((DateTime.Now - proc.StartTime).TotalSeconds < 4)
                                    isOldEnough = false;
                            }
                            catch { }

                            if (isOldEnough)
                            {
                                App.Logger.WriteLine(LOG_IDENT, $"Terminating rogue background Roblox tray process (PID {proc.Id})");
                                proc.Kill();
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, $"Error scanning rogue tray processes: {ex.Message}");
            }
        }
    }
}
