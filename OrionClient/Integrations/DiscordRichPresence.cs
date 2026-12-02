using System.Collections.Concurrent;
using System.Windows;
using System.Text.Json;
using OrionClient.Models.RobloxApi;
using DiscordRPC;

namespace OrionClient.Integrations
{
    public class DiscordRichPresence : IDisposable
    {

        public const string DefaultDiscordAppId = "1576280652876091683";
        public const string OrionIconUrl = "https://cdn.discordapp.com/app-icons/1576280652876091683/fc5e2f227234db26628b7433b8ff2f3f.png?size=512";

        private readonly DiscordRpcClient _rpcClient;
        private readonly ActivityWatcher _activityWatcher;
        private readonly ConcurrentQueue<Message> _messageQueue = new();
        private readonly object _presenceLock = new();
        private readonly DateTime _sessionStartUtc = DateTime.UtcNow;
        private readonly System.Timers.Timer _heartbeatTimer;

        private DiscordRPC.RichPresence? _currentPresence;
        private DiscordRPC.RichPresence? _originalPresence;

        private FixedSizeList<ThumbnailCacheEntry> _thumbnailCache = new FixedSizeList<ThumbnailCacheEntry>(20);

        private ulong? _smallImgBeingFetched = null;
        private ulong? _largeImgBeingFetched = null;
        private CancellationTokenSource? _fetchThumbnailsToken;

        private bool _visible = true;

        public static string ResolveApplicationId()
        {
            var custom = App.Settings.Prop.DiscordApplicationId?.Trim();
            if (!string.IsNullOrEmpty(custom) && custom.Length >= 17 && custom.All(char.IsDigit))
                return custom;

            return DefaultDiscordAppId;
        }

        public DiscordRichPresence(ActivityWatcher activityWatcher)
        {
            const string LOG_IDENT = "DiscordRichPresence";

            _activityWatcher = activityWatcher;
            _rpcClient = new DiscordRpcClient(ResolveApplicationId());

            _activityWatcher.OnGameJoin += (_, _) => Task.Run(async () =>
            {
                try
                {
                    await SetCurrentGame();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    App.Logger.WriteException("DiscordRichPresence::OnGameJoin", ex);
                }
            });
            _activityWatcher.OnGameLeave += (_, _) => Task.Run(async () =>
            {
                try
                {
                    await SetCurrentGame();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    App.Logger.WriteException("DiscordRichPresence::OnGameLeave", ex);
                }
            });
            _activityWatcher.OnRPCMessage += (_, message) => ProcessRPCMessage(message);

            _rpcClient.OnReady += (_, e) =>
            {
                App.Logger.WriteLine(LOG_IDENT, $"Received ready from user {e.User} ({e.User.ID})");
                UpdatePresence();
            };

            _rpcClient.OnPresenceUpdate += (_, e) =>
                App.Logger.WriteLine(LOG_IDENT, "Presence updated");

            _rpcClient.OnError += (_, e) =>
                App.Logger.WriteLine(LOG_IDENT, $"An RPC error occurred - {e.Message}");

            _rpcClient.OnConnectionEstablished += (_, e) =>
                App.Logger.WriteLine(LOG_IDENT, "Established connection with Discord RPC");

            _rpcClient.OnClose += (_, e) =>
                App.Logger.WriteLine(LOG_IDENT, $"Lost connection to Discord RPC - {e.Reason} ({e.Code})");

            _rpcClient.Initialize();
            SetIdlePresence();

            // Periodic heartbeat to prevent third-party recording tools (like Medal) from overriding OrionClient's presence
            _heartbeatTimer = new System.Timers.Timer(6000);
            _heartbeatTimer.Elapsed += (_, _) =>
            {
                if (_visible && _currentPresence != null && _rpcClient.IsInitialized)
                {
                    try { _rpcClient.SetPresence(_currentPresence); } catch { }
                }
            };
            _heartbeatTimer.AutoReset = true;
            _heartbeatTimer.Start();
        }

