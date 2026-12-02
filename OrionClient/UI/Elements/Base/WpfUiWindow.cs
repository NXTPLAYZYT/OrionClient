using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using OrionClient.Extensions;
using Wpf.Ui.Controls;

namespace OrionClient.UI.Elements.Base
{
    public abstract class WpfUiWindow : UiWindow
    {
        protected IntPtr Handle
        {
            get
            {
                if (!Dispatcher.CheckAccess())
                    return (IntPtr)Dispatcher.Invoke(() => InteropHelper.Handle);
                return InteropHelper.Handle;
            }
        }

        public WpfUiWindow()
        {
            ApplyTheme();
            ApplyIcon();
        }

        private void ApplyIcon()
        {
            try
            {
                Icon = Properties.Resources.IconOrionClient.GetImageSource();
            }
            catch { }
        }

        public void ApplyTheme()
        {

            ForceMonochromeAccent();

#if QA_BUILD
            this.BorderBrush = Brushes.Red;
            this.BorderThickness = new Thickness(4);
#endif
        }

        private static void ForceMonochromeAccent()
        {
            var res = Application.Current.Resources;

            var primary = Color.FromRgb(0x8B, 0x5C, 0xF6);
            var secondary = Color.FromRgb(0xA7, 0x8B, 0xFA);
            var tertiary = Color.FromRgb(0x7C, 0x3A, 0xED);

            res["SystemAccentColor"] = primary;
            res["SystemAccentColorPrimary"] = primary;
            res["SystemAccentColorSecondary"] = secondary;
            res["SystemAccentColorTertiary"] = tertiary;

            res["SystemAccentColorBrush"] = new SolidColorBrush(primary);
            res["SystemAccentColorPrimaryBrush"] = new SolidColorBrush(primary);
            res["SystemAccentColorSecondaryBrush"] = new SolidColorBrush(secondary);
            res["SystemAccentColorTertiaryBrush"] = new SolidColorBrush(tertiary);

            res["AccentTextFillColorPrimaryBrush"] = new SolidColorBrush(secondary);
            res["AccentTextFillColorSecondaryBrush"] = new SolidColorBrush(primary);
            res["AccentTextFillColorTertiaryBrush"] = new SolidColorBrush(Color.FromRgb(0xDD, 0xD6, 0xFE));

            res["AccentFillColorDefaultBrush"] = new SolidColorBrush(primary);
            res["AccentFillColorSecondaryBrush"] = new SolidColorBrush(secondary);
            res["AccentFillColorTertiaryBrush"] = new SolidColorBrush(tertiary);

            res["SystemFillColorAttentionBrush"] = new SolidColorBrush(primary);
            res["AccentFillColorSelectedTextBackgroundBrush"] = new SolidColorBrush(tertiary);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            if (App.Settings.Prop.WPFSoftwareRender || App.LaunchSettings.NoGPUFlag.Active)
            {
                if (PresentationSource.FromVisual(this) is HwndSource hwndSource)
                    hwndSource.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
            }

            base.OnSourceInitialized(e);
        }
    }
}
