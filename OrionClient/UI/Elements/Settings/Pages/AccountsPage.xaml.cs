using System.Windows;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;
using OrionClient.Features.AccountSwitcher;

namespace OrionClient.UI.Elements.Settings.Pages
{
    public partial class AccountsPage : UiPage
    {
        private readonly AccountManager _manager = new();
        private bool _isAdding;
        private CancellationTokenSource? _chromeLoginCts;

        public AccountsPage() => InitializeComponent();

        private async void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            ((Storyboard)FindResource("SectionEntrance")).Begin(this, true);
            AccountManager.AccountsChanged -= OnAccountsChanged;
            AccountManager.AccountsChanged += OnAccountsChanged;
            RefreshList();

            try
            {
                var (added, _, _) = await _manager.AutoDetectAccountsAsync();
                if (added > 0)
                    RefreshList();
            }
            catch { }
        }

        private void OnPageUnloaded(object sender, RoutedEventArgs e)
        {
            AccountManager.AccountsChanged -= OnAccountsChanged;
        }

        private void OnAccountsChanged()
        {
            Dispatcher.BeginInvoke(() =>
            {
                _manager.Reload();
                RefreshList();
            });
        }

        private void RefreshList()
        {
            var accounts = _manager.Accounts.OrderByDescending(a => a.LastUsed ?? a.AddedAt).ToList();
            foreach (var a in accounts)
                a.IsActive = a.UserId == _manager.ActiveUserId;
            AccountsList.ItemsSource = null;
            AccountsList.ItemsSource = accounts;
            S3.Visibility = accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            (Window.GetWindow(this) as UI.Elements.Settings.MainWindow)?.RefreshShellStatus();
        }

        private async void ChromeLogin_Click(object sender, RoutedEventArgs e)
        {
            if (_isAdding) return;
            _isAdding = true;
            ChromeLoginButton.IsEnabled = false;
            LoginStatusBanner.Visibility = Visibility.Visible;
            _chromeLoginCts = new CancellationTokenSource();

            try
            {
                string? cookie = await ChromeLoginService.LoginAndCaptureCookieAsync(
                    c => _manager.ValidateCookieAsync(c),
                    _chromeLoginCts.Token);

                if (string.IsNullOrEmpty(cookie))
                    return;

                var account = await _manager.AddAccountAsync(cookie);
                if (account != null)
                {
                    _manager.SwitchAccount(account.UserId);
                    RefreshList();
                    Frontend.ShowMessageBox($"Logged in and saved @{account.Username} as active account.", MessageBoxImage.Information);
                }
                else
                {
                    Frontend.ShowMessageBox("Failed to verify the captured Roblox cookie.", MessageBoxImage.Warning);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Frontend.ShowMessageBox($"Chrome login failed: {ex.Message}", MessageBoxImage.Error);
            }
            finally
            {
                _chromeLoginCts?.Dispose();
                _chromeLoginCts = null;
                LoginStatusBanner.Visibility = Visibility.Collapsed;
                ChromeLoginButton.IsEnabled = true;
                _isAdding = false;
            }
        }

        private void CancelChromeLogin_Click(object sender, RoutedEventArgs e)
        {
            _chromeLoginCts?.Cancel();
        }

        private async void RefreshAccounts_Click(object sender, RoutedEventArgs e)
        {
            RefreshButton.IsEnabled = false;
            try
            {
                await _manager.AutoDetectAccountsAsync();
                await _manager.RefreshAllAsync();
                RefreshList();
            }
            finally
            {
                RefreshButton.IsEnabled = true;
            }
        }

        private void SetActiveAccount_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: long userId })
            {
                var account = _manager.Accounts.FirstOrDefault(a => a.UserId == userId);
                if (account == null) return;

                if (_manager.SwitchAccount(userId))
                {
                    RefreshList();
                    Frontend.ShowMessageBox($"Active account switched to @{account.Username}.", MessageBoxImage.Information);
                }
                else
                {
                    Frontend.ShowMessageBox("Failed to switch account. Cookie may be missing or expired.", MessageBoxImage.Warning);
                }
            }
        }

        private void LaunchWithAccount_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: long userId })
            {
                if (!App.Settings.Prop.MultiInstanceLaunching)
                {
                    App.Settings.Prop.MultiInstanceLaunching = true;
                    App.Settings.Save();
                }

                UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
                if (LaunchHandler.LaunchRobloxDetached(userId))
                    RefreshList();
            }
        }

        private async void OpenChromeAccount_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: long userId }) return;

            var cookie = _manager.GetCookie(userId);
            if (string.IsNullOrEmpty(cookie))
            {
                Frontend.ShowMessageBox("Saved cookie not found for this account.", MessageBoxImage.Warning);
                return;
            }

            try
            {
                _manager.SwitchAccount(userId);
                RefreshList();
                await ChromeLoginService.OpenAccountInChromeAsync(userId, cookie);
            }
            catch (Exception ex)
            {
                Frontend.ShowMessageBox($"Failed to open Chrome session: {ex.Message}", MessageBoxImage.Error);
            }
        }

        private void RemoveAccount_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: long userId })
            {
                _manager.RemoveAccount(userId);
                RefreshList();
            }
        }
    }
}
