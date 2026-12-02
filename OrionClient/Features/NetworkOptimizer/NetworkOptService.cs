using System.Net.NetworkInformation;

namespace OrionClient.Features.NetworkOptimizer
{

    public class NetworkOptService
    {
        public static readonly DnsServer[] DnsServers =
        {
            new("Google", "8.8.8.8", "8.8.4.4"),
            new("Cloudflare", "1.1.1.1", "1.0.0.1"),
            new("Quad9", "9.9.9.9", "149.112.112.112"),
            new("OpenDNS", "208.67.222.222", "208.67.220.220"),
            new("AdGuard", "94.140.14.14", "94.140.15.15"),
            new("System Default", "", ""),
        };

        public async Task<List<DnsBenchmarkResult>> BenchmarkDnsAsync()
        {
            var results = new List<DnsBenchmarkResult>();

            foreach (var server in DnsServers)
            {
                if (string.IsNullOrEmpty(server.Primary))
                {
                    results.Add(new DnsBenchmarkResult { Server = server, AvgMs = -1, Status = "Skip" });
                    continue;
                }

                var times = new List<long>();

                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        using var ping = new Ping();
                        var sw = Stopwatch.StartNew();
                        var reply = await ping.SendPingAsync(server.Primary, 2000);
                        sw.Stop();

                        if (reply.Status == IPStatus.Success)
                            times.Add(sw.ElapsedMilliseconds);
                    }
                    catch { }
                }

                results.Add(new DnsBenchmarkResult
                {
                    Server = server,
                    AvgMs = times.Count > 0 ? (int)times.Average() : -1,
                    MinMs = times.Count > 0 ? (int)times.Min() : -1,
                    MaxMs = times.Count > 0 ? (int)times.Max() : -1,
                    Status = times.Count > 0 ? "OK" : "Timeout",
                });
            }

