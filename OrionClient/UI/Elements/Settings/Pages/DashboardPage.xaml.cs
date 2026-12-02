using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Wpf.Ui.Controls;
using OrionClient.Features.AccountSwitcher;
using OrionClient.Features.Analytics;
using OrionClient.Features.HardwareOptimizer;
using OrionClient.Features.QuickLaunch;

namespace OrionClient.UI.Elements.Settings.Pages
{
    public partial class DashboardPage : UiPage
    {
        private readonly AnalyticsService _analytics = new();
        private readonly QuickLaunchService _quickLaunch = new();
        private readonly AccountManager _accountManager = new();

        public DashboardPage()
        {
            InitializeComponent();
            Unloaded += (_, _) => UI.Windows.PerformanceOverlay.VisibilityChanged -= OnOverlayVisibilityChanged;
        }

        private void OnOverlayVisibilityChanged(bool visible) =>
            Dispatcher.BeginInvoke(() => UpdateOverlayButton(visible));

        private void UpdateOverlayButton(bool visible)
        {
            if (OverlayToggleBtn != null)
                OverlayToggleBtn.Content = visible ? "Hide HUD" : "Open HUD";
        }

        private void Page_Loaded_Anim(object sender, RoutedEventArgs e)
        {
            ((Storyboard)FindResource("SectionEntrance")).Begin(this, true);
            UI.Windows.PerformanceOverlay.VisibilityChanged -= OnOverlayVisibilityChanged;
            UI.Windows.PerformanceOverlay.VisibilityChanged += OnOverlayVisibilityChanged;
            UpdateOverlayButton(UI.Windows.PerformanceOverlay.IsOverlayVisible);
            LoadData();
        }

        private void LoadData()
        {
            OrionClientVersionText.Text = $"v{App.Version}";

            try
            {
                var robloxVersion = Utilities.GetRobloxVersionStr(false);
                RobloxVersionText.Text = string.IsNullOrEmpty(robloxVersion) ? "Not installed" : robloxVersion;
            }
            catch
            {
                RobloxVersionText.Text = "Not installed";
            }

            FastFlagCountText.Text = App.FastFlags.Prop.Count.ToString();

            var modCount = 0;
            try
            {
                var modsPath = Path.Combine(Paths.Modifications, "content");
                if (Directory.Exists(modsPath))
                    modCount = Directory.GetFiles(modsPath, "*", SearchOption.AllDirectories).Length;
            }
            catch { }

            ModCountText.Text = modCount.ToString();
            ModCountSummaryText.Text = $"{modCount} custom mod {(modCount == 1 ? "file" : "files")}";

            RefreshAccountAndSessionStatus();
            LoadRecentGames();

            _ = Task.Run(() =>
            {
                try
                {
                    var hw = HardwareDetector.Detect();
                    Dispatcher.Invoke(() =>
                    {
                        HardwareTierText.Text = hw.Tier.ToString();
                        HardwareTierDesc.Text = $"{hw.CpuCores} cores · {hw.GpuName.Split(' ')[0]} · {hw.TotalRamGB:F0}GB";
                    });
                }
                catch { }
            });
        }

        private void RefreshAccountAndSessionStatus()
        {
            try
            {
                var accounts = _accountManager.Accounts;
                var active = accounts.FirstOrDefault(a => a.UserId == _accountManager.ActiveUserId);
                if (active != null)
                {
                    ActiveAccountNameText.Text = string.IsNullOrWhiteSpace(active.DisplayName) ? $"@{active.Username}" : active.DisplayName;
                    ActiveAccountMetaText.Text = $"@{active.Username} · {accounts.Count} saved";
                    _ = LoadDashboardAvatarAsync(active.UserId);
                }
                else
                {
                    ActiveAccountNameText.Text = accounts.Count > 0 ? "None selected" : "Not signed in";
                    ActiveAccountMetaText.Text = $"{accounts.Count} saved in vault";
                    DashboardAvatarImage.Source = new BitmapImage(new Uri("pack://application:,,,/Resources/OrionLogo.png"));
                }
            }
            catch { }

            var todayPlay = _analytics.TodayPlayTime;
            SessionHoursText.Text = $"{todayPlay.TotalHours:F1}h";

            try
            {
                var procs = Process.GetProcessesByName("RobloxPlayerBeta");
                RunningProcessStatusText.Text = $"{procs.Length} running {(procs.Length == 1 ? "instance" : "instances")}";

                if (procs.Length > 0)
                {
                    var rows = procs.Select((p, idx) =>
                    {
                        double memMb = 0;
                        string started = "Active";
                        try
                        {
                            memMb = p.WorkingSet64 / (1024.0 * 1024.0);
                            started = $"Started {p.StartTime:HH:mm}";
                        }
                        catch { }

                        return new
                        {
                            Title = $"Roblox Client #{idx + 1}",
                            Details = $"PID {p.Id} · {memMb:F0} MB · {started}"
                        };
                    }).ToList();

                    RunningClientsList.ItemsSource = rows;
                    RunningClientsList.Visibility = Visibility.Visible;
                    SessionFallbackPanel.Visibility = Visibility.Collapsed;
                }
                else
                {
                    RunningClientsList.ItemsSource = null;
                    RunningClientsList.Visibility = Visibility.Collapsed;
                    SessionFallbackPanel.Visibility = Visibility.Visible;
                    SessionText.Text = todayPlay.TotalMinutes > 0
                        ? $"Today: {todayPlay.TotalHours:F1}h played"
                        : "No active Roblox processes";
                }
            }
            catch
            {
                RunningClientsList.Visibility = Visibility.Collapsed;
                SessionFallbackPanel.Visibility = Visibility.Visible;
            }
        }

