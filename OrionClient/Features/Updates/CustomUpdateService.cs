using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OrionClient.Features.Updates
{
    public sealed class CustomReleaseManifest
    {
        [JsonPropertyName("version")]
        public string Version { get; set; } = "";

        [JsonPropertyName("download_url")]
        public string? DownloadUrl { get; set; }

        [JsonPropertyName("url")]
        public string? Url { get; set; }

        [JsonPropertyName("notes")]
        public string? Notes { get; set; }
    }

    public sealed record DriveFolderEntry(
        string FileId,
        string Name,
        string ModifiedText,
        string DownloadUrl,
        string Marker);

    public sealed record UpdateCheckResult(
        bool UpdateAvailable,
        string Version,
        string? DownloadUrl,
        string? DownloadedFilePath,
        string? Notes,
        string StatusMessage,
        string? SourceMarker = null);

    public static class CustomUpdateService
    {
        public const string DefaultUpdateSourceUrl =
            "https://drive.google.com/drive/folders/1_6kUNR_eZ6lNG6McfZGkXN-8TkLuclYo?usp=sharing";

        public static string ResolveEffectiveSourceUrl()
        {
            string configured = App.Settings.Prop.UpdateSourceUrl?.Trim() ?? "";
            if (!string.IsNullOrEmpty(configured))
                return configured;

            return DefaultUpdateSourceUrl;
        }

        public static bool TryExtractGoogleDriveFolderId(string url, out string folderId)
        {
            folderId = "";
            if (string.IsNullOrWhiteSpace(url))
                return false;

            var match = Regex.Match(
                url,
                @"drive\.google\.com/(?:drive/(?:u/\d+/)?folders/|embeddedfolderview\?id=)([A-Za-z0-9_-]{10,})",
                RegexOptions.IgnoreCase);

            if (!match.Success)
                return false;

            folderId = match.Groups[1].Value;
            return true;
        }

        public static bool TryExtractGoogleDriveFileId(string url, out string fileId)
        {
            fileId = "";
            if (string.IsNullOrWhiteSpace(url))
                return false;

            var match = Regex.Match(
                url,
                @"(?:drive\.google\.com/(?:file/d/|open\?id=|uc\?(?:[^#]*&)?id=)|drive\.usercontent\.google\.com/download\?(?:[^#]*&)?id=)([A-Za-z0-9_-]{10,})",
                RegexOptions.IgnoreCase);

            if (!match.Success)
                return false;

            fileId = match.Groups[1].Value;
            return true;
        }

        public static string NormalizeDownloadUrl(string url)
        {
            url = url.Trim();

            if (TryExtractGoogleDriveFileId(url, out string gdriveId))
                return $"https://drive.usercontent.google.com/download?id={gdriveId}&export=download&confirm=t";

            if (url.Contains("dropbox.com/", StringComparison.OrdinalIgnoreCase))
            {
                if (Regex.IsMatch(url, @"[?&]dl=[01]", RegexOptions.IgnoreCase))
                    return Regex.Replace(url, @"([?&])dl=[01]", "$1dl=1", RegexOptions.IgnoreCase);

                return url.Contains('?') ? url + "&dl=1" : url + "?dl=1";
            }

            return url;
        }

        private static HttpClient CreateHttpClient(TimeSpan timeout)
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                UseCookies = true,
                CookieContainer = new CookieContainer(),
                AutomaticDecompression = DecompressionMethods.All
            };

            var client = new HttpClient(handler) { Timeout = timeout };
            client.DefaultRequestHeaders.Add("User-Agent", $"OrionClient/{App.Version}");
            return client;
        }

        private static HttpClient CreateMetadataClient() => CreateHttpClient(TimeSpan.FromSeconds(10));

        private static HttpClient CreateDownloadClient() => CreateHttpClient(TimeSpan.FromMinutes(10));

        public static async Task<List<DriveFolderEntry>> ListGoogleDriveFolderAsync(string folderId, CancellationToken ct = default)
        {
            string url = $"https://drive.google.com/embeddedfolderview?id={Uri.EscapeDataString(folderId)}#list";
            using var client = CreateMetadataClient();
            string html = await client.GetStringAsync(url, ct);

            var entries = new List<DriveFolderEntry>();
            var entryMatches = Regex.Matches(
                html,
                @"<div class=""flip-entry"" id=""entry-([A-Za-z0-9_-]+)""[^>]*>(?:(?!<div class=""flip-entry"").)*?<div class=""flip-entry-title"">([^<]+)</div>(?:(?:(?!<div class=""flip-entry"").)*?<div class=""flip-entry-last-modified""><div>([^<]*)</div>)?",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);

            foreach (Match m in entryMatches)
            {
                string fileId = m.Groups[1].Value.Trim();
                string name = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
                string modified = m.Groups.Count > 3 ? WebUtility.HtmlDecode(m.Groups[3].Value).Trim() : "";
                if (string.IsNullOrEmpty(fileId) || string.IsNullOrEmpty(name))
                    continue;

                string marker = string.IsNullOrEmpty(modified) ? fileId : $"{fileId}|{modified}";
                string dlUrl = $"https://drive.google.com/file/d/{fileId}/view?usp=sharing";
                entries.Add(new DriveFolderEntry(fileId, name, modified, dlUrl, marker));
            }

            if (entries.Count == 0)
            {
                var fallbackMatches = Regex.Matches(
                    html,
                    @"href=""https://drive\.google\.com/file/d/([A-Za-z0-9_-]+)/[^""]*""[^>]*>.*?class=""flip-entry-title""[^>]*>([^<]+)<",
                    RegexOptions.Singleline | RegexOptions.IgnoreCase);

                foreach (Match m in fallbackMatches)
                {
                    string fileId = m.Groups[1].Value.Trim();
                    string name = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
                    if (string.IsNullOrEmpty(fileId) || string.IsNullOrEmpty(name))
                        continue;

                    entries.Add(new DriveFolderEntry(
                        fileId,
                        name,
                        "",
                        $"https://drive.google.com/file/d/{fileId}/view?usp=sharing",
                        fileId));
                }
            }

            return entries;
        }

        private static async Task<(bool IsJson, CustomReleaseManifest? Manifest, string? Error)> TryFetchManifestAsync(
            string sourceUrl, CancellationToken ct)
        {
            string normalized = NormalizeDownloadUrl(sourceUrl);
            using var client = CreateMetadataClient();

            using var resp = await client.GetAsync(normalized, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            string? mediaType = resp.Content.Headers.ContentType?.MediaType;
            long? len = resp.Content.Headers.ContentLength;

            if (len.HasValue && len.Value > 512 * 1024)
                return (false, null, null);

            if (mediaType != null &&
                (mediaType.Contains("octet-stream", StringComparison.OrdinalIgnoreCase) ||
                 mediaType.Contains("x-msdownload", StringComparison.OrdinalIgnoreCase)))
                return (false, null, null);

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream();
            var buf = new byte[8192];
            int total = 0;
            int read;
            while ((read = await stream.ReadAsync(buf, ct)) > 0)
            {
                total += read;
                if (total > 512 * 1024)
                    return (false, null, null);
                await ms.WriteAsync(buf.AsMemory(0, read), ct);
            }

            string text = System.Text.Encoding.UTF8.GetString(ms.ToArray()).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (!text.StartsWith('{'))
                return (false, null, null);

            try
            {
                var manifest = JsonSerializer.Deserialize<CustomReleaseManifest>(text);
                if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version))
                    return (true, null, "Manifest JSON is missing a valid \"version\" field.");

                return (true, manifest, null);
            }
            catch (Exception ex)
            {
                return (true, null, $"Invalid manifest JSON: {ex.Message}");
            }
        }

        public static async Task DownloadExecutableAsync(
            string url,
            string destinationPath,
            CancellationToken ct = default,
            Action<string, double?>? onProgress = null)
        {
            string normalized = NormalizeDownloadUrl(url);
            string tempPath = destinationPath + ".tmp";

            using var client = CreateDownloadClient();

            using var initialResp = await client.GetAsync(normalized, HttpCompletionOption.ResponseHeadersRead, ct);
            initialResp.EnsureSuccessStatusCode();

            HttpResponseMessage downloadResp = initialResp;
            HttpResponseMessage? confirmedResp = null;

            string? contentType = initialResp.Content.Headers.ContentType?.MediaType;
            if (contentType != null && contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
            {
                string html = await initialResp.Content.ReadAsStringAsync(ct);
                string? followUpUrl = ExtractGoogleDriveConfirmUrl(html, url);
                if (string.IsNullOrEmpty(followUpUrl))
                    throw new IOException("The update URL returned a web page instead of a direct executable download. Make sure Google Drive sharing is set to 'Anyone with the link'.");

                confirmedResp = await client.GetAsync(followUpUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                confirmedResp.EnsureSuccessStatusCode();

                string? confirmedType = confirmedResp.Content.Headers.ContentType?.MediaType;
                if (confirmedType != null && confirmedType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Google Drive returned HTML even after confirmation. Verify the link points to an .exe shared publicly.");

                downloadResp = confirmedResp;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

                long? totalBytes = downloadResp.Content.Headers.ContentLength;
                await using (var src = await downloadResp.Content.ReadAsStreamAsync(ct))
                await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[65536];
                    long downloaded = 0;
                    long lastReportTick = Environment.TickCount64;
                    int read;
                    while ((read = await src.ReadAsync(buffer, ct)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                        downloaded += read;

                        if (onProgress != null && Environment.TickCount64 - lastReportTick >= 200)
                        {
                            lastReportTick = Environment.TickCount64;
                            double dlMb = downloaded / (1024.0 * 1024.0);
                            double? percent = totalBytes is > 0 ? (downloaded * 100.0 / totalBytes.Value) : null;
                            string msg = totalBytes is > 0
                                ? $"Downloading update... {dlMb:F1} / {totalBytes.Value / (1024.0 * 1024.0):F1} MB"
                                : $"Downloading update... {dlMb:F1} MB";
                            onProgress(msg, percent);
                        }
                    }
                }

                var info = new FileInfo(tempPath);
                if (!info.Exists || info.Length < 1024 * 1024)
                {
                    long len = info.Exists ? info.Length : 0;
                    throw new IOException($"Downloaded file is only {len} bytes; refusing to install.");
                }

                await using (var check = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int b0 = check.ReadByte();
                    int b1 = check.ReadByte();
                    if (b0 != 'M' || b1 != 'Z')
                        throw new InvalidDataException("Downloaded file is not a valid Windows executable (.exe).");
                }

                File.Move(tempPath, destinationPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
            finally
            {
                confirmedResp?.Dispose();
            }
        }

        private static string? ExtractGoogleDriveConfirmUrl(string html, string originalUrl)
        {
            // 1. Parse Google Drive's <form id="download-form" action="..." method="get"> and all hidden inputs.
            var formMatch = Regex.Match(
                html,
                @"<form[^>]*id=[""']download-form[""'][^>]*action=[""']([^""']+)[""'][^>]*>(.*?)</form>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);

            if (!formMatch.Success)
            {
                formMatch = Regex.Match(
                    html,
                    @"<form[^>]*action=[""'](https://drive\.usercontent\.google\.com/[^""']+)[""'][^>]*>(.*?)</form>",
                    RegexOptions.Singleline | RegexOptions.IgnoreCase);
            }

            if (formMatch.Success)
            {
                string action = WebUtility.HtmlDecode(formMatch.Groups[1].Value).Trim();
                string body = formMatch.Groups[2].Value;
                var queryPairs = new List<string>();

                foreach (Match input in Regex.Matches(body, @"<input\b[^>]*>", RegexOptions.IgnoreCase))
                {
                    string tag = input.Value;
                    var nameMatch = Regex.Match(tag, @"\bname=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                    var valMatch = Regex.Match(tag, @"\bvalue=[""']([^""']*)[""']", RegexOptions.IgnoreCase);
                    if (nameMatch.Success)
                    {
                        string k = Uri.EscapeDataString(WebUtility.HtmlDecode(nameMatch.Groups[1].Value));
                        string v = Uri.EscapeDataString(valMatch.Success ? WebUtility.HtmlDecode(valMatch.Groups[1].Value) : "");
                        queryPairs.Add($"{k}={v}");
                    }
                }

                if (queryPairs.Count > 0)
                {
                    string sep = action.Contains('?') ? "&" : "?";
                    return $"{action}{sep}{string.Join("&", queryPairs)}";
                }
            }

            // 2. Fallback: <a id="uc-download-link" href="...">
            var linkMatch = Regex.Match(html, @"id=[""']uc-download-link[""'][^>]*href=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
            if (linkMatch.Success)
            {
                string href = WebUtility.HtmlDecode(linkMatch.Groups[1].Value);
                return href.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? href
                    : $"https://drive.google.com{href}";
            }

            // 3. Final fallback using extracted fileId
            if (!TryExtractGoogleDriveFileId(originalUrl, out string fileId))
                return null;

            string confirm = Regex.Match(html, @"\bname=[""']confirm[""'][^>]*\bvalue=[""']([^""']+)[""']", RegexOptions.IgnoreCase) is { Success: true } cm
                ? cm.Groups[1].Value
                : "t";

            string? uuid = Regex.Match(html, @"\bname=[""']uuid[""'][^>]*\bvalue=[""']([^""']+)[""']", RegexOptions.IgnoreCase) is { Success: true } um
                ? um.Groups[1].Value
                : null;

            string url = $"https://drive.usercontent.google.com/download?id={Uri.EscapeDataString(fileId)}&export=download&confirm={Uri.EscapeDataString(confirm)}";
            if (!string.IsNullOrEmpty(uuid))
                url += $"&uuid={Uri.EscapeDataString(uuid)}";

            return url;
        }

        private static string? ExtractVersionFromFilename(string filename)
        {
            // Matches OrionClient1.1.0.exe, OrionClient-1.1.2.exe, OrionClient_v1.2.0.exe, OrionClient1.2.exe
            var m = Regex.Match(filename, @"(\d+(?:\.\d+)+)");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static async Task<UpdateCheckResult> CheckDriveFolderAsync(string folderId, bool forceProbeExe, CancellationToken ct)
        {
            var entries = await ListGoogleDriveFolderAsync(folderId, ct);
            if (entries.Count == 0)
                return new UpdateCheckResult(false, App.Version, null, null, null, "No files found in the Google Drive update folder yet.");

            var exeEntries = entries
                .Where(e => e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var manifestEntry =
                entries.FirstOrDefault(e => e.Name.Equals("update.json", StringComparison.OrdinalIgnoreCase))
                ?? entries.FirstOrDefault(e => e.Name.Equals("version.json", StringComparison.OrdinalIgnoreCase))
                ?? entries.FirstOrDefault(e => e.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

            if (manifestEntry != null)
            {
                var (isJson, manifest, manifestErr) = await TryFetchManifestAsync(manifestEntry.DownloadUrl, ct);
                if (isJson && manifestErr == null && manifest != null)
                {
                    string? dlUrl = !string.IsNullOrWhiteSpace(manifest.DownloadUrl)
                        ? manifest.DownloadUrl
                        : !string.IsNullOrWhiteSpace(manifest.Url)
                            ? manifest.Url
                            : PickBestExeEntry(exeEntries)?.DownloadUrl;

                    if (!string.IsNullOrWhiteSpace(dlUrl))
                    {
                        var cmp = Utilities.CompareVersions(App.Version, manifest.Version);
                        if (cmp == Enums.VersionComparison.LessThan)
                            return new UpdateCheckResult(true, manifest.Version, dlUrl, null, manifest.Notes, $"Update available: v{manifest.Version}");

                        return new UpdateCheckResult(false, App.Version, null, null, manifest.Notes, $"Up to date (v{App.Version}).");
                    }
                }
            }

            if (exeEntries.Count == 0)
                return new UpdateCheckResult(false, App.Version, null, null, null, "No .exe installer found inside the Google Drive folder.");

            // Prefer version-named .exe files first (e.g. OrionClient-1.0.4.exe -> version 1.0.4).
            var versioned = exeEntries
                .Select(e => (Entry: e, Ver: ExtractVersionFromFilename(e.Name)))
                .Where(x => x.Ver != null)
                .OrderByDescending(x => System.Version.TryParse(x.Ver, out var parsed) ? parsed : new System.Version(0, 0))
                .FirstOrDefault();

            if (versioned.Entry != null && versioned.Ver != null)
            {
                bool alreadyInstalledMarker = !forceProbeExe
                    && App.State.Loaded
                    && string.Equals(App.State.Prop.LastDriveUpdateMarker, versioned.Entry.Marker, StringComparison.Ordinal);

                var cmp = Utilities.CompareVersions(App.Version, versioned.Ver);
                if (cmp == Enums.VersionComparison.LessThan && !alreadyInstalledMarker)
                    return new UpdateCheckResult(
                        true,
                        versioned.Ver,
                        versioned.Entry.DownloadUrl,
                        null,
                        $"Found {versioned.Entry.Name} in Drive folder.",
                        $"Update available: v{versioned.Ver}",
                        versioned.Entry.Marker);

                return new UpdateCheckResult(false, App.Version, null, null, null, $"Up to date with {versioned.Entry.Name} (v{App.Version}).", versioned.Entry.Marker);
            }

            // Otherwise pick OrionClient.exe (or first .exe) and verify version/hash cleanly.
            var target = PickBestExeEntry(exeEntries)!;
            if (!forceProbeExe && (!App.State.Loaded || string.Equals(App.State.Prop.LastDriveUpdateMarker, target.Marker, StringComparison.Ordinal)))
                return new UpdateCheckResult(false, App.Version, null, null, null, $"Up to date with Google Drive ({target.Name}).");

            return await ProbeDirectExecutableAsync(target.DownloadUrl, target.Name, target.Marker, ct);
        }

        private static DriveFolderEntry? PickBestExeEntry(List<DriveFolderEntry> exeEntries)
        {
            return exeEntries.FirstOrDefault(e => e.Name.Equals($"{App.ProjectName}.exe", StringComparison.OrdinalIgnoreCase))
                ?? exeEntries.FirstOrDefault(e => e.Name.Contains("OrionClient", StringComparison.OrdinalIgnoreCase))
                ?? exeEntries.FirstOrDefault();
        }

        private static async Task<UpdateCheckResult> ProbeDirectExecutableAsync(
            string url, string displayName, string? driveMarker, CancellationToken ct)
        {
            string probeDir = Path.Combine(Paths.TempUpdates, "direct-check");
            string probePath = Path.Combine(probeDir, $"{App.ProjectName}.exe");

            await DownloadExecutableAsync(url, probePath, ct);

            string? remoteVer = FileVersionInfo.GetVersionInfo(probePath).ProductVersion?.Split('+')[0];
            bool newerByVer = !string.IsNullOrEmpty(remoteVer)
                && Utilities.CompareVersions(App.Version, remoteVer) == Enums.VersionComparison.LessThan;
            bool differentHash = !string.Equals(MD5Hash.FromFile(probePath), MD5Hash.FromFile(Paths.Process), StringComparison.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(driveMarker) && App.State.Loaded)
            {
                App.State.Prop.LastDriveUpdateMarker = driveMarker;
                App.State.Save();
            }

            if (newerByVer)
            {
                string displayVer = !string.IsNullOrEmpty(remoteVer) ? remoteVer : "latest";
                return new UpdateCheckResult(true, displayVer, url, probePath, $"Source: {displayName}", $"Update ready: {displayName} (v{displayVer}).", driveMarker);
            }

            string verLabel = !string.IsNullOrEmpty(remoteVer) ? $"v{remoteVer}" : "unknown";
            return new UpdateCheckResult(false, App.Version, null, null, null, $"Up to date (installed v{App.Version}, Drive has {verLabel}).", driveMarker);
        }

        public static async Task<UpdateCheckResult> CheckForUpdateAsync(bool allowDirectExeProbe, CancellationToken ct = default)
        {
            string sourceUrl = ResolveEffectiveSourceUrl();

            if (string.IsNullOrEmpty(sourceUrl))
                return new UpdateCheckResult(false, App.Version, null, null, null, "No update source configured.");

            if (TryExtractGoogleDriveFolderId(sourceUrl, out string folderId))
                return await CheckDriveFolderAsync(folderId, allowDirectExeProbe, ct);

            var (isJson, manifest, manifestErr) = await TryFetchManifestAsync(sourceUrl, ct);
            if (isJson)
            {
                if (manifestErr != null || manifest == null)
                    return new UpdateCheckResult(false, App.Version, null, null, null, manifestErr ?? "Failed to read manifest.");

                string? dlUrl = !string.IsNullOrWhiteSpace(manifest.DownloadUrl) ? manifest.DownloadUrl : manifest.Url;
                if (string.IsNullOrWhiteSpace(dlUrl))
                    return new UpdateCheckResult(false, App.Version, null, null, null, "Update manifest is missing download_url.");

                var cmp = Utilities.CompareVersions(App.Version, manifest.Version);
                if (cmp == Enums.VersionComparison.LessThan)
                    return new UpdateCheckResult(true, manifest.Version, dlUrl, null, manifest.Notes, $"Update available: v{manifest.Version}");

                return new UpdateCheckResult(false, App.Version, null, null, manifest.Notes, $"Up to date (v{App.Version}).");
            }

            if (!allowDirectExeProbe)
                return new UpdateCheckResult(false, App.Version, null, null, null, "Direct executable link configured (use Settings to check manually).");

            return await ProbeDirectExecutableAsync(sourceUrl, $"{App.ProjectName}.exe", null, ct);
        }

        public static void MarkDriveUpdateInstalled(string? sourceMarker)
        {
            if (string.IsNullOrEmpty(sourceMarker) || !App.State.Loaded)
                return;

            App.State.Prop.LastDriveUpdateMarker = sourceMarker;
            App.State.Save();
        }

        public static async Task<bool> PrepareAndLaunchUpdateAsync(
            UpdateCheckResult result,
            bool relaunchSettings = true,
            Action<string>? onStatus = null,
            CancellationToken ct = default)
        {
            UI.Elements.Dialogs.SplashScreenDialog.ShowSplash($"Downloading update v{result.Version}...");

            string targetPath = result.DownloadedFilePath ?? "";
            if (string.IsNullOrEmpty(targetPath) || !File.Exists(targetPath))
            {
                if (string.IsNullOrWhiteSpace(result.DownloadUrl))
                {
                    onStatus?.Invoke("Update check did not provide a valid download URL.");
                    UI.Elements.Dialogs.SplashScreenDialog.CloseSplash();
                    return false;
                }

                onStatus?.Invoke($"Downloading v{result.Version}...");
                string safeTag = string.Concat(result.Version.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_'));
                if (string.IsNullOrEmpty(safeTag)) safeTag = "latest";
                targetPath = Path.Combine(Paths.TempUpdates, safeTag, $"{App.ProjectName}.exe");

                Action<string, double?> statusBridge = (msg, pct) =>
                {
                    onStatus?.Invoke(msg);
                    UI.Elements.Dialogs.SplashScreenDialog.UpdateSplash(msg, pct);
                };

                await DownloadExecutableAsync(result.DownloadUrl, targetPath, ct, statusBridge);
            }

            string? downloadedVer = FileVersionInfo.GetVersionInfo(targetPath).ProductVersion?.Split('+')[0];
            if (!string.IsNullOrWhiteSpace(downloadedVer) &&
                Utilities.CompareVersions(App.Version, downloadedVer) == Enums.VersionComparison.GreaterThan)
            {
                MarkDriveUpdateInstalled(result.SourceMarker);
                onStatus?.Invoke($"Skipped older Drive build (file has internal v{downloadedVer}, current is v{App.Version}).");
                UI.Elements.Dialogs.SplashScreenDialog.CloseSplash();
                return false;
            }

            onStatus?.Invoke("Installing update and restarting OrionClient...");
            UI.Elements.Dialogs.SplashScreenDialog.UpdateSplash("Installing update and restarting...");
            LaunchDownloadedUpdate(targetPath, relaunchSettings, result.SourceMarker);
            return true;
        }

        public static void LaunchDownloadedUpdate(string exePath, bool relaunchSettings = true, string? sourceMarker = null)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath
            };
            startInfo.ArgumentList.Add("-upgrade");
            startInfo.ArgumentList.Add(relaunchSettings ? "-settings" : "-player");

            if (!string.IsNullOrWhiteSpace(sourceMarker))
            {
                startInfo.ArgumentList.Add("-updatemarker");
                startInfo.ArgumentList.Add(sourceMarker);
            }

            App.Settings.Save();
            Process.Start(startInfo);
            App.Terminate();
        }
    }
}
