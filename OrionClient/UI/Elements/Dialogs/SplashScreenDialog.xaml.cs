using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace OrionClient.UI.Elements.Dialogs
{
    public partial class SplashScreenDialog : Window
    {
        private static Thread? _splashThread;
        private static SplashScreenDialog? _activeInstance;
        private static Dispatcher? _splashDispatcher;
        private static readonly object _syncLock = new();
        private static DateTime _shownAt = DateTime.MinValue;
        private static volatile bool _closeRequested;
        private static CancellationTokenSource? _watchdogCts;

        public SplashScreenDialog(string initialStatus = "Starting OrionClient...")
        {
            InitializeComponent();
            VersionText.Text = $"v{App.Version}";
            StatusText.Text = initialStatus;

            Loaded += (_, _) =>
            {
                if (_closeRequested)
                {
                    try
                    {
                        Close();
                        Dispatcher.CurrentDispatcher.InvokeShutdown();
                    }
                    catch { }
                    return;
                }

                if (FindResource("SplashAnimations") is Storyboard sb)
                {
                    sb.Begin(this, true);
                }
            };
        }

        public static void ShowSplash(string status = "Starting OrionClient...")
        {
            lock (_syncLock)
            {
                _closeRequested = false;
                _shownAt = DateTime.UtcNow;

                // Cancel existing safety watchdog if any
                _watchdogCts?.Cancel();
                _watchdogCts = new CancellationTokenSource();
                var watchdogToken = _watchdogCts.Token;

                // Safety watchdog: Force splash to close after 4.5 seconds maximum no matter what
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(4500, watchdogToken);
                        if (!watchdogToken.IsCancellationRequested)
                        {
                            CloseSplash(0);
                        }
                    }
                    catch { }
                });

                if (_activeInstance != null && _splashDispatcher != null)
                {
                    try
                    {
                        _ = _splashDispatcher.BeginInvoke(() =>
                        {
                            _activeInstance?.SetStatus(status);
                        });
                        return;
                    }
                    catch { }
                }

                var initializedEvent = new ManualResetEventSlim(false);

                _splashThread = new Thread(() =>
                {
                    try
                    {
                        if (_closeRequested)
                        {
                            initializedEvent.Set();
                            return;
                        }

                        _splashDispatcher = Dispatcher.CurrentDispatcher;
                        _activeInstance = new SplashScreenDialog(status);
                        _activeInstance.Loaded += (_, _) => initializedEvent.Set();

                        if (_closeRequested)
                        {
                            _activeInstance = null;
                            _splashDispatcher = null;
                            initializedEvent.Set();
                            return;
                        }

                        _activeInstance.Show();
                        Dispatcher.Run();
                    }
                    catch (Exception ex)
                    {
                        App.Logger.WriteLine("SplashScreenDialog", $"Splash thread error: {ex.Message}");
                        initializedEvent.Set();
                    }
                });

                _splashThread.SetApartmentState(ApartmentState.STA);
                _splashThread.IsBackground = true;
                _splashThread.Start();

                initializedEvent.Wait(500);
            }
        }

        public static void UpdateSplash(string status, double? progressPercent = null)
        {
            lock (_syncLock)
            {
                if (_closeRequested) return;
                if (_activeInstance == null || _splashDispatcher == null) return;

                try
                {
                    _ = _splashDispatcher.BeginInvoke(() =>
                    {
                        _activeInstance?.SetStatus(status, progressPercent);
                    });
                }
                catch { }
            }
        }

        public static void CloseSplash(int minDisplayTimeMs = 300)
        {
            lock (_syncLock)
            {
                _closeRequested = true;
                _watchdogCts?.Cancel();
                _watchdogCts = null;

                var disp = _splashDispatcher;
                var win = _activeInstance;
                _activeInstance = null;
                _splashDispatcher = null;
                _splashThread = null;

                _ = Task.Run(async () =>
                {
                    try
                    {
                        int elapsed = (int)(DateTime.UtcNow - _shownAt).TotalMilliseconds;
                        int remaining = minDisplayTimeMs - elapsed;
                        if (remaining > 0)
                            await Task.Delay(remaining);

                        if (disp != null && win != null)
                        {
                            _ = disp.BeginInvoke(() =>
                            {
                                try
                                {
                                    win.Close();
                                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                                }
                                catch { }
                            });
                        }
                    }
                    catch { }
                });
            }
        }

        public void SetStatus(string status, double? progressPercent = null)
        {
            StatusText.Text = status;

            if (progressPercent.HasValue && progressPercent.Value >= 0)
            {
                IndeterminateBar.Visibility = Visibility.Collapsed;
                DeterminateBar.Visibility = Visibility.Visible;
                double width = Math.Clamp(progressPercent.Value / 100.0 * 250.0, 0, 250);
                DeterminateBar.Width = width;
            }
            else
            {
                DeterminateBar.Visibility = Visibility.Collapsed;
                IndeterminateBar.Visibility = Visibility.Visible;
            }
        }
    }
}
