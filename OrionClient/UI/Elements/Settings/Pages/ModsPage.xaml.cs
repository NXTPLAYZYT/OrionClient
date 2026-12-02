using System.Windows;
using System.Windows.Media.Animation;
using OrionClient.UI.ViewModels.Settings;

namespace OrionClient.UI.Elements.Settings.Pages
{

    public partial class ModsPage
    {
        public ModsPage()
        {
            DataContext = new ModsViewModel();
            InitializeComponent();
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            var sb = (Storyboard)FindResource("SectionEntrance");
            sb.Begin(this, true);
        }
    }
}
