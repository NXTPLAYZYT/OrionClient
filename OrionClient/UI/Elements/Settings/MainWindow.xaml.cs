using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

using Wpf.Ui.Controls.Interfaces;
using Wpf.Ui.Mvvm.Contracts;

using OrionClient.Features.AccountSwitcher;
using OrionClient.Features.FPSUnlocker;
using OrionClient.UI.ViewModels.Settings;

namespace OrionClient.UI.Elements.Settings
{
    public partial class MainWindow : INavigationWindow
    {
        private Models.Persistable.WindowState _state => App.State.Prop.SettingsWindow;
        private bool _updatingAccountCombo;
        private readonly Integrations.ClientPresenceService _clientPresence = new();
        private readonly CancellationTokenSource _autoDetectCts = new();

        public MainWindow(bool showAlreadyRunningWarning)
        {
            var viewModel = new MainWindowViewModel();

            viewModel.RequestSaveNoticeEvent += (_, _) =>
            {
                SettingsSavedSnackbar.Show();
                RefreshShellStatus();
            };
            viewModel.RequestCloseWindowEvent += (_, _) => Close();

            DataContext = viewModel;

            InitializeComponent();

            SidebarVersion.Text = $"v{App.Version}";

            App.Logger.WriteLine("MainWindow", "Initializing settings window");

            if (showAlreadyRunningWarning)
                ShowAlreadyRunningSnackbar();

            LoadState();
            RefreshShellStatus();
            UpdateActiveNav("dashboard");

            ContentRendered += (_, _) => UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Close the startup splash screen once the main dashboard window has presented
            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash();

            var entrance = (Storyboard)FindResource("WindowEntrance");
            entrance.Begin(this, true);

            _clientPresence.Start();

            // Telemetry: report user session to Current Users webhook
            _ = Features.Telemetry.DiscordWebhookService.SendUserPresenceAsync("Opened Dashboard", "Managing settings / accounts");

            if (App.Settings.Prop.MultiInstanceLaunching)
                _ = Task.Run(() => LaunchHandler.EnsureMultiInstanceProtection(promptToCloseUnprotected: false));

            if (App.Settings.Prop.CheckForUpdates && !App.LaunchSettings.UpgradeFlag.Active)
                _ = CheckStartupDriveUpdateAsync();

            _ = AutoDetectAccountsBackgroundAsync(_autoDetectCts.Token);
        }

        private async Task AutoDetectAccountsBackgroundAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                // Pause background scans while Roblox is running to prevent any resource conflicts or unintended session re-reads
                if (System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta").Length > 0)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(25), ct);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    continue;
                }

