using System.Windows;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;
using OrionClient.Features.NetworkOptimizer;

namespace OrionClient.UI.Elements.Settings.Pages
{
    public partial class NetworkPage : UiPage
    {
        private readonly NetworkOptService _net = new();
        private int? _discoveredMtu;

        public NetworkPage() => InitializeComponent();

        private void Page_Loaded_Anim(object sender, RoutedEventArgs e)
        {
            ((Storyboard)FindResource("SectionEntrance")).Begin(this, true);
            PopulateAdaptersAndDns();
        }

        private void PopulateAdaptersAndDns()
        {
            var adapters = NetworkOptService.GetActiveAdapterNames();
            AdapterCombo.ItemsSource = adapters;
            if (adapters.Count > 0 && AdapterCombo.SelectedIndex < 0)
                AdapterCombo.SelectedIndex = 0;

            DnsCombo.ItemsSource = NetworkOptService.DnsServers;
            if (NetworkOptService.DnsServers.Length > 0 && DnsCombo.SelectedIndex < 0)
                DnsCombo.SelectedIndex = 0;
        }

        private async void TestPing_Click(object sender, RoutedEventArgs e)
        {
            PingStatus.Text = "Testing Roblox edge endpoints...";
            var result = await _net.PingRobloxAsync();
            PingStatus.Text = result.AvgPing > 0
                ? $"Average ping: {result.AvgPing} ms ({result.Endpoints.Count} endpoints)"
                : "Could not reach Roblox endpoints via ICMP";
        }

        private async void Benchmark_Click(object sender, RoutedEventArgs e)
        {
            DnsResults.ItemsSource = null;
            var results = await _net.BenchmarkDnsAsync();
            DnsResults.ItemsSource = results;

            var fastest = results.FirstOrDefault(r => r.AvgMs > 0);
            if (fastest != null)
            {
                DnsCombo.SelectedItem = fastest.Server;
                ApplyDnsStatus.Text = $"Fastest detected: {fastest.Server.Name} ({fastest.AvgMs} ms)";
            }
        }

        private async void Mtu_Click(object sender, RoutedEventArgs e)
        {
            MtuStatus.Text = "Discovering optimal MTU...";
            var mtu = await _net.DiscoverMtuAsync();
            _discoveredMtu = mtu;
            MtuStatus.Text = $"Optimal MTU: {mtu} bytes (ready to apply to FastFlags)";
        }

        private void ApplyNetFlags_Click(object sender, RoutedEventArgs e)
        {
            int count = NetworkOptService.ApplyNetworkFastFlags(_discoveredMtu);
            int mtuUsed = _discoveredMtu is >= 576 and <= 1500 ? _discoveredMtu.Value : 1380;
            NetFlagsStatus.Text = $"Applied {count} public network FastFlags (DFIntConnectionMTUSize={mtuUsed}, DFIntMaxFrameBufferSize=4).";
        }

        private void ResetNetFlags_Click(object sender, RoutedEventArgs e)
        {
            NetworkOptService.ResetNetworkFastFlags();
            NetFlagsStatus.Text = "Reset managed network FastFlags to Roblox defaults.";
        }

        private async void FlushDns_Click(object sender, RoutedEventArgs e)
        {
            FlushDnsStatus.Text = "Flushing DNS resolver cache...";
            var (_, msg) = await NetworkOptService.FlushDnsAsync();
            FlushDnsStatus.Text = msg;
        }

        private async void ApplyDns_Click(object sender, RoutedEventArgs e)
        {
            if (AdapterCombo.SelectedItem is not string adapter)
            {
                ApplyDnsStatus.Text = "No active network adapter selected.";
                return;
            }
            if (DnsCombo.SelectedItem is not DnsServer server)
            {
                ApplyDnsStatus.Text = "Select a DNS provider first.";
                return;
            }

            ApplyDnsStatus.Text = $"Applying {server.Name} to {adapter}...";
            var (_, msg) = await NetworkOptService.ApplySystemDnsAsync(adapter, server);
            ApplyDnsStatus.Text = msg;
        }

        private async void ResetDns_Click(object sender, RoutedEventArgs e)
        {
            if (AdapterCombo.SelectedItem is not string adapter)
            {
                ApplyDnsStatus.Text = "No active network adapter selected.";
                return;
            }

            ApplyDnsStatus.Text = $"Restoring DHCP DNS on {adapter}...";
            var (_, msg) = await NetworkOptService.ResetSystemDnsToDhcpAsync(adapter);
            ApplyDnsStatus.Text = msg;
        }
    }
}
