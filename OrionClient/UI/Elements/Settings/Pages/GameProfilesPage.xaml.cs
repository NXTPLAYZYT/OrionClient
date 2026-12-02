using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;
using OrionClient.Features.GameProfiles;
using OrionClient.Features.GameProfiles.Models;
using OrionClient.Features.QuickLaunch;

namespace OrionClient.UI.Elements.Settings.Pages
{
    public partial class GameProfilesPage : UiPage
    {
        private readonly GameProfileManager _manager = new();
        private readonly QuickLaunchService _quickLaunch = new();
        private List<SearchResult> _onlineGames = new();

        public GameProfilesPage()
        {
            InitializeComponent();
        }

        private async void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            ((Storyboard)FindResource("SectionEntrance")).Begin(this, true);
            AutoDetectToggle.IsChecked = _manager.AutoDetectEnabled;
            RefreshProfiles();

            if (_onlineGames.Count == 0)
                await LoadOnlineGamesAsync("");
        }

        private void RefreshProfiles()
        {
            var profiles = _manager.Profiles.Values
                .OrderByDescending(p => p.LastPlayed ?? p.CreatedAt)
                .ToList();

            ProfilesList.ItemsSource = profiles;
            NoProfilesHint.Visibility = profiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async Task LoadOnlineGamesAsync(string query)
        {
            OnlineSearchBtn.IsEnabled = false;
            OnlineStatusText.Text = string.IsNullOrWhiteSpace(query)
                ? "Fetching popular Roblox games..."
                : $"Searching Roblox for \"{query}\"...";

            try
            {
                _onlineGames = await _quickLaunch.SearchGamesAsync(query, 12);
                OnlineGamesList.ItemsSource = _onlineGames;
                OnlineStatusText.Text = _onlineGames.Count > 0
                    ? $"Showing {_onlineGames.Count} online game(s). Click Add Profile on any game."
                    : "No games found online. Check your internet connection or try another search.";
            }
            catch
            {
                OnlineStatusText.Text = "Failed to fetch online games.";
            }
            finally
            {
                OnlineSearchBtn.IsEnabled = true;
            }
        }

        private async void OnlineSearch_Click(object sender, RoutedEventArgs e)
            => await LoadOnlineGamesAsync(OnlineSearchBox.Text?.Trim() ?? "");

        private async void OnlineSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                await LoadOnlineGamesAsync(OnlineSearchBox.Text?.Trim() ?? "");
        }

        private void AddOnlineProfile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: long placeId })
                return;

            var game = _onlineGames.FirstOrDefault(g => g.PlaceId == placeId);
            if (game == null)
                return;

            if (_manager.GetProfile(placeId) != null)
            {
                Frontend.ShowMessageBox($"A profile for {game.Name} already exists.", MessageBoxImage.Information);
                return;
            }

            _manager.SetProfile(new GameProfile
            {
                PlaceId = game.PlaceId,
                Name = game.Name
            });
            RefreshProfiles();
        }

        private async void AddProfile_Click(object sender, RoutedEventArgs e)
        {
            var inputText = UI.Controls.Rift.RiftInputDialog.Show(
                "Add Game Profile",
                "Enter a Roblox Place ID, game URL, or game name:");

            if (string.IsNullOrWhiteSpace(inputText))
                return;

            inputText = inputText.Trim();
            long placeId = 0;
            string resolvedName = "";

            if (!long.TryParse(inputText, out placeId))
            {
                var urlMatch = Regex.Match(inputText, @"(?:placeId=|/games/)(\d+)", RegexOptions.IgnoreCase);
                if (urlMatch.Success)
                    long.TryParse(urlMatch.Groups[1].Value, out placeId);
            }

            if (placeId <= 0)
            {
                var matches = await _quickLaunch.SearchGamesAsync(inputText, 1);
                if (matches.Count > 0)
                {
                    placeId = matches[0].PlaceId;
                    resolvedName = matches[0].Name;
                }
            }
            else
            {
                try
                {
                    var univJson = await App.HttpClient.GetStringAsync($"https://apis.roblox.com/universes/v1/places/{placeId}/universe");
                    var univDoc = JsonSerializer.Deserialize<JsonElement>(univJson);
                    if (univDoc.TryGetProperty("universeId", out var uid))
                    {
                        var details = await new Features.ServerBrowser.ServerBrowserService().GetGameDetailsAsync(uid.GetInt64());
                        if (details != null && !string.IsNullOrWhiteSpace(details.Name))
                            resolvedName = details.Name;
                    }
                }
                catch { }
            }

            if (placeId <= 0)
            {
                Frontend.ShowMessageBox("Could not find a matching Roblox experience. Try a valid Place ID or game URL.", MessageBoxImage.Warning);
                return;
            }

            if (_manager.GetProfile(placeId) != null)
            {
                Frontend.ShowMessageBox("A profile for this Place ID already exists.", MessageBoxImage.Warning);
                return;
            }

            var gameName = UI.Controls.Rift.RiftInputDialog.Show(
                "Game Name",
                "Enter a name for this profile:",
                string.IsNullOrEmpty(resolvedName) ? $"Game {placeId}" : resolvedName);

            if (gameName == null)
                return;

            _manager.SetProfile(new GameProfile
            {
                PlaceId = placeId,
                Name = string.IsNullOrWhiteSpace(gameName) ? $"Game {placeId}" : gameName.Trim(),
            });
            RefreshProfiles();
        }

        private void DeleteProfile_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: long placeId })
            {
                _manager.RemoveProfile(placeId);
                RefreshProfiles();
            }
        }

        private void AutoDetect_Changed(object sender, RoutedEventArgs e)
        {
            _manager.AutoDetectEnabled = AutoDetectToggle.IsChecked == true;
        }

        private void ProfileEnabled_Changed(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: GameProfile profile })
                _manager.SetProfile(profile);
        }
    }
}
