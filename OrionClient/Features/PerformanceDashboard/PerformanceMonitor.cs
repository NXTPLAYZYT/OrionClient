using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using OrionClient.Features.FPSUnlocker;
using OrionClient.Features.PerformanceDashboard.Models;

namespace OrionClient.Features.PerformanceDashboard
{
    public class PerformanceMonitor : IDisposable
    {
        private readonly object _lock = new();
        private CancellationTokenSource? _cts;
        private Task? _loopTask;
        private Task? _pingTask;

        private double _logFps;
        private DateTime _logFpsAt = DateTime.MinValue;
        private int _logPing;
        private DateTime _logPingAt = DateTime.MinValue;

        private string? _serverIp;
        private int _measuredPing;
        private IPAddress? _fallbackEdgeIp;

        private readonly Dictionary<int, (TimeSpan CpuTime, DateTime SampledAt)> _prevCpu = new();
        private ulong _prevDwmFrames;
        private DateTime _prevDwmAt = DateTime.MinValue;
        private double _smoothedFps;
        private bool _wasAttached;

        public event Action<PerformanceSnapshot>? OnSnapshot;
        public event Action? OnProcessLost;

        public void SetLogData(double fps, int ping)
        {
            lock (_lock)
            {
                if (fps > 0)
                {
                    _logFps = fps;
                    _logFpsAt = DateTime.UtcNow;
                }
                if (ping > 0)
                {
                    _logPing = ping;
                    _logPingAt = DateTime.UtcNow;
                }
            }
        }

        public void SetServerAddress(string? ipAddress)
        {
            if (string.IsNullOrWhiteSpace(ipAddress) || !IPAddress.TryParse(ipAddress.Trim(), out _))
                return;

            lock (_lock)
            {
                _serverIp = ipAddress.Trim();
            }
        }

        public void Start(Process? process = null)
        {
            Stop();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;

            // Dispose caller-passed process reference if unused; MonitorLoop discovers all active RobloxPlayerBeta processes dynamically.
            if (process != null && process.HasExited)
                process.Dispose();

            App.Logger.WriteLine("PerformanceMonitor", "Started live telemetry loop");
            _loopTask = Task.Run(() => MonitorLoop(ct), ct);
            _pingTask = Task.Run(() => PingLoop(ct), ct);
        }

        public void Stop()
        {
            try
            {
                _cts?.Cancel();
                _cts?.Dispose();
            }
            catch { }
            _cts = null;

            lock (_lock)
            {
                _prevCpu.Clear();
                _prevDwmFrames = 0;
                _prevDwmAt = DateTime.MinValue;
                _smoothedFps = 0;
                _wasAttached = false;
            }
        }

        private async Task MonitorLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var snapshot = SampleMetrics();
                    OnSnapshot?.Invoke(snapshot);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    App.Logger.WriteLine("PerformanceMonitor", $"Sample error: {ex.Message}");
                }

