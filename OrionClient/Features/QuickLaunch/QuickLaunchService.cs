namespace OrionClient.Features.QuickLaunch
{

    public class QuickLaunchService
    {
        private static readonly string DataFile = Path.Combine(Paths.Base, "QuickLaunch.json");
        private QuickLaunchData _data = new();

        public IReadOnlyList<SavedGame> Favorites => _data.Favorites;
        public IReadOnlyList<SavedGame> RecentGames => _data.Recent;

        public QuickLaunchService() => Load();

        public async Task<List<SearchResult>> SearchGamesAsync(string query, int limit = 12)
        {
            try
            {
                string effectiveQuery = string.IsNullOrWhiteSpace(query) ? "popular" : query.Trim();
                string sessionId = Guid.NewGuid().ToString();
                var url = $"https://apis.roblox.com/search-api/omni-search?searchQuery={Uri.EscapeDataString(effectiveQuery)}&sessionId={sessionId}&pageType=all";
                var json = await App.HttpClient.GetStringAsync(url);
                var data = JsonSerializer.Deserialize<JsonElement>(json);

                var results = new List<SearchResult>();
                var seenUniverses = new HashSet<long>();

                if (data.TryGetProperty("searchResults", out var groups))
                {
                    foreach (var group in groups.EnumerateArray())
                    {
                        if (!group.TryGetProperty("contents", out var contents))
                            continue;

                        foreach (var game in contents.EnumerateArray())
                        {
                            if (game.TryGetProperty("contentGroupType", out var cgt) &&
                                !string.Equals(cgt.GetString(), "Game", StringComparison.OrdinalIgnoreCase) &&
                                (!game.TryGetProperty("contentType", out var ct) ||
                                 !string.Equals(ct.GetString(), "Game", StringComparison.OrdinalIgnoreCase)))
                                continue;

                            long universeId = game.TryGetProperty("universeId", out var uidEl) && uidEl.ValueKind == JsonValueKind.Number
                                ? uidEl.GetInt64()
                                : (game.TryGetProperty("contentId", out var cidEl) && cidEl.ValueKind == JsonValueKind.Number ? cidEl.GetInt64() : 0);

                            long placeId = game.TryGetProperty("rootPlaceId", out var pidEl) && pidEl.ValueKind == JsonValueKind.Number
                                ? pidEl.GetInt64()
                                : (game.TryGetProperty("placeId", out var pid2El) && pid2El.ValueKind == JsonValueKind.Number ? pid2El.GetInt64() : 0);

                            string? name = game.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;

                            if (universeId <= 0 || placeId <= 0 || string.IsNullOrWhiteSpace(name))
                                continue;

                            if (!seenUniverses.Add(universeId))
                                continue;

                            results.Add(new SearchResult
                            {
                                UniverseId = universeId,
                                PlaceId = placeId,
                                Name = name,
                                CreatorName = game.TryGetProperty("creatorName", out var cn) ? cn.GetString() ?? "" : "",
                                Playing = game.TryGetProperty("playerCount", out var pc) && pc.ValueKind == JsonValueKind.Number ? pc.GetInt32() : 0,
                                TotalUpVotes = game.TryGetProperty("totalUpVotes", out var uv) && uv.ValueKind == JsonValueKind.Number ? uv.GetInt64() : 0,
                                TotalDownVotes = game.TryGetProperty("totalDownVotes", out var dv) && dv.ValueKind == JsonValueKind.Number ? dv.GetInt64() : 0,
                            });

                            if (results.Count >= limit)
                                break;
                        }

                        if (results.Count >= limit)
                            break;
                    }
                }

                if (results.Count > 0)
                {
                    var ids = string.Join(",", results.Select(r => r.UniverseId));
                    try
                    {
                        var thumbJson = await App.HttpClient.GetStringAsync(
                            $"https://thumbnails.roblox.com/v1/games/icons?universeIds={ids}&returnPolicy=PlaceHolder&size=150x150&format=Png");
                        var thumbData = JsonSerializer.Deserialize<JsonElement>(thumbJson);
                        if (thumbData.TryGetProperty("data", out var thumbs))
                        {
                            foreach (var thumb in thumbs.EnumerateArray())
                            {
                                var uid = thumb.GetProperty("targetId").GetInt64();
                                var url2 = thumb.GetProperty("imageUrl").GetString();
                                var match = results.FirstOrDefault(r => r.UniverseId == uid);
                                if (match != null) match.ThumbnailUrl = url2;
                            }
                        }
                    }
                    catch { }
                }

                return results;
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine("QuickLaunch", $"Search failed: {ex.Message}");
                return new();
            }
        }

        public void LaunchGame(long placeId, string? serverId = null)
        {
            var url = serverId != null
                ? $"roblox://experiences/start?placeId={placeId}&gameInstanceId={serverId}"
                : $"roblox://experiences/start?placeId={placeId}";

            UI.Elements.Dialogs.SplashScreenDialog.CloseSplash(0);
            LaunchHandler.LaunchRobloxDetached(null, url);
            App.Logger.WriteLine("QuickLaunch", $"Launching PlaceId {placeId}");
        }

        public void AddFavorite(SavedGame game)
        {
            if (_data.Favorites.Any(f => f.PlaceId == game.PlaceId)) return;
            _data.Favorites.Insert(0, game);
            if (_data.Favorites.Count > 50) _data.Favorites.RemoveAt(50);
            Save();
        }

        public void RemoveFavorite(long placeId)
        {
            _data.Favorites.RemoveAll(f => f.PlaceId == placeId);
            Save();
        }

        public void TrackPlayed(SavedGame game)
        {
            _data.Recent.RemoveAll(r => r.PlaceId == game.PlaceId);
            game.LastPlayed = DateTime.UtcNow;
            _data.Recent.Insert(0, game);
            if (_data.Recent.Count > 30) _data.Recent.RemoveAt(30);
            Save();
        }

        public bool IsFavorite(long placeId) => _data.Favorites.Any(f => f.PlaceId == placeId);

        private void Load()
        {
            if (!File.Exists(DataFile)) return;
            try
            {
                _data = JsonSerializer.Deserialize<QuickLaunchData>(File.ReadAllText(DataFile)) ?? new();
            }
            catch
            {
                try
                {
                    var backup = DataFile + ".bak";
                    if (File.Exists(backup))
                        _data = JsonSerializer.Deserialize<QuickLaunchData>(File.ReadAllText(backup)) ?? new();
                    else
                        _data = new();
                }
                catch { _data = new(); }
            }
        }

        private void Save()
        {
            try
            {
                var tmp = DataFile + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));

                if (File.Exists(DataFile))
                    File.Replace(tmp, DataFile, DataFile + ".bak");
                else
                    File.Move(tmp, DataFile);
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine("QuickLaunch", $"Failed to save data: {ex.Message}");
            }
        }
    }

    public class QuickLaunchData
    {
        [JsonPropertyName("favorites")]
        public List<SavedGame> Favorites { get; set; } = new();

        [JsonPropertyName("recent")]
        public List<SavedGame> Recent { get; set; } = new();
    }

    public class SavedGame
    {
        [JsonPropertyName("place_id")]
        public long PlaceId { get; set; }

        [JsonPropertyName("universe_id")]
        public long UniverseId { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("creator")]
        public string CreatorName { get; set; } = "";

        [JsonPropertyName("thumbnail")]
        public string? ThumbnailUrl { get; set; }

        [JsonPropertyName("last_played")]
        public DateTime? LastPlayed { get; set; }
    }

    public class SearchResult
    {
        public long UniverseId { get; set; }
        public long PlaceId { get; set; }
        public string Name { get; set; } = "";
        public string CreatorName { get; set; } = "";
        public int Playing { get; set; }
        public long TotalUpVotes { get; set; }
        public long TotalDownVotes { get; set; }
        public string? ThumbnailUrl { get; set; }

        public string PlayingText => Playing > 1000
            ? (Playing / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + "k"
            : Playing.ToString(CultureInfo.InvariantCulture);
        public double LikePercent => TotalUpVotes + TotalDownVotes > 0
            ? (double)TotalUpVotes / (TotalUpVotes + TotalDownVotes) * 100 : 0;
    }
}
