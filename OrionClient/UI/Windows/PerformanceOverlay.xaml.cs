using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OrionClient.Features.PerformanceDashboard;
using OrionClient.Features.PerformanceDashboard.Models;
using OrionClient.Integrations;

namespace OrionClient.UI.Windows
{
    public partial class PerformanceOverlay : Window
    {
        private static PerformanceOverlay? _instance;

        private readonly PerformanceMonitor _monitor = new();
        private ActivityWatcher? _logWatcher;
        private double _fps;
        private int _ping;
        private bool _isCollapsed;
        private bool _isMonitoring;

        public static bool IsOverlayVisible => _instance != null && _instance.IsVisible;

        public static event Action<bool>? VisibilityChanged;

        public static bool ToggleOverlay()
        {
            if (_instance != null && _instance.IsVisible)
            {
                _instance.HideOverlay();
                return false;
            }

            ShowOverlay();
            return true;
        }

        public static void ShowOverlay()
        {
            if (_instance == null)
                _instance = new PerformanceOverlay();

            if (!_instance.IsVisible)
                _instance.Show();

            _instance.Activate();
            _instance.StartTelemetry();
            VisibilityChanged?.Invoke(true);
        }

        public PerformanceOverlay()
        {
            InitializeComponent();

            _monitor.OnSnapshot += snapshot => Dispatcher.BeginInvoke(() => UpdateUI(snapshot));
            _monitor.OnProcessLost += () => Dispatcher.BeginInvoke(() => SetStatus(false));

            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                    HideOverlay();
            };

            Loaded += (_, _) => StartTelemetry();
            Closed += (_, _) =>
            {
                StopTelemetry();
                _monitor.Dispose();
                if (ReferenceEquals(_instance, this))
                    _instance = null;
                VisibilityChanged?.Invoke(false);
            };
        }

        private void StartTelemetry()
        {
            if (_isMonitoring) return;
            _isMonitoring = true;
            _monitor.Start();
            StartLogWatch();
        }

        private void StopTelemetry()
        {
            _isMonitoring = false;
            _monitor.Stop();
            _logWatcher?.Dispose();
            _logWatcher = null;
        }

        public void HideOverlay()
        {
            StopTelemetry();
            Hide();
            VisibilityChanged?.Invoke(false);
        }

        private void StartLogWatch()
        {
            if (_logWatcher != null) return;

            try
            {
                _logWatcher = new ActivityWatcher();
                _logWatcher.OnLogEntry += (_, line) =>
                {
                    if (line.Contains("[FLog::ClientProfiler]") && line.Contains("framerate"))
                    {
                        var m = Regex.Match(line, @"framerate:\s*([\d.]+)");
                        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var fps))
                            _fps = fps;
                    }

                    if (line.Contains("[FLog::Network]") && line.Contains("ping:"))
                    {
                        var m = Regex.Match(line, @"ping:\s*(\d+)");
                        if (m.Success && int.TryParse(m.Groups[1].Value, out var ping))
                            _ping = ping;
                    }

                    if (line.Contains("UDMUX Address ="))
                    {
                        var m = Regex.Match(line, @"UDMUX Address = ([0-9.]+)");
                        if (m.Success)
                            _monitor.SetServerAddress(m.Groups[1].Value);
                    }
                    else if (!string.IsNullOrEmpty(_logWatcher?.Data.MachineAddress))
                    {
                        _monitor.SetServerAddress(_logWatcher.Data.MachineAddress);
                    }

                    _monitor.SetLogData(_fps, _ping);
                };
                _ = _logWatcher.Start();
            }
            catch { }
        }

        private void SetStatus(bool robloxRunning)
        {
            StatusDot.Fill = robloxRunning
                ? new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E))
                : new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            StatusDot.ToolTip = robloxRunning ? "Roblox active" : "Waiting for Roblox";
            HeaderTitle.Text = robloxRunning ? "Performance" : "Waiting for Roblox";
        }

        private void UpdateUI(PerformanceSnapshot s)
        {
            SetStatus(s.IsRobloxRunning);

            int targetFps = s.TargetFps > 0 ? s.TargetFps : 60;
            if (targetFps >= 9999) targetFps = Features.FPSUnlocker.SmartFPSService.GetMonitorRefreshRate();

            double displayFps = s.Fps > 0 ? s.Fps : (s.IsRobloxRunning ? targetFps : 0);

            string fpsStr = displayFps > 0 ? $"{Math.Round(displayFps)}" : "--";
            string cpuStr = s.IsRobloxRunning ? $"{s.CpuPercent:F0}%" : "--%";
            string ramStr = s.IsRobloxRunning ? $"{s.RamMB:F0} MB" : "-- MB";
            string pingStr = s.PingMs > 0 ? $"{s.PingMs} ms" : "-- ms";

            FpsText.Text = fpsStr;
            CpuText.Text = cpuStr;
            RamText.Text = ramStr;
            PingText.Text = pingStr;

            CompactStatsText.Text = $"{fpsStr} FPS · {cpuStr} · {ramStr} · {pingStr}";
        }

        private void Collapse_Click(object sender, RoutedEventArgs e)
        {
            _isCollapsed = !_isCollapsed;
            StatsPanel.Visibility = _isCollapsed ? Visibility.Collapsed : Visibility.Visible;
            CompactStatsText.Visibility = _isCollapsed ? Visibility.Visible : Visibility.Collapsed;
            CollapseBtn.Content = _isCollapsed ? "+" : "—";
        }

        private void Hide_Click(object sender, RoutedEventArgs e) => HideOverlay();

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                DragMove();
        }
    }
}