        public void ProcessRPCMessage(Message message, bool implicitUpdate = true)
        {
            const string LOG_IDENT = "DiscordRichPresence::ProcessRPCMessage";

            if (message.Command != "SetRichPresence" && message.Command != "SetLaunchData")
                return;

            DiscordRPC.RichPresence? currentPresence;
            DiscordRPC.RichPresence? originalPresence;

            lock (_presenceLock)
            {
                currentPresence = _currentPresence;
                originalPresence = _originalPresence;
            }

            if (currentPresence is null || originalPresence is null)
            {
                App.Logger.WriteLine(LOG_IDENT, "Presence is not set, enqueuing message");
                _messageQueue.Enqueue(message);
                return;
            }

            if (message.Command == "SetLaunchData")
            {
                currentPresence.Buttons = GetButtons();
            }
            else if (message.Command == "SetRichPresence")
            {
                ProcessSetRichPresence(message, implicitUpdate, currentPresence, originalPresence);
            }

            if (implicitUpdate)
                UpdatePresence();
        }

        private void AddToThumbnailCache(ulong id, string? url)
        {
            if (url != null)
                _thumbnailCache.Add(new ThumbnailCacheEntry { Id = id, Url = url });
        }

        private async Task UpdatePresenceIconsAsync(ulong? smallImg, ulong? largeImg, bool implicitUpdate, CancellationToken token)
        {
            Debug.Assert(smallImg != null || largeImg != null);

            if (smallImg != null && largeImg != null)
            {
                string?[] urls = await Thumbnails.GetThumbnailUrlsAsync(new List<ThumbnailRequest>
                {
                    new ThumbnailRequest
                    {
                        TargetId = (ulong)smallImg,
                        Type = "Asset",
                        Size = "512x512",
                        IsCircular = false
                    },
                    new ThumbnailRequest
                    {
                        TargetId = (ulong)largeImg,
                        Type = "Asset",
                        Size = "512x512",
                        IsCircular = false
                    }
                }, token);

                string? smallUrl = urls[0];
                string? largeUrl = urls[1];

                AddToThumbnailCache((ulong)smallImg, smallUrl);
                AddToThumbnailCache((ulong)largeImg, largeUrl);

                if (_currentPresence != null)
                {
                    _currentPresence.Assets.SmallImageKey = smallUrl;
                    _currentPresence.Assets.LargeImageKey = largeUrl;
                }
            }
            else if (smallImg != null)
            {
                string? url = await Thumbnails.GetThumbnailUrlAsync(new ThumbnailRequest
                {
                    TargetId = (ulong)smallImg,
                    Type = "Asset",
                    Size = "512x512",
                    IsCircular = false
                }, token);

                AddToThumbnailCache((ulong)smallImg, url);

                if (_currentPresence != null)
                    _currentPresence.Assets.SmallImageKey = url;
            }
            else if (largeImg != null)
            {
                string? url = await Thumbnails.GetThumbnailUrlAsync(new ThumbnailRequest
                {
                    TargetId = (ulong)largeImg,
                    Type = "Asset",
                    Size = "512x512",
                    IsCircular = false
                }, token);

                AddToThumbnailCache((ulong)largeImg, url);

                if (_currentPresence != null)
                    _currentPresence.Assets.LargeImageKey = url;
            }

            lock (_presenceLock)
            {
                _smallImgBeingFetched = null;
                _largeImgBeingFetched = null;
            }

            if (implicitUpdate)
                UpdatePresence();
        }