        private void LoadRecentGames()
        {
            var items = _quickLaunch.RecentGames.Take(5).ToList();
            if (items.Count == 0)
                items = _quickLaunch.Favorites.Take(5).ToList();

            if (items.Count > 0)
            {
                RecentGamesList.ItemsSource = items;
                RecentGamesList.Visibility = Visibility.Visible;
                NoRecentGamesText.Visibility = Visibility.Collapsed;
            }
            else
            {
                RecentGamesList.ItemsSource = null;
                RecentGamesList.Visibility = Visibility.Collapsed;
                NoRecentGamesText.Visibility = Visibility.Visible;
            }
        }

        private void QuickPlaceInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            QuickPlacePlaceholder.Visibility = string.IsNullOrEmpty(QuickPlaceInput.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void QuickPlaceInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                ExecuteQuickJoin();
        }

        private void QuickJoin_Click(object sender, RoutedEventArgs e) => ExecuteQuickJoin();

        private void ExecuteQuickJoin()
        {
            var raw = QuickPlaceInput.Text.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                Nav(typeof(QuickLaunchPage));
                return;
            }

            if (long.TryParse(raw, out var placeId) && placeId > 0)
            {
                _quickLaunch.LaunchGame(placeId);
                return;
            }

            var match = Regex.Match(raw, @"(?:placeId=|/games/)(\d+)", RegexOptions.IgnoreCase);
            if (match.Success && long.TryParse(match.Groups[1].Value, out placeId) && placeId > 0)
            {
                _quickLaunch.LaunchGame(placeId);
                return;
            }

            Frontend.ShowMessageBox("Enter a valid numeric Roblox Place ID or experience URL.", MessageBoxImage.Information);
        }

        private void LaunchRecentGame_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is long placeId && placeId > 0)
                _quickLaunch.LaunchGame(placeId);
        }

        private void RefreshStatus_Click(object sender, RoutedEventArgs e) => RefreshAccountAndSessionStatus();

        private void LaunchRoblox_Click(object sender, RoutedEventArgs e)
        {
            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
            LaunchHandler.LaunchRobloxDetached();
        }
        private void OpenFastFlags_Click(object sender, RoutedEventArgs e) => Nav(typeof(FastFlagsPage));
        private void OpenMods_Click(object sender, RoutedEventArgs e) => Nav(typeof(ModsPage));
        private void LaunchOverlay_Click(object sender, RoutedEventArgs e) =>
            UpdateOverlayButton(UI.Windows.PerformanceOverlay.ToggleOverlay());
        private void OpenServers_Click(object sender, RoutedEventArgs e) => Nav(typeof(ServerBrowserPage));
        private void OpenOptimizer_Click(object sender, RoutedEventArgs e) => Nav(typeof(HardwareOptPage));
        private void OpenProfiles_Click(object sender, RoutedEventArgs e) => Nav(typeof(GameProfilesPage));
        private void OpenAccounts_Click(object sender, RoutedEventArgs e) => Nav(typeof(AccountsPage));
        private void OpenQuickLaunch_Click(object sender, RoutedEventArgs e) => Nav(typeof(QuickLaunchPage));

        private void Nav(Type page)
        {
            if (Window.GetWindow(this) is UI.Elements.Settings.MainWindow mw) mw.Navigate(page);
        }

        private async Task LoadDashboardAvatarAsync(long userId)
        {
            if (userId <= 0) return;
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
                            DashboardAvatarImage.Source = bmp;
                        });
                        return;
                    }
                }
            }
            catch { }

            await Dispatcher.InvokeAsync(() =>
            {
                DashboardAvatarImage.Source = new BitmapImage(new Uri("pack://application:,,,/Resources/OrionLogo.png"));
            });
        }
    }
}