            return results.OrderBy(r => r.AvgMs == -1 ? int.MaxValue : r.AvgMs).ToList();
        }

        public async Task<RobloxPingResult> PingRobloxAsync()
        {
            var endpoints = new[] { "roblox.com", "apis.roblox.com", "games.roblox.com" };
            var results = new List<(string Host, long Ms)>();

            foreach (var host in endpoints)
            {
                try
                {
                    using var ping = new Ping();
                    var reply = await ping.SendPingAsync(host, 3000);
                    if (reply.Status == IPStatus.Success)
                        results.Add((host, reply.RoundtripTime));
                }
                catch { }
            }

            return new RobloxPingResult
            {
                Endpoints = results,
                AvgPing = results.Count > 0 ? (int)results.Average(r => r.Ms) : -1,
            };
        }

        public async Task<int> DiscoverMtuAsync()
        {
            int low = 500, high = 1500, best = 1400;

            while (low <= high)
            {
                int mid = (low + high) / 2;
                try
                {
                    using var ping = new Ping();
                    var options = new PingOptions { DontFragment = true };
                    var buffer = new byte[mid];
                    var reply = await ping.SendPingAsync("roblox.com", 2000, buffer, options);

                    if (reply.Status == IPStatus.Success)
                    {
                        best = mid;
                        low = mid + 1;
                    }
                    else
                    {
                        high = mid - 1;
                    }
                }
                catch
                {
                    high = mid - 1;
                }
            }

            return best + 28;
        }
        public static readonly string[] NetworkFastFlagKeys =
        {
            "DFIntConnectionMTUSize",
            "DFIntMaxFrameBufferSize",
            "DFIntS2PhysicsSenderRate",
            "DFFlagDisableDPIScale",
            "FFlagHandleAltEnterFullscreenManually"
        };

        public static Dictionary<string, object> GetNetworkOptimizationFlags(int? mtuSize = null)
        {
            int safeMtu = mtuSize is >= 576 and <= 1500 ? mtuSize.Value : 1380;
            return new Dictionary<string, object>
            {
                ["DFIntConnectionMTUSize"] = safeMtu,
                ["DFIntMaxFrameBufferSize"] = 4,
                ["DFIntS2PhysicsSenderRate"] = 60,
                ["DFFlagDisableDPIScale"] = true,
                ["FFlagHandleAltEnterFullscreenManually"] = false
            };
        }

        public static int ApplyNetworkFastFlags(int? mtuSize = null)
        {
            var flags = GetNetworkOptimizationFlags(mtuSize);
            foreach (var kv in flags)
                App.FastFlags.SetValue(kv.Key, kv.Value);
            App.FastFlags.Save();
            App.Logger.WriteLine("NetworkOpt", $"Applied {flags.Count} network optimization FastFlags (MTU={flags["DFIntConnectionMTUSize"]})");
            return flags.Count;
        }

        public static void ResetNetworkFastFlags()
        {
            foreach (var key in NetworkFastFlagKeys)
                App.FastFlags.SetValue(key, null);
            App.FastFlags.Save();
            App.Logger.WriteLine("NetworkOpt", "Reset network optimization FastFlags");
        }

        public static List<string> GetActiveAdapterNames()
        {
            var names = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                        continue;
                    if (!string.IsNullOrWhiteSpace(ni.Name))
                        names.Add(ni.Name);
                }
            }
            catch { }
            return names;
        }

        public static async Task<(bool Success, string Message)> FlushDnsAsync()
        {
            try
            {
                using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "ipconfig",
                    Arguments = "/flushdns",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });

                if (proc == null)
                    return (false, "Could not start ipconfig.");

                string output = await proc.StandardOutput.ReadToEndAsync();
                await proc.WaitForExitAsync();

                bool ok = proc.ExitCode == 0;
                return (ok, ok ? "DNS resolver cache flushed successfully." : output.Trim());
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public static async Task<(bool Success, string Message)> ApplySystemDnsAsync(string adapterName, DnsServer server)
        {
            if (string.IsNullOrWhiteSpace(adapterName))
                return (false, "Select a network adapter first.");

            try
            {
                string safeAdapter = adapterName.Replace("\"", "");
                string args = string.IsNullOrWhiteSpace(server.Secondary)
                    ? $"/c netsh interface ip set dns name=\"{safeAdapter}\" static {server.Primary}"
                    : $"/c netsh interface ip set dns name=\"{safeAdapter}\" static {server.Primary} && netsh interface ip add dns name=\"{safeAdapter}\" {server.Secondary} index=2 && ipconfig /flushdns";

                using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = args,
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                });

                if (proc == null)
                    return (false, "Elevation prompt was cancelled.");

                await proc.WaitForExitAsync();
                return proc.ExitCode == 0
                    ? (true, $"Applied {server.Name} ({server.Primary}) to {adapterName}.")
                    : (false, $"netsh exited with code {proc.ExitCode}.");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return (false, "Administrator permission cancelled.");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public static async Task<(bool Success, string Message)> ResetSystemDnsToDhcpAsync(string adapterName)
        {
            if (string.IsNullOrWhiteSpace(adapterName))
                return (false, "Select a network adapter first.");

            try
            {
                string safeAdapter = adapterName.Replace("\"", "");
                using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c netsh interface ip set dns name=\"{safeAdapter}\" dhcp && ipconfig /flushdns",
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                });

                if (proc == null)
                    return (false, "Elevation prompt was cancelled.");

                await proc.WaitForExitAsync();
                return proc.ExitCode == 0
                    ? (true, $"Restored automatic DHCP DNS on {adapterName}.")
                    : (false, $"netsh exited with code {proc.ExitCode}.");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return (false, "Administrator permission cancelled.");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }
    }

    public class DnsServer
    {
        public string Name { get; }
        public string Primary { get; }
        public string Secondary { get; }

        public DnsServer(string name, string primary, string secondary)
        {
            Name = name;
            Primary = primary;
            Secondary = secondary;
        }
    }

    public class DnsBenchmarkResult
    {
        public DnsServer Server { get; set; } = null!;
        public int AvgMs { get; set; }
        public int MinMs { get; set; }
        public int MaxMs { get; set; }
        public string Status { get; set; } = "";

        public string DisplayText => AvgMs > 0 ? $"{AvgMs} ms" : Status;
    }

    public class RobloxPingResult
    {
        public List<(string Host, long Ms)> Endpoints { get; set; } = new();
        public int AvgPing { get; set; }
    }
}