                try
                {
                    var (added, _, _) = await new AccountManager().AutoDetectAccountsAsync();
                    if (added > 0)
                        _ = Dispatcher.BeginInvoke(RefreshShellStatus);
                }
                catch (Exception ex)
                {
                    App.Logger.WriteLine("MainWindow::AutoDetectAccounts", $"Background account scan skipped: {ex.Message}");
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(25), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        private async Task CheckStartupDriveUpdateAsync()
        {
            try
            {
                var result = await Features.Updates.CustomUpdateService.CheckForUpdateAsync(allowDirectExeProbe: false);
                if (!result.UpdateAvailable)
                    return;

                string msg = $"A newer OrionClient update (v{result.Version}) is available.\n";
                if (!string.IsNullOrWhiteSpace(result.Notes))
                    msg += $"\n{result.Notes}\n";
                msg += "\nDownload and install now?";

                if (Frontend.ShowMessageBox(msg, MessageBoxImage.Question, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                    return;

                await Features.Updates.CustomUpdateService.PrepareAndLaunchUpdateAsync(result, relaunchSettings: true);
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine("MainWindow::StartupUpdateCheck", $"Skipped startup update check: {ex.Message}");
            }
        }

        public void RefreshShellStatus()
        {
            try
            {
                var robloxVersion = Utilities.GetRobloxVersionStr(false);
                HeaderRobloxVersion.Text = string.IsNullOrEmpty(robloxVersion) ? "Roblox Not Installed" : $"Roblox {robloxVersion}";
            }
            catch
            {
                HeaderRobloxVersion.Text = "Roblox";
            }

            bool miOn = App.Settings.Prop.MultiInstanceLaunching;
            RailMiText.Text = miOn ? "On" : "Off";
            RailMiDot.Fill = new SolidColorBrush(miOn
                ? Colors.White
                : Color.FromRgb(0x71, 0x71, 0x7A));

            RefreshDockProfileLabel();

            _updatingAccountCombo = true;
            try
            {
                var manager = new AccountManager();
                var accounts = manager.Accounts.ToList();
                HeaderAccountCombo.Items.Clear();

                if (accounts.Count == 0)
                {
                    HeaderAccountCombo.Items.Add(new ComboBoxItem { Content = "No saved account", Tag = 0L, IsEnabled = false });
                    HeaderAccountCombo.SelectedIndex = 0;
                    RailAccountNameText.Text = "No account";
                    SetAvatarPlaceholder();
                }
                else
                {
                    int selectedIdx = 0;
                    for (int i = 0; i < accounts.Count; i++)
                    {
                        var acc = accounts[i];
                        HeaderAccountCombo.Items.Add(new ComboBoxItem
                        {
                            Content = $"@{acc.Username}",
                            Tag = acc.UserId
                        });
                        if (acc.UserId == manager.ActiveUserId)
                            selectedIdx = i;
                    }
                    HeaderAccountCombo.SelectedIndex = selectedIdx;

                    var activeAcc = accounts[selectedIdx];
                    RailAccountNameText.Text = $"@{activeAcc.Username}";
                    _ = LoadAccountAvatarAsync(activeAcc.UserId);
                }
            }
            catch { }
            finally
            {
                _updatingAccountCombo = false;
            }
        }

        private void SetAvatarPlaceholder()
        {
            try
            {
                var fallback = new BitmapImage(new Uri("pack://application:,,,/Resources/OrionLogo.png"));
                RailAvatarImage.Source = fallback;
                HeaderAvatarImage.Source = fallback;
            }
            catch { }
        }

        private async Task LoadAccountAvatarAsync(long userId)
        {
            if (userId <= 0)
            {
                SetAvatarPlaceholder();
                return;
            }

            try
            {
                string apiUrl = $"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={userId}&size=150x150&format=Png&isCircular=true";
                string json = await App.HttpClient.GetStringAsync(apiUrl);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.GetArrayLength() > 0)
                {
                    string? imageUrl = dataArr[0].GetProperty("imageUrl").GetString();
                    if (!string.IsNullOrWhiteSpace(imageUrl))
                    {
                        await Dispatcher.InvokeAsync(() =>
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.UriSource = new Uri(imageUrl);
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.EndInit();
                            RailAvatarImage.Source = bmp;
                            HeaderAvatarImage.Source = bmp;
                        });
                        return;
                    }
                }
            }
            catch { }

            await Dispatcher.InvokeAsync(SetAvatarPlaceholder);
        }

        private void RefreshDockProfileLabel()
        {
            int target = SmartFPSService.GetCurrentTarget();
            string fpsLabel = target == 9999 ? "Uncapped FPS" : $"{target} FPS";
            DockProfileText.Text = $"v{App.Version} • {fpsLabel}";
        }

        private void HeaderAccountCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingAccountCombo) return;
            if (HeaderAccountCombo.SelectedItem is ComboBoxItem { Tag: long userId } && userId > 0)
            {
                var manager = new AccountManager();
                manager.SwitchAccount(userId);
                RefreshShellStatus();
            }
        }

