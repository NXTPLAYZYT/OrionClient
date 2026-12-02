using System.Windows;
using System.Windows.Media.Animation;
using OrionClient.UI.ViewModels.Settings;

namespace OrionClient.UI.Elements.Settings.Pages
{

    public partial class OrionClientPage
    {
        public OrionClientPage()
        {
            DataContext = new OrionClientViewModel();
            InitializeComponent();
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            var sb = (Storyboard)FindResource("SectionEntrance");
            sb.Begin(this, true);
        }
    }
}
