using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;
using OrionClient.Features.QuickLaunch;

namespace OrionClient.UI.Elements.Settings.Pages
{
    public partial class QuickLaunchPage : UiPage
    {
        private readonly QuickLaunchService _service = new();
        private List<SearchResult> _lastResults = new();

        public QuickLaunchPage() => InitializeComponent();

        private async void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            ((Storyboard)FindResource("SectionEntrance")).Begin(this, true);
            RefreshLists();

            if (_lastResults.Count == 0)
            {
                SearchStatusText.Text = "Loading popular games...";
                _lastResults = await _service.SearchGamesAsync("", 12);
                if (_lastResults.Count > 0)
                {
                    SearchResults.ItemsSource = _lastResults;
                    SearchResults.Visibility = Visibility.Visible;
                    SearchStatusText.Text = $"Showing {_lastResults.Count} popular games.";
                }
                else
                {
                    SearchStatusText.Text = "Enter a game name above to search Roblox.";
                }
            }
        }

        private void RefreshLists()
        {
            FavoritesList.ItemsSource = null;
            FavoritesList.ItemsSource = _service.Favorites;
            NoFavoritesText.Visibility = _service.Favorites.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            RecentList.ItemsSource = null;
            RecentList.ItemsSource = _service.RecentGames;
            NoRecentText.Visibility = _service.RecentGames.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void Search_Click(object sender, RoutedEventArgs e) => await DoSearch();
        private async void Search_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) await DoSearch(); }

        private async Task DoSearch()
        {
            var query = SearchBox.Text?.Trim();
            if (string.IsNullOrEmpty(query)) return;

            SearchButton.IsEnabled = false;
            SearchStatusText.Text = $"Searching for \"{query}\"...";

            try
            {
                _lastResults = await _service.SearchGamesAsync(query, 12);
                SearchResults.ItemsSource = _lastResults;
                SearchResults.Visibility = _lastResults.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                SearchStatusText.Text = _lastResults.Count > 0
                    ? $"Found {_lastResults.Count} game(s) for \"{query}\"."
                    : $"No games found for \"{query}\". Check your internet connection or try another term.";
            }
            finally
            {
                SearchButton.IsEnabled = true;
            }
        }

        private void PlayGame_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: long placeId }) return;
            var game = _lastResults.FirstOrDefault(r => r.PlaceId == placeId);
            if (game != null)
            {
                _service.TrackPlayed(new SavedGame { PlaceId = game.PlaceId, UniverseId = game.UniverseId, Name = game.Name, CreatorName = game.CreatorName });
                _service.LaunchGame(placeId);
                RefreshLists();
            }
        }

        private void FavoriteGame_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: long placeId }) return;
            var game = _lastResults.FirstOrDefault(r => r.PlaceId == placeId);
            if (game != null)
            {
                _service.AddFavorite(new SavedGame { PlaceId = game.PlaceId, UniverseId = game.UniverseId, Name = game.Name, CreatorName = game.CreatorName, ThumbnailUrl = game.ThumbnailUrl });
                RefreshLists();
            }
        }

        private void FavCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: SavedGame game })
                _service.LaunchGame(game.PlaceId);
        }

        private void RecentCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: SavedGame game })
                _service.LaunchGame(game.PlaceId);
        }
    }
}
