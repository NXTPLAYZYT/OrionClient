using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;
using OrionClient.Features.ServerBrowser;
using OrionClient.Features.ServerBrowser.Models;

namespace OrionClient.UI.Elements.Settings.Pages
{
    public partial class ServerBrowserPage : UiPage
    {
        private readonly ServerBrowserService _service = new();
        private long _currentPlaceId;
        private string? _nextCursor;
        private string? _prevCursor;

        public ServerBrowserPage()
        {
            InitializeComponent();
        }

        private bool _onlineLoaded;

        private async void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            ((Storyboard)FindResource("SectionEntrance")).Begin(this, true);
            if (!_onlineLoaded)
            {
                _onlineLoaded = true;
                try
                {
                    var games = await new Features.QuickLaunch.QuickLaunchService().SearchGamesAsync("", 8);
                    OnlinePlacesList.ItemsSource = games;
                }
                catch { }
            }
        }

        private async void OnlinePlaceCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: Features.QuickLaunch.SearchResult game })
            {
                PlaceIdInput.Text = game.PlaceId.ToString();
                _currentPlaceId = game.PlaceId;
                _nextCursor = null;
                _prevCursor = null;
                await LoadServersAsync();
            }
        }

        private async void PlaceIdInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                await ExecuteSearchAsync();
        }

        private async void Search_Click(object sender, RoutedEventArgs e) => await ExecuteSearchAsync();

        private async Task ExecuteSearchAsync()
        {
            string raw = PlaceIdInput.Text.Trim();
            if (string.IsNullOrEmpty(raw))
                return;

            long placeId = 0;
            if (!long.TryParse(raw, out placeId))
            {
                var urlMatch = System.Text.RegularExpressions.Regex.Match(raw, @"(?:placeId=|/games/)(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (urlMatch.Success)
                    long.TryParse(urlMatch.Groups[1].Value, out placeId);
            }

            if (placeId <= 0)
            {
                SearchButton.IsEnabled = false;
                LoadingText.Text = $"Resolving \"{raw}\"...";
                var games = await new Features.QuickLaunch.QuickLaunchService().SearchGamesAsync(raw, 1);
                SearchButton.IsEnabled = true;

                if (games.Count == 0)
                {
                    LoadingText.Text = $"No game found matching \"{raw}\". Enter a Place ID, URL, or game name.";
                    return;
                }

                placeId = games[0].PlaceId;
                PlaceIdInput.Text = placeId.ToString();
            }

            _currentPlaceId = placeId;
            _nextCursor = null;
            _prevCursor = null;

            await LoadServersAsync();
        }

        private async Task LoadServersAsync(string? cursor = null)
        {
            SearchButton.IsEnabled = false;
            LoadingText.Text = "Loading servers...";
            ServerList.ItemsSource = null;

            var result = await _service.GetServersAsync(_currentPlaceId, 25, cursor);

            if (result == null)
            {
                LoadingText.Text = "Failed to load servers. Check the Place ID.";
                SearchButton.IsEnabled = true;
                return;
            }

            var servers = result.Data ?? new();   // a malformed response can leave Data null -> NRE
            ServerList.ItemsSource = servers;
            LoadingText.Text = servers.Count == 0 ? "No servers found for this game." : "";

            _nextCursor = result.NextPageCursor;
            _prevCursor = result.PreviousPageCursor;

            PaginationPanel.Visibility = (_nextCursor != null || _prevCursor != null) ? Visibility.Visible : Visibility.Collapsed;
            NextButton.IsEnabled = _nextCursor != null;
            PrevButton.IsEnabled = _prevCursor != null;

            GameInfoCard.Visibility = Visibility.Collapsed;
            try
            {

                var universeResponse = await App.HttpClient.GetStringAsync($"https://apis.roblox.com/universes/v1/places/{_currentPlaceId}/universe");
                var universeData = JsonSerializer.Deserialize<JsonElement>(universeResponse);
                if (universeData.TryGetProperty("universeId", out var uid))
                {
                    var details = await _service.GetGameDetailsAsync(uid.GetInt64());
                    if (details != null)
                    {
                        GameNameText.Text = details.Name;
                        GamePlayingText.Text = $"{details.Playing:N0} playing";
                        GameVisitsText.Text = $"{details.Visits:N0} visits";
                        GameInfoCard.Visibility = Visibility.Visible;
                    }
                }
            }
            catch
            {

            }

            SearchButton.IsEnabled = true;
        }

        private async void NextPage_Click(object sender, RoutedEventArgs e)
        {
            if (_nextCursor != null)
                await LoadServersAsync(_nextCursor);
        }

        private async void PrevPage_Click(object sender, RoutedEventArgs e)
        {
            if (_prevCursor != null)
                await LoadServersAsync(_prevCursor);
        }

        private void JoinServer_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: string serverId })
            {
                var url = ServerBrowserService.BuildJoinUrl(_currentPlaceId, serverId);
                Utilities.ShellExecute(url);
            }
        }

        private void ServerCard_Click(object sender, MouseButtonEventArgs e)
        {
            // The row shows a Hand cursor implying it's clickable; join the row's server,
            // matching the row-click-to-launch behaviour on the QuickLaunch/Screenshots pages.
            if (sender is FrameworkElement { DataContext: ServerInfo server } && !string.IsNullOrEmpty(server.Id))
            {
                var url = ServerBrowserService.BuildJoinUrl(_currentPlaceId, server.Id);
                Utilities.ShellExecute(url);
            }
        }
    }
}
