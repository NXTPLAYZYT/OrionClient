using System.Windows;
using System.Windows.Media.Animation;

using OrionClient.UI.ViewModels.Settings;

namespace OrionClient.UI.Elements.Settings.Pages
{

    public partial class ShortcutsPage
    {
        public ShortcutsPage()
        {
            DataContext = new ShortcutsViewModel();
            InitializeComponent();
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            var sb = (Storyboard)FindResource("SectionEntrance");
            sb.Begin(this, true);
        }
    }
}
