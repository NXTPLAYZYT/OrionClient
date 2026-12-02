using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using Microsoft.Win32;

namespace OrionClient.Features.AccountSwitcher
{
    /// <summary>
    /// Launches an isolated Chrome (or Edge fallback) session for Roblox authentication,
    /// captures the .ROBLOSECURITY cookie via Chrome DevTools Protocol, or opens a Chrome
    /// session pre-authenticated with a saved account cookie.
    /// </summary>
    public static class ChromeLoginService
    {
        private static readonly string TempProfileRoot = Path.Combine(Paths.LocalAppData, App.ProjectName, "ChromeLoginTemp");
        private static readonly string AccountProfilesRoot = Path.Combine(Paths.LocalAppData, App.ProjectName, "ChromeProfiles");

        public static string? FindBrowserExecutable()
        {
            string[] regKeys =
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe",
                @"SOFTWARE\Clients\StartMenuInternet\Google Chrome\shell\open\command"
            };

            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                foreach (var subKeyPath in regKeys)
                {
                    try
                    {
                        using var key = root.OpenSubKey(subKeyPath);
                        var raw = key?.GetValue(null)?.ToString();
                        var exe = ExtractExecutablePath(raw);
                        if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                            return exe;
                    }
                    catch { }
                }
            }

            string[] chromeCandidates =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Paths.LocalAppData, "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
            };

            return chromeCandidates.FirstOrDefault(File.Exists);
        }

        private static string? ExtractExecutablePath(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            raw = raw.Trim();
            if (raw.StartsWith('"'))
            {
                int end = raw.IndexOf('"', 1);
                if (end > 1) return raw[1..end];
            }
            int exeIdx = raw.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return exeIdx > 0 ? raw[..(exeIdx + 4)] : raw;
        }

        private static int GetFreePort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        public static async Task<string?> LoginAndCaptureCookieAsync(
            Func<string, Task<bool>> validateCookieAsync,
            CancellationToken cancellationToken)
        {
            string? browserExe = FindBrowserExecutable();
            if (string.IsNullOrEmpty(browserExe))
                throw new FileNotFoundException("Google Chrome (or Microsoft Edge) was not found on this system.");

            int port = GetFreePort();
            string profileDir = Path.Combine(TempProfileRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(profileDir);

            string args = $"--user-data-dir=\"{profileDir}\" --remote-debugging-port={port} --remote-allow-origins=* --no-first-run --no-default-browser-check --new-window \"https://www.roblox.com/login\"";

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = browserExe,
                Arguments = args,
                UseShellExecute = false
            });

            if (process == null)
                throw new InvalidOperationException("Failed to start Chrome for login.");

            try
            {
                string? wsUrl = await WaitForDevToolsWsUrlAsync(port, process, cancellationToken);
                if (string.IsNullOrEmpty(wsUrl))
                    return null;

                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(new Uri(wsUrl), cancellationToken);

                string? lastRejectedCookie = null;
                int msgId = 1;

                while (!cancellationToken.IsCancellationRequested && !process.HasExited)
                {
                    await Task.Delay(800, cancellationToken);
                    if (process.HasExited) break;

                    string? cookie = await TryGetRoblosecurityViaCdpAsync(ws, msgId++, cancellationToken);
                    if (!string.IsNullOrWhiteSpace(cookie) && cookie != lastRejectedCookie)
                    {
                        if (await validateCookieAsync(cookie))
                        {
                            try { await SendCdpCommandAsync(ws, msgId++, "Browser.close", null, cancellationToken); } catch { }
                            return cookie;
                        }
                        lastRejectedCookie = cookie;
                    }
                }

                return null;
            }
            finally
            {
                CleanupBrowserProcess(process, profileDir);
            }
        }

        public static async Task OpenAccountInChromeAsync(long userId, string cookie, string targetUrl = "https://www.roblox.com/home")
        {
            string? browserExe = FindBrowserExecutable();
            if (string.IsNullOrEmpty(browserExe))
                throw new FileNotFoundException("Google Chrome (or Microsoft Edge) was not found on this system.");

            int port = GetFreePort();
            string profileDir = Path.Combine(AccountProfilesRoot, userId.ToString(CultureInfo.InvariantCulture));
            Directory.CreateDirectory(profileDir);

            string args = $"--user-data-dir=\"{profileDir}\" --remote-debugging-port={port} --remote-allow-origins=* --no-first-run --no-default-browser-check --new-window \"about:blank\"";

            var process = Process.Start(new ProcessStartInfo
            {
                FileName = browserExe,
                Arguments = args,
                UseShellExecute = false
            });

            if (process == null)
                throw new InvalidOperationException("Failed to launch Chrome.");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            string? wsUrl = await WaitForDevToolsPageWsUrlAsync(port, process, cts.Token);
            if (string.IsNullOrEmpty(wsUrl))
            {
                // Profile is already running in an existing Chrome window; open URL directly in that profile.
                if (process.HasExited)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = browserExe,
                        Arguments = $"--user-data-dir=\"{profileDir}\" \"{targetUrl}\"",
                        UseShellExecute = false
                    });
                    return;
                }
                throw new TimeoutException("Could not connect to Chrome to apply session cookie.");
            }

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(wsUrl), cts.Token);

            long expires = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds();
            await SendCdpCommandAsync(ws, 1, "Network.enable", new { }, cts.Token);
            await SendCdpCommandAsync(ws, 2, "Network.setCookie", new
            {
                name = ".ROBLOSECURITY",
                value = cookie,
                domain = ".roblox.com",
                path = "/",
                secure = true,
                httpOnly = true,
                sameSite = "Lax",
                expires
            }, cts.Token);
            await SendCdpCommandAsync(ws, 3, "Page.navigate", new { url = targetUrl }, cts.Token);
        }

        private static async Task<string?> WaitForDevToolsWsUrlAsync(int port, Process process, CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            for (int i = 0; i < 40 && !ct.IsCancellationRequested && !process.HasExited; i++)
            {
                try
                {
                    var json = await http.GetStringAsync($"http://127.0.0.1:{port}/json/version", ct);
                    var doc = JsonSerializer.Deserialize<JsonElement>(json);
                    if (doc.TryGetProperty("webSocketDebuggerUrl", out var wsProp))
                        return wsProp.GetString();
                }
                catch { }
                await Task.Delay(250, ct);
            }
            return null;
        }

        private static async Task<string?> WaitForDevToolsPageWsUrlAsync(int port, Process process, CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            for (int i = 0; i < 40 && !ct.IsCancellationRequested && !process.HasExited; i++)
            {
                try
                {
                    var json = await http.GetStringAsync($"http://127.0.0.1:{port}/json/list", ct);
                    var doc = JsonSerializer.Deserialize<JsonElement>(json);
                    foreach (var target in doc.EnumerateArray())
                    {
                        if (target.TryGetProperty("type", out var typeProp) && typeProp.GetString() == "page" &&
                            target.TryGetProperty("webSocketDebuggerUrl", out var wsProp))
                        {
                            return wsProp.GetString();
                        }
                    }
                }
                catch { }
                await Task.Delay(250, ct);
            }
            return null;
        }

        private static async Task<string?> TryGetRoblosecurityViaCdpAsync(ClientWebSocket ws, int id, CancellationToken ct)
        {
            try
            {
                var responseJson = await SendCdpCommandAsync(ws, id, "Storage.getCookies", new { }, ct);
                if (string.IsNullOrEmpty(responseJson))
                    return null;

                var doc = JsonSerializer.Deserialize<JsonElement>(responseJson);
                if (!doc.TryGetProperty("result", out var result) ||
                    !result.TryGetProperty("cookies", out var cookies))
                    return null;

                foreach (var c in cookies.EnumerateArray())
                {
                    var name = c.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var domain = c.TryGetProperty("domain", out var d) ? d.GetString() : null;
                    if (name == ".ROBLOSECURITY" && domain != null && domain.Contains("roblox.com", StringComparison.OrdinalIgnoreCase))
                        return c.TryGetProperty("value", out var v) ? v.GetString() : null;
                }
            }
            catch { }
            return null;
        }

        private static async Task<string?> SendCdpCommandAsync(ClientWebSocket ws, int id, string method, object? @params, CancellationToken ct)
        {
            var payload = JsonSerializer.Serialize(new
            {
                id,
                method,
                @params = @params ?? new { }
            });
            var bytes = Encoding.UTF8.GetBytes(payload);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);

            var buffer = new byte[65536];
            using var ms = new MemoryStream();
            while (true)
            {
                WebSocketReceiveResult res;
                do
                {
                    res = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (res.MessageType == WebSocketMessageType.Close) return null;
                    ms.Write(buffer, 0, res.Count);
                } while (!res.EndOfMessage);

                var text = Encoding.UTF8.GetString(ms.ToArray());
                ms.SetLength(0);

                var doc = JsonSerializer.Deserialize<JsonElement>(text);
                if (doc.TryGetProperty("id", out var idProp) && idProp.GetInt32() == id)
                    return text;
            }
        }

        private static void CleanupBrowserProcess(Process process, string profileDir)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch { }

            _ = Task.Run(async () =>
            {
                for (int i = 0; i < 6; i++)
                {
                    await Task.Delay(500);
                    try
                    {
                        if (Directory.Exists(profileDir))
                            Directory.Delete(profileDir, true);
                        return;
                    }
                    catch { }
                }
            });
        }
    }
}
