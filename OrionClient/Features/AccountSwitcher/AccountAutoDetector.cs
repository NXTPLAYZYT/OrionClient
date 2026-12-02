using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace OrionClient.Features.AccountSwitcher
{
    public record DetectedCookie(string Source, string Cookie);

    public class AutoDetectScanResult
    {
        public List<DetectedCookie> Cookies { get; } = new();
        public List<string> Notes { get; } = new();
    }

    /// <summary>
    /// Discovers existing Roblox session cookies (.ROBLOSECURITY) for the current Windows user
    /// from installed Roblox applications (Desktop App, Studio, UWP) and readable browser profiles
    /// (Firefox SQLite, Chromium v10 DPAPI profiles, and saved OrionClient ChromeProfiles).
    /// Browsers protected by Chromium v20 App-Bound Encryption are not bypassed and instead noted
    /// so the user can sign in via the built-in Login with Chrome flow.
    /// </summary>
    public static class AccountAutoDetector
    {
        private const string CookieMarker = "_|WARNING:-DO-NOT-SHARE-THIS.";

        public static AutoDetectScanResult ScanAllSources()
        {
            var result = new AutoDetectScanResult();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void TryAdd(string source, string? rawCookie)
            {
                string? clean = ExtractCookieToken(rawCookie);
                if (!string.IsNullOrEmpty(clean) && seen.Add(clean))
                    result.Cookies.Add(new DetectedCookie(source, clean));
            }

            // 1. Roblox Desktop App (LocalStorage\robloxcookies.dat)
            foreach (var c in ReadRobloxCookiesDat())
                TryAdd("Roblox Desktop", c);

            // 2. Roblox Registry (RobloxStudioBrowser / RobloxBrowser)
            foreach (var c in ReadRobloxRegistry())
                TryAdd("Roblox Registry", c);

            // 3. Microsoft Store Roblox (UWP package LocalStorage if present)
            foreach (var c in ReadUwpRobloxCookies())
                TryAdd("Roblox Store App", c);

            // 4. Chromium-based Browsers & OrionClient ChromeProfiles
            ScanChromiumBrowsers(result, TryAdd);

            // 5. Firefox-based Browsers
            ScanFirefoxBrowsers(TryAdd);

            return result;
        }

        private static IEnumerable<string> ReadRobloxCookiesDat()
        {
            var found = new List<string>();
            string path = Path.Combine(Paths.LocalAppData, "Roblox", "LocalStorage", "robloxcookies.dat");
            if (!File.Exists(path)) return found;

            try
            {
                byte[] rawBytes = ReadAllBytesShared(path);
                if (rawBytes.Length == 0) return found;

                string text = Encoding.UTF8.GetString(rawBytes);

                // Standard format: JSON containing base64 DPAPI-encrypted "CookiesData"
                try
                {
                    var doc = JsonSerializer.Deserialize<JsonElement>(text);
                    if (doc.ValueKind == JsonValueKind.Object &&
                        doc.TryGetProperty("CookiesData", out var cookiesDataProp))
                    {
                        string? b64 = cookiesDataProp.GetString();
                        if (!string.IsNullOrWhiteSpace(b64))
                        {
                            byte[] enc = Convert.FromBase64String(b64);
                            byte[] dec = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                            found.AddRange(ExtractCookiesFromText(Encoding.UTF8.GetString(dec)));
                        }
                    }
                }
                catch { }

                // Fallback: raw DPAPI blob or plain text
                if (found.Count == 0)
                {
                    try
                    {
                        byte[] dec = ProtectedData.Unprotect(rawBytes, null, DataProtectionScope.CurrentUser);
                        found.AddRange(ExtractCookiesFromText(Encoding.UTF8.GetString(dec)));
                    }
                    catch
                    {
                        found.AddRange(ExtractCookiesFromText(text));
                    }
                }
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine("AccountAutoDetector", $"robloxcookies.dat read failed: {ex.Message}");
            }

            return found;
        }

        private static IEnumerable<string> ReadRobloxRegistry()
        {
            var found = new List<string>();
            string[] subKeys =
            {
                @"SOFTWARE\Roblox\RobloxStudioBrowser\roblox.com",
                @"SOFTWARE\Roblox\RobloxBrowser\roblox.com"
            };

            foreach (var subKeyPath in subKeys)
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(subKeyPath);
                    var raw = key?.GetValue(".ROBLOSECURITY")?.ToString();
                    var token = ExtractCookieToken(raw);
                    if (!string.IsNullOrEmpty(token))
                        found.Add(token);
                }
                catch { }
            }

            return found;
        }

        private static IEnumerable<string> ReadUwpRobloxCookies()
        {
            var found = new List<string>();
            try
            {
                string packagesDir = Path.Combine(Paths.LocalAppData, "Packages");
                if (!Directory.Exists(packagesDir)) return found;

                foreach (var pkg in Directory.GetDirectories(packagesDir, "ROBLOXCORPORATION.ROBLOX_*"))
                {
                    string uwpDat = Path.Combine(pkg, "LocalState", "Roblox", "LocalStorage", "robloxcookies.dat");
                    if (!File.Exists(uwpDat))
                        uwpDat = Path.Combine(pkg, "LocalState", "robloxcookies.dat");

                    if (!File.Exists(uwpDat)) continue;

                    try
                    {
                        string text = Encoding.UTF8.GetString(ReadAllBytesShared(uwpDat));
                        var doc = JsonSerializer.Deserialize<JsonElement>(text);
                        if (doc.ValueKind == JsonValueKind.Object &&
                            doc.TryGetProperty("CookiesData", out var prop) &&
                            prop.GetString() is string b64)
                        {
                            byte[] dec = ProtectedData.Unprotect(Convert.FromBase64String(b64), null, DataProtectionScope.CurrentUser);
                            found.AddRange(ExtractCookiesFromText(Encoding.UTF8.GetString(dec)));
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return found;
        }

        private static void ScanChromiumBrowsers(AutoDetectScanResult result, Action<string, string?> tryAdd)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var browserRoots = new (string Name, string UserDataDir)[]
            {
                ("Chrome", Path.Combine(Paths.LocalAppData, "Google", "Chrome", "User Data")),
                ("Edge", Path.Combine(Paths.LocalAppData, "Microsoft", "Edge", "User Data")),
                ("Brave", Path.Combine(Paths.LocalAppData, "BraveSoftware", "Brave-Browser", "User Data")),
                ("Vivaldi", Path.Combine(Paths.LocalAppData, "Vivaldi", "User Data")),
                ("Opera", Path.Combine(appData, "Opera Software", "Opera Stable")),
                ("Opera GX", Path.Combine(appData, "Opera Software", "Opera GX Stable")),
            };

            foreach (var (name, userData) in browserRoots)
            {
                if (!Directory.Exists(userData)) continue;
                ScanChromiumUserData(name, userData, result, tryAdd);
            }

            // Also scan OrionClient's own isolated ChromeProfiles if any exist
            string orionProfiles = Path.Combine(Paths.LocalAppData, App.ProjectName, "ChromeProfiles");
            if (Directory.Exists(orionProfiles))
            {
                foreach (var dir in Directory.GetDirectories(orionProfiles))
                    ScanChromiumUserData("Orion Chrome", dir, result, tryAdd);
            }
        }

        private static void ScanChromiumUserData(
            string browserName,
            string userDataDir,
            AutoDetectScanResult result,
            Action<string, string?> tryAdd)
        {
            byte[]? aesKey = ReadChromiumDpapiKey(Path.Combine(userDataDir, "Local State"));

            var cookieFiles = new List<string>();
            AddIfExists(cookieFiles, Path.Combine(userDataDir, "Network", "Cookies"));
            AddIfExists(cookieFiles, Path.Combine(userDataDir, "Cookies"));

            try
            {
                foreach (var subDir in Directory.GetDirectories(userDataDir))
                {
                    string folder = Path.GetFileName(subDir);
                    if (folder.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                        folder.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                    {
                        AddIfExists(cookieFiles, Path.Combine(subDir, "Network", "Cookies"));
                        AddIfExists(cookieFiles, Path.Combine(subDir, "Cookies"));
                    }
                }
            }
            catch { }

            bool sawLocked = false;
            bool sawV20AppBound = false;

            foreach (var dbPath in cookieFiles.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    foreach (var row in ReadSqliteCookies(dbPath,
                        "SELECT value, encrypted_value FROM cookies WHERE host_key LIKE '%roblox.com' AND name = '.ROBLOSECURITY'"))
                    {
                        if (!string.IsNullOrWhiteSpace(row.PlainValue))
                        {
                            tryAdd(browserName, row.PlainValue);
                            continue;
                        }

                        if (row.EncryptedBlob is { Length: > 0 } blob)
                        {
                            if (IsPrefix(blob, "v20"))
                            {
                                sawV20AppBound = true;
                                continue;
                            }

                            string? decrypted = DecryptChromiumValue(blob, aesKey);
                            if (!string.IsNullOrEmpty(decrypted))
                                tryAdd(browserName, decrypted);
                        }
                    }
                }
                catch (IOException)
                {
                    sawLocked = true;
                }
                catch (Exception ex)
                {
                    App.Logger.WriteLine("AccountAutoDetector", $"{browserName} scan skipped ({Path.GetFileName(dbPath)}): {ex.Message}");
                }
            }

            if (sawV20AppBound)
                result.Notes.Add($"{browserName} uses App-Bound cookie protection (v20) — use Login with Chrome for {browserName} accounts.");
            else if (sawLocked)
                result.Notes.Add($"{browserName} cookie database is locked while {browserName} is running — close {browserName} or use Login with Chrome.");
        }

        private static byte[]? ReadChromiumDpapiKey(string localStatePath)
        {
            if (!File.Exists(localStatePath)) return null;
            try
            {
                var doc = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(localStatePath));
                if (doc.TryGetProperty("os_crypt", out var osCrypt) &&
                    osCrypt.TryGetProperty("encrypted_key", out var encKeyProp) &&
                    encKeyProp.GetString() is string b64)
                {
                    byte[] raw = Convert.FromBase64String(b64);
                    if (raw.Length > 5 && IsPrefix(raw, "DPAPI"))
                        return ProtectedData.Unprotect(raw[5..], null, DataProtectionScope.CurrentUser);
                }
            }
            catch { }
            return null;
        }

        private static string? DecryptChromiumValue(byte[] blob, byte[]? aesKey)
        {
            try
            {
                if ((IsPrefix(blob, "v10") || IsPrefix(blob, "v11")) && aesKey != null && blob.Length > 3 + 12 + 16)
                {
                    byte[] nonce = blob[3..15];
                    byte[] cipher = blob[15..(blob.Length - 16)];
                    byte[] tag = blob[(blob.Length - 16)..];
                    byte[] plain = new byte[cipher.Length];

                    using var aes = new AesGcm(aesKey, 16);
                    aes.Decrypt(nonce, cipher, tag, plain);

                    // Chromium DB >= 24 prepends a 32-byte SHA256 domain digest before the value.
                    string decoded = Encoding.UTF8.GetString(plain);
                    int markerIdx = decoded.IndexOf(CookieMarker, StringComparison.Ordinal);
                    if (markerIdx >= 0)
                        return decoded[markerIdx..];

                    if (plain.Length > 32)
                    {
                        string tail = Encoding.UTF8.GetString(plain, 32, plain.Length - 32);
                        return ExtractCookieToken(tail) ?? tail;
                    }
                    return decoded;
                }

                // Legacy Chromium DPAPI-encrypted cookie
                byte[] dpapiPlain = ProtectedData.Unprotect(blob, null, DataProtectionScope.CurrentUser);
                return ExtractCookieToken(Encoding.UTF8.GetString(dpapiPlain));
            }
            catch
            {
                return null;
            }
        }

        private static void ScanFirefoxBrowsers(Action<string, string?> tryAdd)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var ffRoots = new (string Name, string ProfilesDir)[]
            {
                ("Firefox", Path.Combine(appData, "Mozilla", "Firefox", "Profiles")),
                ("Waterfox", Path.Combine(appData, "Waterfox", "Profiles")),
                ("LibreWolf", Path.Combine(appData, "LibreWolf", "Profiles")),
            };

            foreach (var (name, profilesDir) in ffRoots)
            {
                if (!Directory.Exists(profilesDir)) continue;
                try
                {
                    foreach (var profileDir in Directory.GetDirectories(profilesDir))
                    {
                        string db = Path.Combine(profileDir, "cookies.sqlite");
                        if (!File.Exists(db)) continue;

                        try
                        {
                            foreach (var row in ReadSqliteCookies(db,
                                "SELECT value, NULL FROM moz_cookies WHERE host LIKE '%roblox.com' AND name = '.ROBLOSECURITY'"))
                            {
                                tryAdd(name, row.PlainValue);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        private static List<(string? PlainValue, byte[]? EncryptedBlob)> ReadSqliteCookies(string dbPath, string query)
        {
            var rows = new List<(string? PlainValue, byte[]? EncryptedBlob)>();
            string tempDir = Path.Combine(Path.GetTempPath(), $"orion_ck_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);

            try
            {
                string tempDb = Path.Combine(tempDir, "Cookies.db");
                CopyFileShared(dbPath, tempDb);

                if (File.Exists(dbPath + "-wal"))
                    try { CopyFileShared(dbPath + "-wal", tempDb + "-wal"); } catch { }
                if (File.Exists(dbPath + "-shm"))
                    try { CopyFileShared(dbPath + "-shm", tempDb + "-shm"); } catch { }

                if (sqlite3_open_v2(tempDb, out IntPtr db, 1 /* SQLITE_OPEN_READONLY */, IntPtr.Zero) != 0)
                    return rows;

                try
                {
                    if (sqlite3_prepare_v2(db, query, -1, out IntPtr stmt, IntPtr.Zero) != 0)
                        return rows;

                    try
                    {
                        while (sqlite3_step(stmt) == 100 /* SQLITE_ROW */)
                        {
                            string? plain = ReadColumnText(stmt, 0);
                            byte[]? blob = ReadColumnBlob(stmt, 1);
                            rows.Add((plain, blob));
                        }
                    }
                    finally
                    {
                        sqlite3_finalize(stmt);
                    }
                }
                finally
                {
                    sqlite3_close(db);
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }

            return rows;
        }

        private static string? ReadColumnText(IntPtr stmt, int col)
        {
            if (sqlite3_column_type(stmt, col) == 5 /* SQLITE_NULL */) return null;
            IntPtr ptr = sqlite3_column_text(stmt, col);
            return ptr != IntPtr.Zero ? Marshal.PtrToStringUTF8(ptr) : null;
        }

        private static byte[]? ReadColumnBlob(IntPtr stmt, int col)
        {
            if (sqlite3_column_type(stmt, col) == 5 /* SQLITE_NULL */) return null;
            int len = sqlite3_column_bytes(stmt, col);
            if (len <= 0) return null;
            IntPtr ptr = sqlite3_column_blob(stmt, col);
            if (ptr == IntPtr.Zero) return null;
            var data = new byte[len];
            Marshal.Copy(ptr, data, 0, len);
            return data;
        }

        private static void CopyFileShared(string src, string dst)
        {
            using var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var outFs = File.Create(dst);
            fs.CopyTo(outFs);
        }

        private static byte[] ReadAllBytesShared(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            return ms.ToArray();
        }

        private static bool IsPrefix(byte[] data, string asciiPrefix)
        {
            if (data.Length < asciiPrefix.Length) return false;
            for (int i = 0; i < asciiPrefix.Length; i++)
            {
                if (data[i] != (byte)asciiPrefix[i]) return false;
            }
            return true;
        }

        private static IEnumerable<string> ExtractCookiesFromText(string text)
        {
            var found = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return found;

            foreach (Match m in Regex.Matches(text, @"_\|WARNING:-DO-NOT-SHARE-THIS\.[^\s;""'<>]+"))
                found.Add(m.Value);

            return found;
        }

        private static string? ExtractCookieToken(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            raw = raw.Trim();

            if (raw.StartsWith("COOK::<", StringComparison.OrdinalIgnoreCase) && raw.EndsWith(">"))
                raw = raw[7..^1];

            if (raw.Contains("ROBLOSECURITY=", StringComparison.OrdinalIgnoreCase))
            {
                int idx = raw.IndexOf("ROBLOSECURITY=", StringComparison.OrdinalIgnoreCase);
                raw = raw[(idx + "ROBLOSECURITY=".Length)..].Split(';')[0].Trim();
            }

            int warnIdx = raw.IndexOf(CookieMarker, StringComparison.Ordinal);
            if (warnIdx >= 0)
            {
                string candidate = raw[warnIdx..].Split(new[] { ';', '\r', '\n', '"' }, 2)[0].Trim();
                return candidate.Length > 40 ? candidate : null;
            }

            return raw.StartsWith("_|", StringComparison.Ordinal) && raw.Length > 40 ? raw : null;
        }

        private static void AddIfExists(List<string> list, string path)
        {
            if (File.Exists(path)) list.Add(path);
        }

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr ppDb, int flags, IntPtr zVfs);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string zSql, int nByte, out IntPtr ppStmt, IntPtr pzTail);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr stmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_type(IntPtr stmt, int iCol);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_bytes(IntPtr stmt, int iCol);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_blob(IntPtr stmt, int iCol);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_text(IntPtr stmt, int iCol);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr stmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr db);
    }
}