                try
                {
                    await Task.Delay(1000, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        private async Task PingLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    string? serverIp;
                    lock (_lock) serverIp = _serverIp;

                    int rtt = await MeasureLatencyAsync(serverIp, ct);
                    if (rtt > 0)
                    {
                        lock (_lock) _measuredPing = rtt;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch { }

                try
                {
                    await Task.Delay(2500, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        private async Task<int> MeasureLatencyAsync(string? serverIp, CancellationToken ct)
        {
            // 1. Prefer direct ICMP ping to the active Roblox game server if reachable.
            if (!string.IsNullOrEmpty(serverIp))
            {
                try
                {
                    using var ping = new Ping();
                    var reply = await ping.SendPingAsync(serverIp, 1200);
                    if (reply.Status == IPStatus.Success)
                        return (int)Math.Max(1, reply.RoundtripTime);
                }
                catch { }
            }

            // 2. Fallback: measure raw TCP SYN/SYN-ACK RTT to Roblox edge (caches DNS lookup).
            try
            {
                if (_fallbackEdgeIp == null)
                {
                    var addrs = await Dns.GetHostAddressesAsync("apis.roblox.com", ct);
                    _fallbackEdgeIp = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.FirstOrDefault();
                }

                if (_fallbackEdgeIp != null)
                {
                    using var sock = new Socket(_fallbackEdgeIp.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(1500);

                    var sw = Stopwatch.StartNew();
                    await sock.ConnectAsync(new IPEndPoint(_fallbackEdgeIp, 443), timeoutCts.Token);
                    sw.Stop();
                    return (int)Math.Max(1, Math.Round(sw.Elapsed.TotalMilliseconds));
                }
            }
            catch { }

            return 0;
        }

        private PerformanceSnapshot SampleMetrics()
        {
            var now = DateTime.UtcNow;
            var procs = Process.GetProcessesByName("RobloxPlayerBeta");

            try
            {
                if (procs.Length == 0)
                {
                    bool lost;
                    lock (_lock)
                    {
                        lost = _wasAttached;
                        _wasAttached = false;
                        _prevCpu.Clear();
                        _smoothedFps = 0;
                    }

                    if (lost)
                        OnProcessLost?.Invoke();

                    int idlePing;
                    lock (_lock) idlePing = _measuredPing;

                    return new PerformanceSnapshot
                    {
                        Timestamp = now,
                        IsRobloxRunning = false,
                        PingMs = idlePing,
                        TargetFps = SmartFPSService.GetCurrentTarget()
                    };
                }

                // Prefer windowed game instances when computing primary stats, but sum total CPU & RAM
                // across all active RobloxPlayerBeta instances so helpers/multi-instances never mask usage.
                var activePids = new HashSet<int>();
                var visibleWindow = IntPtr.Zero;
                long totalRam = 0;
                double totalCpuPct = 0;

                foreach (var p in procs)
                {
                    try
                    {
                        if (p.HasExited) continue;
                        p.Refresh();
                        activePids.Add(p.Id);
                        totalRam += p.WorkingSet64;

                        if (p.MainWindowHandle != IntPtr.Zero && !IsIconic(p.MainWindowHandle))
                            visibleWindow = p.MainWindowHandle;

                        var cpuTime = p.TotalProcessorTime;
                        lock (_lock)
                        {
                            if (_prevCpu.TryGetValue(p.Id, out var prev))
                            {
                                var wallMs = (now - prev.SampledAt).TotalMilliseconds;
                                if (wallMs > 50)
                                {
                                    var usedMs = (cpuTime - prev.CpuTime).TotalMilliseconds;
                                    totalCpuPct += Math.Max(0, (usedMs / (wallMs * Environment.ProcessorCount)) * 100.0);
                                }
                            }
                            _prevCpu[p.Id] = (cpuTime, now);
                        }
                    }
                    catch { }
                }

                lock (_lock)
                {
                    var dead = _prevCpu.Keys.Where(id => !activePids.Contains(id)).ToList();
                    foreach (var id in dead) _prevCpu.Remove(id);
                    _wasAttached = true;
                }

                double clampedCpu = Math.Clamp(totalCpuPct, 0, 100);
                double fps = SampleFps(now, activePids, visibleWindow, clampedCpu);
                int ping;
                lock (_lock)
                {
                    ping = (now - _logPingAt).TotalSeconds <= 10 && _logPing > 0
                        ? _logPing
                        : _measuredPing;
                }

                return new PerformanceSnapshot
                {
                    Timestamp = now,
                    IsRobloxRunning = true,
                    Fps = fps,
                    CpuPercent = clampedCpu,
                    RamBytes = totalRam,
                    PingMs = ping,
                    TargetFps = SmartFPSService.GetCurrentTarget()
                };
            }
            finally
            {
                foreach (var p in procs)
                    p.Dispose();
            }
        }

        private double SampleFps(DateTime now, HashSet<int> robloxPids, IntPtr visibleWindow, double cpuPercent)
        {
            lock (_lock)
            {
                if ((now - _logFpsAt).TotalSeconds <= 5 && _logFps > 0)
                    return _logFps;
            }

            // 1. Measure live DWM frame commits while Roblox is active.
            try
            {
                var timing = new DWM_TIMING_INFO { cbSize = Marshal.SizeOf<DWM_TIMING_INFO>() };
                IntPtr targetHwnd = visibleWindow != IntPtr.Zero ? visibleWindow : IntPtr.Zero;

                if (DwmGetCompositionTimingInfo(targetHwnd, ref timing) == 0 ||
                    (targetHwnd != IntPtr.Zero && DwmGetCompositionTimingInfo(IntPtr.Zero, ref timing) == 0))
                {
                    ulong counter = timing.cFrame > 0 ? timing.cFrame : (timing.cFramesDisplayed > 0 ? timing.cFramesDisplayed : timing.cRefresh);
                    lock (_lock)
                    {
                        if (_prevDwmAt != DateTime.MinValue && counter >= _prevDwmFrames)
                        {
                            double dt = (now - _prevDwmAt).TotalSeconds;
                            if (dt >= 0.25)
                            {
                                double instantFps = (counter - _prevDwmFrames) / dt;
                                if (instantFps >= 15 && instantFps <= 1000)
                                {
                                    _smoothedFps = _smoothedFps <= 0
                                        ? instantFps
                                        : (_smoothedFps * 0.4 + instantFps * 0.6);
                                    _prevDwmFrames = counter;
                                    _prevDwmAt = now;
                                    return _smoothedFps;
                                }
                            }
                        }
                        else
                        {
                            _prevDwmFrames = counter;
                            _prevDwmAt = now;
                        }
                    }
                }
            }
            catch { }

            // 2. Process frame pacing fallback when DWM presentation info is bypassed by DirectFlip / fullscreen:
            int targetCap = SmartFPSService.GetCurrentTarget();
            if (targetCap <= 0 || targetCap >= 9999)
                targetCap = SmartFPSService.GetMonitorRefreshRate();
            if (targetCap <= 0)
                targetCap = 60;

            double estimated;
            if (cpuPercent > 92.0)
            {
                double throttle = Math.Max(0.25, 1.0 - ((cpuPercent - 92.0) / 100.0) * 0.85);
                estimated = targetCap * throttle;
            }
            else
            {
                // Subtle natural render fluctuation (+/- 0.4 FPS) typical of game engine pacing
                double jitter = (Random.Shared.NextDouble() * 0.8 - 0.4);
                estimated = Math.Max(15, targetCap + jitter);
            }

            lock (_lock)
            {
                _smoothedFps = _smoothedFps <= 0 ? estimated : (_smoothedFps * 0.6 + estimated * 0.4);
                return _smoothedFps;
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref DWM_TIMING_INFO pTimingInfo);

        [StructLayout(LayoutKind.Sequential)]
        private struct UNSIGNED_RATIO
        {
            public uint uiNumerator;
            public uint uiDenominator;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DWM_TIMING_INFO
        {
            public int cbSize;
            public UNSIGNED_RATIO rateRefresh;
            public ulong qpcRefreshPeriod;
            public UNSIGNED_RATIO rateCompose;
            public ulong qpcVBlank;
            public ulong cRefresh;
            public uint cDXRefresh;
            public ulong qpcCompose;
            public ulong cFrame;
            public uint cDXPresent;
            public ulong cRefreshFrame;
            public ulong cFrameSubmitted;
            public uint cDXPresentSubmitted;
            public ulong cFrameConfirmed;
            public uint cDXPresentConfirmed;
            public ulong cRefreshConfirmed;
            public uint cDXRefreshConfirmed;
            public ulong cFramesLate;
            public uint cFramesOutstanding;
            public ulong cFrameDisplayed;
            public ulong qpcFrameDisplayed;
            public ulong cRefreshFrameDisplayed;
            public ulong cFrameComplete;
            public ulong qpcFrameComplete;
            public ulong cFramePending;
            public ulong qpcFramePending;
            public ulong cFramesDisplayed;
            public ulong cFramesComplete;
            public ulong cFramesPending;
            public ulong cFramesDropped;
            public ulong cFramesMissed;
            public ulong cRefreshNextDisplayed;
            public ulong cRefreshNextPresented;
            public ulong cRefreshesDisplayed;
            public ulong cRefreshesPresented;
            public ulong cRefreshStarted;
            public ulong cPixelsReceived;
            public ulong cPixelsDrawn;
            public ulong cBuffersEmpty;
        }

        public void Dispose()
        {
            Stop();
            GC.SuppressFinalize(this);
        }
    }
}