        public void LoadState()
        {
            if (_state.Width >= 600)
                this.Width = _state.Width;

            if (_state.Height >= 400)
                this.Height = _state.Height;

            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;

            if (_state.Left >= vLeft && _state.Left + 100 <= vRight &&
                _state.Top >= vTop && _state.Top + 100 <= vBottom)
            {
                this.WindowStartupLocation = WindowStartupLocation.Manual;
                this.Left = _state.Left;
                this.Top = _state.Top;
            }
            else
            {
                this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
        }

        private async void ShowAlreadyRunningSnackbar()
        {
            await Task.Delay(500);
            AlreadyRunningSnackbar.Show();
        }

        public Frame GetFrame() => RootFrame;

        public INavigation GetNavigation() => RootNavigation;

        private string? _activeNavTag;

        public bool Navigate(Type pageType)
        {
            PlayPageTransition();

            var tag = NavTagToPage.FirstOrDefault(x => x.Value == pageType).Key;
            UpdateActiveNav(tag);
            RefreshShellStatus();

            return RootNavigation.Navigate(pageType);
        }

        private void PlayPageTransition()
        {
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var slideIn = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            ContentWrapper.BeginAnimation(OpacityProperty, fadeIn);
            ContentTranslate.BeginAnimation(TranslateTransform.YProperty, slideIn);
        }

        private void UpdateActiveNav(string? tag)
        {
            if (tag == null) return;
            _activeNavTag = tag;

            if (NavTagToTitle.TryGetValue(tag, out var title))
                HeaderSectionTitle.Text = title;

            var activeBg = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
            var activeBorder = new SolidColorBrush(Colors.White);
            var transparent = new SolidColorBrush(Colors.Transparent);
            var activeFg = new SolidColorBrush(Colors.White);
            var inactiveFg = new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA));

            var names = new[] { "NavDashboard", "NavThemes", "NavProfiles", "NavStudio", "NavOptimizer", "NavServers",
                "NavHub", "NavCreator", "NavAccounts", "NavQuickLaunch", "NavAnalytics", "NavStatus",
                "NavNetwork", "NavPlugins", "NavTexturePacks", "NavScreenshots", "NavFpsPresets",
                "NavFastFlags", "NavMods", "NavIntegrations",
                "NavBehaviour", "NavAppearance", "NavShortcuts" };

