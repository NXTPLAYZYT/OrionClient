using System.Windows;
using System.Windows.Media.Animation;
using Wpf.Ui.Controls;
using OrionClient.Features.FPSUnlocker;
using OrionClient.Features.HardwareOptimizer;
using OrionClient.Features.HardwareOptimizer.Models;
using OrionClient.UI.Controls.Rift;

namespace OrionClient.UI.Elements.Settings.Pages
{
    public partial class HardwareOptPage : UiPage
    {
        private HardwareInfo? _hwInfo;
        private Dictionary<string, object>? _selectedFlags;
        private OptimizerPreset _activePreset = OptimizerPreset.Recommended;

        public HardwareOptPage() => InitializeComponent();

        private void Page_Loaded_Anim(object sender, RoutedEventArgs e)
        {
            ((Storyboard)FindResource("SectionEntrance")).Begin(this, true);
            DetectAndDisplay();
        }

        private void DetectAndDisplay()
        {
            _hwInfo = HardwareDetector.Detect();

            CpuText.Text = _hwInfo.CpuName;
            CpuCoresText.Text = $"{_hwInfo.CpuCores} cores · {_hwInfo.CpuMaxClockMHz} MHz";
            GpuText.Text = _hwInfo.GpuName;
            GpuVramText.Text = _hwInfo.GpuVramBytes > 0
                ? $"{_hwInfo.GpuVramBytes / (1024 * 1024)} MB VRAM"
                : (_hwInfo.IsIntegratedGpu ? "Integrated GPU" : "Shared VRAM");
            RamText.Text = $"{_hwInfo.TotalRamGB:F1} GB";
            DisplayText.Text = $"{_hwInfo.MonitorWidth}×{_hwInfo.MonitorHeight} · {_hwInfo.MonitorRefreshRate}Hz";

            TierText.Text = _hwInfo.Tier.ToString().ToUpperInvariant();
            UpdatePresetSelection();
        }

        private void UpdatePresetSelection()
        {
            if (_hwInfo == null) return;

            _selectedFlags = OptimalConfigGenerator.GeneratePreset(_activePreset, _hwInfo);
            TierDescription.Text = OptimalConfigGenerator.GetPresetDescription(_activePreset, _hwInfo.Tier);
            FlagCountText.Text = $"{_selectedFlags.Count} public FastFlags";
            FlagsList.ItemsSource = _selectedFlags.ToList();

            ApplyButton.Content = "Apply Optimization";
            ApplyButton.IsEnabled = true;

            SetPresetButtonVariant(PresetRecommendedBtn, _activePreset == OptimizerPreset.Recommended);
            SetPresetButtonVariant(PresetCompetitiveBtn, _activePreset == OptimizerPreset.CompetitiveFps);
            SetPresetButtonVariant(PresetBalancedBtn, _activePreset == OptimizerPreset.Balanced);
            SetPresetButtonVariant(PresetUltraLowBtn, _activePreset == OptimizerPreset.UltraLow);
            SetPresetButtonVariant(PresetQualityBtn, _activePreset == OptimizerPreset.VisualQuality);
        }

        private static void SetPresetButtonVariant(RiftButton btn, bool active) =>
            btn.Variant = active ? RiftButtonVariant.Primary : RiftButtonVariant.Secondary;

        private void SelectPreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RiftButton { Tag: string tag } && Enum.TryParse<OptimizerPreset>(tag, out var preset))
            {
                _activePreset = preset;
                UpdatePresetSelection();
            }
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedFlags == null || _selectedFlags.Count == 0) return;

            foreach (var kv in _selectedFlags)
                App.FastFlags.SetValue(kv.Key, kv.Value);

            App.FastFlags.Save();

            if (_selectedFlags.TryGetValue("DFIntTaskSchedulerTargetFps", out var fpsObj)
                && int.TryParse(fpsObj?.ToString(), out int targetFps))
            {
                SmartFPSService.SetInGameFramerateCap(targetFps);
            }

            ApplyButton.Content = $"Applied ({_selectedFlags.Count} flags)";
            App.Logger.WriteLine("GameOptimizer", $"Applied {_activePreset} preset ({_selectedFlags.Count} flags)");
        }

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            foreach (var key in OptimalConfigGenerator.ManagedFlagKeys)
                App.FastFlags.SetValue(key, null);

            App.FastFlags.Save();
            ApplyButton.Content = "Apply Optimization";
            ResetButton.Content = "Reset Done";
            App.Logger.WriteLine("GameOptimizer", "Cleared managed optimizer FastFlags");
        }

        private void Redetect_Click(object sender, RoutedEventArgs e) => DetectAndDisplay();
    }
}