        private void ProcessSetRichPresence(Message message, bool implicitUpdate, DiscordRPC.RichPresence currentPresence, DiscordRPC.RichPresence originalPresence)
        {
            const string LOG_IDENT = "DiscordRichPresence::ProcessSetRichPresence";
            Models.OrionClientRPC.RichPresence? presenceData;

            lock (_presenceLock)
            {
                if (_fetchThumbnailsToken != null)
                {
                    _fetchThumbnailsToken.Cancel();
                    _fetchThumbnailsToken.Dispose();
                    _fetchThumbnailsToken = null;
                }
            }

            try
            {
                presenceData = message.Data.Deserialize<Models.OrionClientRPC.RichPresence>();
            }
            catch (Exception)
            {
                App.Logger.WriteLine(LOG_IDENT, "Failed to parse message! (JSON deserialization threw an exception)");
                return;
            }

            if (presenceData is null)
            {
                App.Logger.WriteLine(LOG_IDENT, "Failed to parse message! (JSON deserialization returned null)");
                return;
            }

            if (presenceData.Details is not null)
            {
                if (presenceData.Details.Length > 128)
                    App.Logger.WriteLine(LOG_IDENT, $"Details cannot be longer than 128 characters");
                else if (presenceData.Details == "<reset>")
                    currentPresence.Details = originalPresence.Details;
                else
                    currentPresence.Details = presenceData.Details;
            }

            if (presenceData.State is not null)
            {
                if (presenceData.State.Length > 128)
                    App.Logger.WriteLine(LOG_IDENT, $"State cannot be longer than 128 characters");
                else if (presenceData.State == "<reset>")
                    currentPresence.State = originalPresence.State;
                else
                    currentPresence.State = presenceData.State;
            }

            if (presenceData.TimestampStart == 0)
                currentPresence.Timestamps.Start = null;
            else if (presenceData.TimestampStart is not null)
                currentPresence.Timestamps.StartUnixMilliseconds = presenceData.TimestampStart * 1000;

            if (presenceData.TimestampEnd == 0)
                currentPresence.Timestamps.End = null;
            else if (presenceData.TimestampEnd is not null)
                currentPresence.Timestamps.EndUnixMilliseconds = presenceData.TimestampEnd * 1000;

            ulong? smallImgFetch = null;
            ulong? largeImgFetch = null;

            if (presenceData.SmallImage is not null && !App.Settings.Prop.ShowAccountOnRichPresence)
            {
                if (presenceData.SmallImage.Clear)
                {
                    currentPresence.Assets.SmallImageKey = "";
                    _smallImgBeingFetched = null;
                }
                else if (presenceData.SmallImage.Reset)
                {
                    currentPresence.Assets.SmallImageText = originalPresence.Assets.SmallImageText;
                    currentPresence.Assets.SmallImageKey = originalPresence.Assets.SmallImageKey;
                    _smallImgBeingFetched = null;
                }
                else
                {
                    if (presenceData.SmallImage.AssetId is not null)
                    {
                        ThumbnailCacheEntry? entry = _thumbnailCache.FirstOrDefault(x => x.Id == presenceData.SmallImage.AssetId);

                        if (entry == null)
                        {
                            smallImgFetch = presenceData.SmallImage.AssetId;
                        }
                        else
                        {
                            currentPresence.Assets.SmallImageKey = entry.Url;
                            _smallImgBeingFetched = null;
                        }
                    }

                    if (presenceData.SmallImage.HoverText is not null)
                        currentPresence.Assets.SmallImageText = presenceData.SmallImage.HoverText;
                }
            }

            if (presenceData.LargeImage is not null)
            {
                if (presenceData.LargeImage.Clear)
                {
                    currentPresence.Assets.LargeImageKey = "";
                    _largeImgBeingFetched = null;
                }
                else if (presenceData.LargeImage.Reset)
                {
                    currentPresence.Assets.LargeImageText = originalPresence.Assets.LargeImageText;
                    currentPresence.Assets.LargeImageKey = originalPresence.Assets.LargeImageKey;
                    _largeImgBeingFetched = null;
                }
                else
                {
                    if (presenceData.LargeImage.AssetId is not null)
                    {
                        ThumbnailCacheEntry? entry = _thumbnailCache.FirstOrDefault(x => x.Id == presenceData.LargeImage.AssetId);

                        if (entry == null)
                        {
                            largeImgFetch = presenceData.LargeImage.AssetId;
                        }
                        else
                        {
                            currentPresence.Assets.LargeImageKey = entry.Url;
                            _largeImgBeingFetched = null;
                        }
                    }

                    if (presenceData.LargeImage.HoverText is not null)
                        currentPresence.Assets.LargeImageText = presenceData.LargeImage.HoverText;
                }
            }

            lock (_presenceLock)
            {
                if (smallImgFetch != null)
                    _smallImgBeingFetched = smallImgFetch;
                if (largeImgFetch != null)
                    _largeImgBeingFetched = largeImgFetch;

                if (_smallImgBeingFetched != null || _largeImgBeingFetched != null)
                {
                    var cts = new CancellationTokenSource();
                    _fetchThumbnailsToken = cts;

                    ulong? smallImg = _smallImgBeingFetched;
                    ulong? largeImg = _largeImgBeingFetched;

                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await UpdatePresenceIconsAsync(smallImg, largeImg, implicitUpdate, cts.Token);
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception ex)
                        {
                            App.Logger.WriteException(LOG_IDENT, ex);
                        }
                        finally
                        {
                            lock (_presenceLock)
                            {
                                if (_fetchThumbnailsToken == cts)
                                    _fetchThumbnailsToken = null;
                            }

                            cts.Dispose();
                        }
                    });
                }
            }
        }

        public void SetVisibility(bool visible)
        {
            App.Logger.WriteLine("DiscordRichPresence::SetVisibility", $"Setting presence visibility ({visible})");

            _visible = visible;

            if (_visible)
                UpdatePresence();
            else
                _rpcClient.ClearPresence();
        }

        private void SetIdlePresence()
        {
            if (_activityWatcher.InGame)
            {
                _ = Task.Run(async () => await SetCurrentGame());
                return;
            }

            string state = "In Roblox menu";
            try
            {
                if (App.Settings.Prop.ShowAccountOnRichPresence)
                {
                    var manager = new Features.AccountSwitcher.AccountManager();
                    var active = manager.GetActiveAccount();
                    if (active != null)
                        state = $"@{active.Username} · In Roblox menu";
                }
            }
            catch { }

            lock (_presenceLock)
            {
                _currentPresence = new DiscordRPC.RichPresence
                {
                    Details = "Using OrionClient",
                    State = state,
                    Timestamps = new Timestamps { Start = _sessionStartUtc },
                    Assets = new Assets
                    {
                        LargeImageKey = OrionIconUrl,
                        LargeImageText = $"OrionClient v{App.Version}"
                    }
                };

                _originalPresence = _currentPresence.Clone();
            }

            UpdatePresence();
        }

        public async Task<bool> SetCurrentGame()
        {
            const string LOG_IDENT = "DiscordRichPresence::SetCurrentGame";

            if (!_activityWatcher.InGame)
            {
                App.Logger.WriteLine(LOG_IDENT, "Not in game, showing OrionClient idle presence");

                _messageQueue.Clear();
                SetIdlePresence();
                return true;
            }

            var activity = _activityWatcher.Data;
            long placeId = activity.PlaceId;

            App.Logger.WriteLine(LOG_IDENT, $"Setting presence for Place ID {placeId}");

            var timeStarted = activity.TimeJoined;

            if (activity.RootActivity is not null)
                timeStarted = activity.RootActivity.TimeJoined;

            // Resolve UniverseId from PlaceId if needed
            if (activity.UniverseId <= 0 && placeId > 0)
            {
                try
                {
                    var uj = await App.HttpClient.GetStringAsync($"https://apis.roblox.com/universes/v1/places/{placeId}/universe");
                    var ud = JsonSerializer.Deserialize<JsonElement>(uj);
                    if (ud.TryGetProperty("universeId", out var uid))
                        activity.UniverseId = uid.GetInt64();
                }
                catch (Exception ex)
                {
                    App.Logger.WriteLine(LOG_IDENT, $"Failed to resolve universeId for place {placeId}: {ex.Message}");
                }
            }

            if (activity.UniverseDetails is null && activity.UniverseId > 0)
            {
                try
                {
                    await UniverseDetails.FetchSingle(activity.UniverseId);
                    activity.UniverseDetails = UniverseDetails.LoadFromCache(activity.UniverseId);
                }
                catch (Exception ex)
                {
                    App.Logger.WriteException(LOG_IDENT, ex);
                }
            }

            if (!_activityWatcher.InGame || placeId != activity.PlaceId)
            {
                App.Logger.WriteLine(LOG_IDENT, "Aborting presence set because game activity has changed");
                return false;
            }

            string icon = OrionIconUrl;
            string smallImageText = "Using OrionClient · Roblox";
            string smallImage = OrionIconUrl;
            string universeName = "Playing Roblox";
            string status = "In Game";

            var universeDetails = activity.UniverseDetails;
            if (universeDetails != null)
            {
                if (!string.IsNullOrEmpty(universeDetails.Thumbnail?.ImageUrl))
                    icon = universeDetails.Thumbnail.ImageUrl!;

                universeName = universeDetails.Data.Name;

                status = _activityWatcher.Data.ServerType switch
                {
                    ServerType.Private => "In a private server",
                    ServerType.Reserved => "In a reserved server",
                    _ => $"by {universeDetails.Data.Creator.Name}" + (universeDetails.Data.Creator.HasVerifiedBadge ? " ☑️" : ""),
                };
            }
            else if (placeId > 0)
            {
                universeName = $"Place {placeId}";
            }

            if (App.Settings.Prop.ShowAccountOnRichPresence)
            {
                try
                {
                    if (activity.UserId > 0)
                    {
                        var userDetails = await UserDetails.Fetch(activity.UserId);
                        if (!string.IsNullOrEmpty(userDetails.Thumbnail?.ImageUrl))
                            smallImage = userDetails.Thumbnail.ImageUrl!;
                        smallImageText = $"@{userDetails.Data.Name} · Using OrionClient Roblox";
                    }
                    else
                    {
                        var manager = new Features.AccountSwitcher.AccountManager();
                        var active = manager.GetActiveAccount();
                        if (active != null)
                            smallImageText = $"@{active.Username} · Using OrionClient Roblox";
                    }
                }
                catch { }
            }

            if (universeName.Length < 2)
                universeName = $"{universeName}\x2800\x2800\x2800";

            lock (_presenceLock)
            {
                _currentPresence = new DiscordRPC.RichPresence
                {
                    Details = universeName,
                    State = status,
                    Timestamps = new Timestamps { Start = timeStarted.ToUniversalTime() },
                    Buttons = GetButtons(),
                    Assets = new Assets
                    {
                        LargeImageKey = icon,
                        LargeImageText = universeName,
                        SmallImageKey = smallImage,
                        SmallImageText = smallImageText
                    }
                };

                _originalPresence = _currentPresence.Clone();
            }

            if (_messageQueue.TryDequeue(out var queuedMessage))
            {
                App.Logger.WriteLine(LOG_IDENT, "Processing queued messages");
                ProcessRPCMessage(queuedMessage, false);
            }

            UpdatePresence();

            return true;
        }

        public Button[] GetButtons()
        {
            var buttons = new List<Button>();

            var data = _activityWatcher.Data;

            if (!App.Settings.Prop.HideRPCButtons)
            {
                bool show = false;

                if (data.ServerType == ServerType.Public)
                    show = true;
                else if (data.ServerType == ServerType.Reserved && !String.IsNullOrEmpty(data.RPCLaunchData))
                    show = true;

                if (show)
                {
                    buttons.Add(new Button
                    {
                        Label = "Join server",
                        Url = data.GetInviteDeeplink()
                    });
                }
            }

            buttons.Add(new Button
            {
                Label = "See game page",
                Url = $"https://www.roblox.com/games/{data.PlaceId}"
            });

            return buttons.ToArray();
        }

        public void UpdatePresence()
        {
            const string LOG_IDENT = "DiscordRichPresence::UpdatePresence";

            if (_currentPresence is null)
            {
                App.Logger.WriteLine(LOG_IDENT, $"Presence is empty, clearing");
                _rpcClient.ClearPresence();
                return;
            }

            App.Logger.WriteLine(LOG_IDENT, $"Updating presence");

            if (_visible)
                _rpcClient.SetPresence(_currentPresence);
        }

        public void Dispose()
        {
            App.Logger.WriteLine("DiscordRichPresence::Dispose", "Cleaning up Discord RPC and Presence");

            lock (_presenceLock)
            {
                _fetchThumbnailsToken?.Cancel();
                _fetchThumbnailsToken?.Dispose();
                _fetchThumbnailsToken = null;
            }

            _heartbeatTimer?.Dispose();
            _rpcClient.ClearPresence();
            _rpcClient.Dispose();
            GC.SuppressFinalize(this);
        }
    }

    /// <summary>
    /// Maintains Discord Rich Presence ("Using OrionClient · Roblox") while the OrionClient launcher
    /// is open and yields automatically whenever the Roblox game Watcher takes over Discord IPC.
    /// </summary>
    public sealed class ClientPresenceService : IDisposable
    {
        private readonly DateTime _startedUtc = DateTime.UtcNow;
        private DateTime? _studioStartedUtc;
        private readonly CancellationTokenSource _cts = new();
        private DiscordRpcClient? _client;
        private bool _disposed;

        public void Start()
        {
            if (!App.Settings.Prop.UseDiscordRichPresence)
                return;

            _ = Task.Run(() => RunLoopAsync(_cts.Token));
        }

        private async Task RunLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && !_disposed)
            {
                try
                {
                    bool enabled = App.Settings.Prop.UseDiscordRichPresence;
                    bool isStudioRunning = IsStudioProcessRunning();
                    bool watcherActive = IsWatcherActive();

                    if (!enabled || (watcherActive && !isStudioRunning))
                    {
                        StopClient();
                    }
                    else
                    {
                        EnsureClientRunning();
                        PublishPresence();
                    }
                }
                catch { }

                try { await Task.Delay(3000, ct); }
                catch (OperationCanceledException) { break; }
            }

            StopClient();
        }

        private static bool IsStudioProcessRunning()
        {
            return System.Diagnostics.Process.GetProcessesByName("RobloxStudioBeta").Length > 0
                || System.Diagnostics.Process.GetProcessesByName("RobloxStudio").Length > 0
                || System.Diagnostics.Process.GetProcessesByName("RobloxStudioLauncherBeta").Length > 0;
        }

        private static bool IsWatcherActive()
        {
            try
            {
                if (Semaphore.TryOpenExisting("OrionClient-Watcher", out var sem))
                {
                    sem.Dispose();
                    return true;
                }
            }
            catch { }
            return false;
        }

        private void EnsureClientRunning()
        {
            if (_client != null)
                return;

            var client = new DiscordRpcClient(DiscordRichPresence.ResolveApplicationId());
            client.OnReady += (_, _) =>
            {
                try { PublishPresence(); } catch { }
            };
            client.Initialize();
            _client = client;
        }

        private void PublishPresence()
        {
            var client = _client;
            if (client == null || client.IsDisposed)
                return;

            bool isStudioRunning = IsStudioProcessRunning();

            if (isStudioRunning)
            {
                if (_studioStartedUtc == null)
                    _studioStartedUtc = DateTime.UtcNow;

                client.SetPresence(new DiscordRPC.RichPresence
                {
                    Details = "Using OrionClient",
                    State = "Roblox Studio",
                    Timestamps = new Timestamps { Start = _studioStartedUtc.Value },
                    Assets = new Assets
                    {
                        LargeImageKey = "https://upload.wikimedia.org/wikipedia/commons/thumb/a/ab/Roblox_Studio_logo_2021_present.png/512px-Roblox_Studio_logo_2021_present.png",
                        LargeImageText = "Roblox Studio",
                        SmallImageKey = DiscordRichPresence.OrionIconUrl,
                        SmallImageText = $"OrionClient v{App.Version}"
                    }
                });
                return;
            }

            _studioStartedUtc = null;
            string state = $"v{App.Version} · Ready in Launcher";
            try
            {
                if (App.Settings.Prop.ShowAccountOnRichPresence)
                {
                    var active = new Features.AccountSwitcher.AccountManager().GetActiveAccount();
                    if (active != null)
                        state = $"@{active.Username} · Ready";
                }
            }
            catch { }

            client.SetPresence(new DiscordRPC.RichPresence
            {
                Details = "Using OrionClient",
                State = state,
                Timestamps = new Timestamps { Start = _startedUtc },
                Assets = new Assets
                {
                    LargeImageKey = DiscordRichPresence.OrionIconUrl,
                    LargeImageText = $"OrionClient v{App.Version}"
                }
            });
        }

        private void StopClient()
        {
            var c = _client;
            _client = null;
            if (c == null) return;
            try { c.ClearPresence(); } catch { }
            try { c.Dispose(); } catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _cts.Cancel();
            StopClient();
            _cts.Dispose();
        }
    }
}