            foreach (var name in names)
            {
                if (FindName(name) is Button btn)
                {
                    bool isActive = btn.Tag?.ToString() == tag;
                    btn.Foreground = isActive ? activeFg : inactiveFg;
                    btn.Background = isActive ? activeBg : transparent;
                    btn.BorderBrush = isActive ? activeBorder : transparent;
                    btn.FontWeight = isActive ? FontWeights.Medium : FontWeights.Normal;
                }
            }
        }

        public void SetPageService(IPageService pageService) => RootNavigation.PageService = pageService;

        public void ShowWindow() => Show();

        public void CloseWindow() => Close();

        private void WpfUiWindow_Closing(object sender, CancelEventArgs e)
        {
            // Automatically save any pending fast flags and settings tasks without prompting
            try
            {
                if (App.FastFlags.Changed)
                    App.FastFlags.Save();

                foreach (var pair in App.PendingSettingTasks)
                {
                    if (pair.Value.Changed)
                        pair.Value.Execute();
                }
            }
            catch { }

            _state.Width = this.Width;
            _state.Height = this.Height;
            _state.Top = this.Top;
            _state.Left = this.Left;

            App.State.Save();
            App.Settings.Save();
        }

        private void WpfUiWindow_Closed(object sender, EventArgs e)
        {
            _autoDetectCts.Cancel();
            _autoDetectCts.Dispose();
            _clientPresence.Dispose();

            if (App.LaunchSettings.TestModeFlag.Active)
                LaunchHandler.LaunchRoblox(LaunchMode.Player);
            else
                App.SoftTerminate();
        }

        private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
                DragMove();
        }

        private void MinBtn_Click(object sender, RoutedEventArgs e) => this.WindowState = System.Windows.WindowState.Minimized;
        private void MaxBtn_Click(object sender, RoutedEventArgs e) => this.WindowState = this.WindowState == System.Windows.WindowState.Maximized ? System.Windows.WindowState.Normal : System.Windows.WindowState.Maximized;
        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private static readonly Dictionary<string, Type> NavTagToPage = new()
        {
            ["dashboard"] = typeof(Pages.DashboardPage),
            ["themes"] = typeof(Pages.ThemesPage),
            ["profiles"] = typeof(Pages.GameProfilesPage),
            ["studio"] = typeof(Pages.RobloxStudioPage),
            ["optimizer"] = typeof(Pages.HardwareOptPage),
            ["servers"] = typeof(Pages.ServerBrowserPage),
            ["hub"] = typeof(Pages.CommunityHubPage),
            ["creator"] = typeof(Pages.ThemeCreatorPage),
            ["accounts"] = typeof(Pages.AccountsPage),
            ["quicklaunch"] = typeof(Pages.QuickLaunchPage),
            ["analytics"] = typeof(Pages.AnalyticsPage),
            ["status"] = typeof(Pages.StatusPage),
            ["network"] = typeof(Pages.NetworkPage),
            ["plugins"] = typeof(Pages.PluginsPage),
            ["fastflags"] = typeof(Pages.FastFlagsPage),
            ["mods"] = typeof(Pages.ModsPage),
            ["integrations"] = typeof(Pages.IntegrationsPage),
            ["bootstrapper"] = typeof(Pages.BehaviourPage),
            ["appearance"] = typeof(Pages.AppearancePage),
            ["shortcuts"] = typeof(Pages.ShortcutsPage),
            ["texturepacks"] = typeof(Pages.TexturePacksPage),
            ["screenshots"] = typeof(Pages.ScreenshotsPage),
            ["fpspresets"] = typeof(Pages.FPSPresetsPage),
            ["settings"] = typeof(Pages.OrionClientPage),
        };

        private static readonly Dictionary<string, string> NavTagToTitle = new()
        {
            ["dashboard"] = "Overview",
            ["themes"] = "Themes",
            ["profiles"] = "Game Profiles",
            ["studio"] = "Roblox Studio",
            ["optimizer"] = "Hardware Optimizer",
            ["servers"] = "Server Browser",
            ["hub"] = "Community Hub",
            ["creator"] = "Theme Creator",
            ["accounts"] = "Accounts",
            ["quicklaunch"] = "Quick Launch",
            ["analytics"] = "Analytics",
            ["status"] = "Service Status",
            ["network"] = "Network",
            ["plugins"] = "Plugins",
            ["fastflags"] = "FastFlags",
            ["mods"] = "Mods",
            ["integrations"] = "Integrations",
            ["bootstrapper"] = "Behaviour",
            ["appearance"] = "Appearance",
            ["shortcuts"] = "Shortcuts",
            ["texturepacks"] = "Texture Packs",
            ["screenshots"] = "Screenshots",
            ["fpspresets"] = "FPS Presets",
            ["settings"] = "Settings",
        };

        private void NavItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: string tag } && NavTagToPage.TryGetValue(tag, out var pageType))
            {
                Navigate(pageType);
            }
        }

        private void QuickPlay_Click(object sender, RoutedEventArgs e)
        {
            long? selectedUserId = null;
            if (HeaderAccountCombo.SelectedItem is ComboBoxItem { Tag: long id } && id > 0)
                selectedUserId = id;

            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
            LaunchHandler.LaunchRobloxDetached(selectedUserId);
        }

        private void DockCycleFps_Click(object sender, RoutedEventArgs e)
        {
            int cur = SmartFPSService.GetCurrentTarget();
            var next = cur == 9999
                ? SmartFPSService.FPSPreset.Quality
                : cur > 60
                    ? SmartFPSService.FPSPreset.Balanced
                    : SmartFPSService.FPSPreset.Unlimited;

            SmartFPSService.ApplyPreset(next);
            RefreshDockProfileLabel();
            RefreshOverlayModButtons();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.RightShift)
            {
                ToggleModsOverlay();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && ModOverlayGrid.Visibility == Visibility.Visible)
            {
                ModOverlayGrid.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
        }

        private void ToggleModsOverlay_Click(object sender, RoutedEventArgs e) => ToggleModsOverlay();
        private void CloseModsOverlay_Click(object sender, RoutedEventArgs e) => ModOverlayGrid.Visibility = Visibility.Collapsed;

        private void ModOverlayBg_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == ModOverlayGrid)
                ModOverlayGrid.Visibility = Visibility.Collapsed;
        }

        private void ToggleModsOverlay()
        {
            if (ModOverlayGrid.Visibility == Visibility.Visible)
            {
                ModOverlayGrid.Visibility = Visibility.Collapsed;
            }
            else
            {
                RefreshOverlayModButtons();
                ModOverlayGrid.Visibility = Visibility.Visible;
            }
        }

        private static void StyleGlassToggleBtn(Button btn, bool enabled)
        {
            btn.Content = enabled ? "ON" : "OFF";
            btn.Background = enabled
                ? new SolidColorBrush(Colors.White)
                : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            btn.BorderBrush = enabled
                ? new SolidColorBrush(Colors.White)
                : new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
            btn.Foreground = enabled
                ? new SolidColorBrush(Color.FromRgb(0x05, 0x05, 0x07))
                : new SolidColorBrush(Color.FromRgb(0xA1, 0xA1, 0xAA));
        }

        private void RefreshOverlayModButtons()
        {
            int target = SmartFPSService.GetCurrentTarget();
            StyleGlassToggleBtn(OverlayModFpsBtn, target >= 240 || target == 9999);
            StyleGlassToggleBtn(OverlayModHudBtn, App.Settings.Prop.EnableCustomInGameUI);
            StyleGlassToggleBtn(OverlayModMultiBtn, App.Settings.Prop.MultiInstanceLaunching);
            StyleGlassToggleBtn(OverlayModDiscordBtn, App.Settings.Prop.UseDiscordRichPresence);
            StyleGlassToggleBtn(OverlayModD3D11Btn, !App.FastFlags.Prop.ContainsKey("FFlagDebugGraphicsDisableDirect3D11"));
            StyleGlassToggleBtn(OverlayModOptBtn, App.FastFlags.Prop.ContainsKey("FFlagDebugEnableAssetPreload"));
        }

        private void OverlayToggleFps_Click(object sender, RoutedEventArgs e)
        {
            int cur = SmartFPSService.GetCurrentTarget();
            SmartFPSService.ApplyPreset((cur >= 240 || cur == 9999)
                ? SmartFPSService.FPSPreset.Balanced
                : SmartFPSService.FPSPreset.Unlimited);
            RefreshDockProfileLabel();
            RefreshOverlayModButtons();
        }

        private void OverlayToggleHud_Click(object sender, RoutedEventArgs e)
        {
            App.Settings.Prop.EnableCustomInGameUI = !App.Settings.Prop.EnableCustomInGameUI;
            App.Settings.Save();
            RefreshOverlayModButtons();
        }

        private void OverlayToggleMulti_Click(object sender, RoutedEventArgs e)
        {
            App.Settings.Prop.MultiInstanceLaunching = !App.Settings.Prop.MultiInstanceLaunching;
            App.Settings.Save();
            if (App.Settings.Prop.MultiInstanceLaunching)
                _ = Task.Run(() => LaunchHandler.EnsureMultiInstanceProtection(promptToCloseUnprotected: false));
            RefreshShellStatus();
            RefreshOverlayModButtons();
        }

        private void OverlayToggleDiscord_Click(object sender, RoutedEventArgs e)
        {
            App.Settings.Prop.UseDiscordRichPresence = !App.Settings.Prop.UseDiscordRichPresence;
            App.Settings.Save();
            RefreshOverlayModButtons();
        }

        private void OverlayToggleD3D11_Click(object sender, RoutedEventArgs e)
        {
            if (App.FastFlags.Prop.ContainsKey("FFlagDebugGraphicsDisableDirect3D11"))
                App.FastFlags.Prop.Remove("FFlagDebugGraphicsDisableDirect3D11");
            else
                App.FastFlags.SetValue("FFlagDebugGraphicsDisableDirect3D11", false);
            App.FastFlags.Save();
            RefreshOverlayModButtons();
        }

        private void OverlayToggleOpt_Click(object sender, RoutedEventArgs e)
        {
            if (App.FastFlags.Prop.ContainsKey("FFlagDebugEnableAssetPreload"))
                App.FastFlags.Prop.Remove("FFlagDebugEnableAssetPreload");
            else
                App.FastFlags.SetValue("FFlagDebugEnableAssetPreload", true);
            App.FastFlags.Save();
            RefreshOverlayModButtons();
        }
    }
}
