using System.Windows;
using System.Windows.Input;

using OrionClient.Integrations;
using OrionClient.UI.ViewModels.ContextMenu;

namespace OrionClient.UI.Elements.ContextMenu
{

    public partial class ServerInformation
    {
        public ServerInformation(Watcher watcher)
        {
            DataContext = new ServerInformationViewModel(watcher);
            InitializeComponent();
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
    }
}
