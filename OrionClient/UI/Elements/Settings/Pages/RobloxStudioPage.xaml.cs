using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using OrionClient.AppData;

namespace OrionClient.UI.Elements.Settings.Pages
{
    public partial class RobloxStudioPage : UiPage
    {
        private readonly RobloxStudioData _studioData = new();
        private string? _detectedStudioExe;
        private readonly DispatcherTimer _pollTimer;

        public RobloxStudioPage()
        {
            InitializeComponent();

            _pollTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2.5)
            };
            _pollTimer.Tick += (_, _) => RefreshStatus();

            Unloaded += (_, _) => _pollTimer.Stop();
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshStatus();
            _pollTimer.Start();
        }

        private void RefreshStudio_Click(object sender, RoutedEventArgs e)
        {
            RefreshStatus();
        }

        private void RefreshStatus()
        {
            try { App.StudioState.Load(); } catch { }

            string? exePath = FindStudioExecutable();
            _detectedStudioExe = exePath;

            bool installed = !string.IsNullOrEmpty(exePath);

            if (installed)
            {
                StudioStatusText.Text = "Roblox Studio is installed";
                StudioPathText.Text = exePath!;
                LaunchStudioBtn.Visibility = Visibility.Visible;
                InstallStudioBtn.Content = "Update / Reinstall";
            }
            else
            {
                StudioStatusText.Text = "Roblox Studio is not installed";
                StudioPathText.Text = "Click 'Download / Install' to install Roblox Studio via OrionClient";
                LaunchStudioBtn.Visibility = Visibility.Collapsed;
                InstallStudioBtn.Content = "Download / Install";
            }
        }

        private string? FindStudioExecutable()
        {
            // 1. Direct configured executable path
            if (File.Exists(_studioData.ExecutablePath))
                return _studioData.ExecutablePath;

            // 2. StudioState VersionGuid
            if (!string.IsNullOrEmpty(App.StudioState.Prop.VersionGuid))
            {
                foreach (var exeName in new[] { "RobloxStudioBeta.exe", "RobloxStudio.exe", "RobloxStudioLauncherBeta.exe" })
                {
                    string candidate = Path.Combine(Paths.Versions, App.StudioState.Prop.VersionGuid, exeName);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }

            // 3. OrionClient Versions directory scan
            if (Directory.Exists(Paths.Versions))
            {
                try
                {
                    foreach (var exeName in new[] { "RobloxStudioBeta.exe", "RobloxStudio.exe", "RobloxStudioLauncherBeta.exe" })
                    {
                        var found = Directory.GetFiles(Paths.Versions, exeName, SearchOption.AllDirectories).FirstOrDefault();
                        if (!string.IsNullOrEmpty(found) && File.Exists(found))
                            return found;
                    }
                }
                catch { }
            }

            // 4. Standard Roblox versions folder (%localappdata%\Roblox\Versions)
            string standardRobloxVersions = Path.Combine(Paths.LocalAppData, "Roblox", "Versions");
            if (Directory.Exists(standardRobloxVersions))
            {
                try
                {
                    foreach (var exeName in new[] { "RobloxStudioBeta.exe", "RobloxStudio.exe", "RobloxStudioLauncherBeta.exe" })
                    {
                        var found = Directory.GetFiles(standardRobloxVersions, exeName, SearchOption.AllDirectories).FirstOrDefault();
                        if (!string.IsNullOrEmpty(found) && File.Exists(found))
                            return found;
                    }
                }
                catch { }
            }

            // 5. Check running process (RobloxStudioBeta, RobloxStudio, RobloxStudioLauncherBeta)
            foreach (var procName in new[] { "RobloxStudioBeta", "RobloxStudio", "RobloxStudioLauncherBeta" })
            {
                try
                {
                    var procs = Process.GetProcessesByName(procName);
                    if (procs.Length > 0 && procs[0].MainModule?.FileName is string pFile && File.Exists(pFile))
                    {
                        return pFile;
                    }
                }
                catch { }
            }

            // 6. Check Registry Uninstall locations
            string[] uninstallKeys = new[]
            {
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\roblox-studio",
                @"Software\Roblox\RobloxStudio"
            };

            foreach (var sub in uninstallKeys)
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(sub) ?? Registry.LocalMachine.OpenSubKey(sub);
                    if (key != null)
                    {
                        var val = key.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrEmpty(val) && Directory.Exists(val))
                        {
                            foreach (var exeName in new[] { "RobloxStudioBeta.exe", "RobloxStudio.exe", "RobloxStudioLauncherBeta.exe" })
                            {
                                string c = Path.Combine(val, exeName);
                                if (File.Exists(c))
                                    return c;
                            }
                        }
                    }
                }
                catch { }
            }

            // 7. Check Registry Protocol commands
            string[] protocolKeys = new[]
            {
                @"roblox-studio\shell\open\command",
                @"roblox-studio-auth\shell\open\command"
            };

            foreach (var pk in protocolKeys)
            {
                try
                {
                    using var key = Registry.ClassesRoot.OpenSubKey(pk);
                    if (key?.GetValue(null) is string cmd)
                    {
                        var match = Regex.Match(cmd, @"(?:""([^""]+\.exe)""|([^\s""]+\.exe))", RegexOptions.IgnoreCase);
                        if (match.Success)
                        {
                            string raw = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
                            if (File.Exists(raw))
                            {
                                string dir = Path.GetDirectoryName(raw) ?? "";
                                foreach (var exeName in new[] { "RobloxStudioBeta.exe", "RobloxStudio.exe", "RobloxStudioLauncherBeta.exe" })
                                {
                                    string full = Path.Combine(dir, exeName);
                                    if (File.Exists(full))
                                        return full;
                                }
                                return raw;
                            }
                        }
                    }
                }
                catch { }
            }

            // 8. Check Program Files
            string[] programFilesRoots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };

            foreach (var root in programFilesRoots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                string studioDir = Path.Combine(root, "Roblox", "Roblox Studio");
                if (Directory.Exists(studioDir))
                {
                    foreach (var exeName in new[] { "RobloxStudioBeta.exe", "RobloxStudio.exe", "RobloxStudioLauncherBeta.exe" })
                    {
                        string c = Path.Combine(studioDir, exeName);
                        if (File.Exists(c))
                            return c;
                    }
                }
            }

            return null;
        }

        private void LaunchStudio_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_detectedStudioExe) && File.Exists(_detectedStudioExe))
            {
                UI.Elements.Dialogs.SplashScreenDialog.ShowSplash("Launching Roblox Studio...");
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = _detectedStudioExe,
                        UseShellExecute = true
                    });
                    Task.Delay(1200).ContinueWith(_ => UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0));
                    return;
                }
                catch { }
            }

            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
            LaunchHandler.LaunchRobloxStudioDetached();
        }

        private void InstallStudio_Click(object sender, RoutedEventArgs e)
        {
            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
            LaunchHandler.LaunchRobloxStudioDetached();
        }
    }
}
