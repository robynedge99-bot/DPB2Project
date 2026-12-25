using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesSuite.Bot
{
    public sealed class EquippedSlotSnapshot
    {
        public string SlotName { get; set; } = string.Empty;
        public string TradeCategory { get; set; } = string.Empty;
        public string EquippedItemName { get; set; } = "(Empty)";
        public string BaseType { get; set; } = string.Empty;
        public int ItemLevel { get; set; }
        public int RequiredLevel { get; set; }
        public double EquippedScore { get; set; }
        public int GrantedStr { get; set; }
        public int GrantedDex { get; set; }
        public int GrantedInt { get; set; }
        public int GrantedSpirit { get; set; }
        public int GrantedTotalResist { get; set; }
        public int GrantedFireRes { get; set; }
        public int GrantedColdRes { get; set; }
        public int GrantedLightningRes { get; set; }
        public int MaxUsableStr { get; set; }
        public int MaxUsableDex { get; set; }
        public int MaxUsableInt { get; set; }
        public int RequiredMinSpirit { get; set; }
        public int RequiredMinTotalResist { get; set; }
        public List<string> StatLines { get; set; } = new List<string>();
    }

    public sealed class LiveCharacterSnapshot
    {
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
        public string CharacterName { get; set; } = string.Empty;
        public string League { get; set; } = "Conquerors of Wraeclast";
        public int Level { get; set; }
        public string AreaName { get; set; } = string.Empty;
        public bool IsInGame { get; set; }
        public bool IsInTownOrHideout { get; set; }
        public bool IsInSellerHideout { get; set; }
        public int Strength { get; set; }
        public int Dexterity { get; set; }
        public int Intelligence { get; set; }
        public int SpiritTotal { get; set; }
        public int SpiritReserved { get; set; }
        public int SpiritFree { get; set; }
        public int TotalFireRes { get; set; }
        public int TotalColdRes { get; set; }
        public int TotalLightningRes { get; set; }
        public int CombatZoneResPenalty { get; set; }
        public int EffectiveGoldReserveFloor { get; set; }
        public string ActiveBuildProfile { get; set; } = string.Empty;
        public string ActiveBuildStage { get; set; } = string.Empty;
        public string PreferredArmourDefense { get; set; } = string.Empty;
        public bool EternalLifeAllocated { get; set; }
        public bool ChaosInoculationAllocated { get; set; }
        public Dictionary<string, Dictionary<string, double>> ActiveSlotMinGates { get; set; } = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
        public List<string> TargetUniques { get; set; } = new List<string>();
        public Dictionary<string, double> ActiveStatWeights { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public StashBankrollSnapshot Bankroll { get; set; } = new StashBankrollSnapshot();
        public AutoCraftingTelemetrySnapshot CraftingTelemetry { get; set; } = new AutoCraftingTelemetrySnapshot();
        public List<EquippedSlotSnapshot> EquippedSlots { get; set; } = new List<EquippedSlotSnapshot>();
    }

    public sealed class MarketBuyOrder
    {
        public string OrderId { get; set; } = Guid.NewGuid().ToString("N");
        public string ItemId { get; set; } = string.Empty;
        public string ItemName { get; set; } = string.Empty;
        public string SlotName { get; set; } = string.Empty;
        public string HideoutToken { get; set; } = string.Empty;
        [JsonIgnore]
        public string PoeSessId { get; set; } = string.Empty;
        public double PriceAmount { get; set; }
        public string PriceCurrency { get; set; } = "exalted";
        public double NormalizedPriceEx { get; set; }
        public int GoldFee { get; set; }
        public double ExpectedScore { get; set; }
        public double EquippedScore { get; set; }
        public bool IsFlipOrder { get; set; }
        public bool IsAutoStaged { get; set; }
        public double MaxExaltBudget { get; set; }
        public double MaxDivineBudget { get; set; } = -1;
        public double TargetRelistPriceEx { get; set; }
        public double MinProfitEx { get; set; }
        public string Status { get; set; } = "Pending"; // Pending, Teleporting, Completed, Failed, Rejected
        public string StatusMessage { get; set; } = "Queued for next Hideout/Town window";
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class StagedUpgradeAlert
    {
        public string AlertId { get; set; } = Guid.NewGuid().ToString("N");
        public string ItemId { get; set; } = string.Empty;
        public string SlotName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string PriceDisplay { get; set; } = string.Empty;
        public double NormalizedPriceEx { get; set; }
        public int GoldFee { get; set; }
        public double EquippedScore { get; set; }
        public double CandidateScore { get; set; }
        public double ScoreDelta { get; set; }
        public double RoiPerExalt { get; set; }
        public string ConstraintSummary { get; set; } = string.Empty;
        public string SearchUrl { get; set; } = string.Empty;
        public string Status { get; set; } = "Staged";
        public DateTime DiscoveredUtc { get; set; } = DateTime.UtcNow;
        public JObject Listing { get; set; }
    }

    public sealed class CurrencyArbitrageOrder
    {
        public string OrderId { get; set; } = Guid.NewGuid().ToString("N");
        public string WantCurrency { get; set; } = string.Empty;
        public string HaveCurrency { get; set; } = string.Empty;
        public int WantQuantity { get; set; }
        public int HaveQuantity { get; set; }
        public int GoldFee { get; set; }
        public double ExpectedProfitEx { get; set; }
        // Backward-compatibility aliases for MarketApp payloads (ArbitrageOrder)
        [JsonProperty("GiveAmount")]
        private double? LegacyGiveAmount
        {
            set { if (value.HasValue && HaveQuantity <= 0 && value.Value > 0) HaveQuantity = (int)Math.Round(value.Value); }
        }
        [JsonProperty("ExpectedReceiveAmount")]
        private double? LegacyReceiveAmount
        {
            set { if (value.HasValue && WantQuantity <= 0 && value.Value > 0) WantQuantity = (int)Math.Round(value.Value); }
        }
        [JsonProperty("NetProfitEx")]
        private double? LegacyNetProfitEx
        {
            set { if (value.HasValue && Math.Abs(ExpectedProfitEx) < 1e-9) ExpectedProfitEx = value.Value; }
        }
        public string Status { get; set; } = "Pending"; // Pending, Executing, Completed, Failed, Rejected
        public string StatusMessage { get; set; } = "Queued for Faustus CurrencyExchangeUi";
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class LiveMarketRatioQuote
    {
        public string WantCurrency { get; set; } = string.Empty;
        public string HaveCurrency { get; set; } = string.Empty;
        public decimal ForwardBlockingWantPerHave { get; set; }
        public int ForwardBlockingStock { get; set; }
        public string ForwardSummary { get; set; } = string.Empty;
        public decimal ReverseBlockingWantPerHave { get; set; }
        public int ReverseBlockingStock { get; set; }
        public string ReverseSummary { get; set; } = string.Empty;
        public double LiveSpreadPct { get; set; }
        public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class LiveMarketScanPair
    {
        public string WantCurrency { get; set; } = string.Empty;
        public string HaveCurrency { get; set; } = string.Empty;
    }

    public sealed class ProfitLedgerEntry
    {
        public string EntryId { get; set; } = Guid.NewGuid().ToString("N");
        public string OrderId { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty; // FlipBuy, FlipRelist, Arbitrage
        public string ItemOrPair { get; set; } = string.Empty;
        public double CostEx { get; set; }
        public double ExpectedRevenueEx { get; set; }
        public double RealizedProfitEx { get; set; }
        public int GoldSpent { get; set; }
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
        public string Notes { get; set; } = string.Empty;
    }

    public sealed class LootDropEntry
    {
        public string Name { get; set; } = string.Empty;
        public string Rarity { get; set; } = string.Empty;
        public string ItemClass { get; set; } = string.Empty;
        public double ValueEx { get; set; }
        public int StackCount { get; set; } = 1;
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    }

    public enum TeamCommandKind
    {
        Unknown = 0,
        TaxiToWaypoint,
        NextWaypoint,
        PrevWaypoint,
        SkipWaypoint,
        CancelTaxi,
        FollowNow,
        HoldPosition,
        TownSync,
        RequestPartyInvite
    }

    public sealed class TeamCommand
    {
        public string RequestId { get; set; } = string.Empty;
        public TeamCommandKind Kind { get; set; }
        public string AreaId { get; set; } = string.Empty;
        public string LeaderName { get; set; } = string.Empty;
        public string RawArgument { get; set; } = string.Empty;
        public DateTime ReceivedUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class TeamPeerState
    {
        public string Role { get; set; } = string.Empty;
        public string CharacterName { get; set; } = string.Empty;
        public int Level { get; set; }
        public string AreaId { get; set; } = string.Empty;
        public string AreaName { get; set; } = string.Empty;
        public uint AreaHash { get; set; }
        public bool IsInGame { get; set; }
        public bool IsInTownOrHideout { get; set; }
        public bool IsDead { get; set; }
        public bool BotRunning { get; set; }
        public string TaxiState { get; set; } = "Idle";
        public string TaxiRequestId { get; set; } = string.Empty;
        public string TaxiTargetAreaId { get; set; } = string.Empty;
        public string TaxiTargetAreaName { get; set; } = string.Empty;
        public bool PortalOpen { get; set; }
        public string LastError { get; set; } = string.Empty;
        public string TargetSpeedrunAreaId { get; set; } = string.Empty;
        public int PosX { get; set; }
        public int PosY { get; set; }
        public double LeaderHpPct { get; set; }
        public bool PeerOnline { get; set; } = true;
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// Local HTTP + Durable JSON Bridge (http://127.0.0.1:17889/) connecting ForbiddenRitesBot
    /// with the standalone ForbiddenRitesMarketApp desktop companion.
    /// </summary>
    public static class MarketBridgeService
    {
        public const int BridgePort = 17889;
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly object SyncLock = new object();
        private static readonly Stopwatch SnapshotSw = Stopwatch.StartNew();
        private static readonly List<MarketBuyOrder> Orders = new List<MarketBuyOrder>();
        private static readonly List<StagedUpgradeAlert> StagedUpgrades = new List<StagedUpgradeAlert>();
        private static readonly List<CurrencyArbitrageOrder> ArbitrageOrders = new List<CurrencyArbitrageOrder>();
        private static readonly List<ProfitLedgerEntry> ProfitLedger = new List<ProfitLedgerEntry>();
        private static readonly List<LootDropEntry> RecentDrops = new List<LootDropEntry>();
        private static readonly List<LiveMarketRatioQuote> LiveMarketQuotes = new List<LiveMarketRatioQuote>();
        private static bool _liveMarketScanRequested;
        private static List<LiveMarketScanPair> _liveMarketScanPairs = new List<LiveMarketScanPair>();
        private static DateTime _sessionStatsStartUtc = DateTime.UtcNow;
        private static int _lootedCount;
        private static int _currencyLootedCount;
        private static int _uniqueLootedCount;
        private static int _t15PlusWaystonesLooted;
        private static double _farmingProfitEx;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> EphemeralOrderSessIds = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        private static HttpListener _listener;
        private static volatile bool _isRunning;
        private static int _activePort = BridgePort;
        private static readonly object LifecycleLock = new object();
        private static readonly object InFlightLock = new object();
        private static readonly ManualResetEventSlim IdleEvent = new ManualResetEventSlim(true);
        private static int _inFlightRequests;
        private static LiveCharacterSnapshot _latestSnapshot = new LiveCharacterSnapshot();
        private static string _activeOrderId = string.Empty;
        private static bool _ordersLoaded;

        // Loopback Team IPC state (zero in-game chat, in-memory only)
        // All outbound HTTP runs on a background timer outside DPB2's Coroutine scheduler.
        private static readonly object TeamLock = new object();
        private static readonly ConcurrentQueue<TeamCommand> TeamCommandQueue = new ConcurrentQueue<TeamCommand>();
        private static readonly ConcurrentQueue<OutboundTeamHttpItem> OutboundTeamQueue = new ConcurrentQueue<OutboundTeamHttpItem>();
        private static readonly HttpClient TeamHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(2.0) };
        private static Timer _teamPumpTimer;
        private static int _teamPumpInFlight;
        private static TeamPeerState _localTeamState = new TeamPeerState();
        private static TeamPeerState _lastPeerHeartbeat;
        private static TeamPeerState _cachedPolledPeerState;
        private static string _teamAuthTokenOverride;

        private sealed class OutboundTeamHttpItem
        {
            public string Url { get; set; } = string.Empty;
            public string Method { get; set; } = "POST";
            public string JsonBody { get; set; } = string.Empty;
            public string AuthToken { get; set; } = string.Empty;
            public bool IsStatePoll { get; set; }
        }

        public static void EnsureTeamPumpRunning()
        {
            lock (TeamLock)
            {
                if (_teamPumpTimer != null)
                    return;
                _teamPumpTimer = new Timer(_ => _ = PumpTeamHttpAsync(), null, 500, 1000);
            }
        }

        public static void StopTeamPump()
        {
            lock (TeamLock)
            {
                _teamPumpTimer?.Dispose();
                _teamPumpTimer = null;
            }
        }

        public static void QueueOutboundTeamPost(string url, string jsonBody, string authToken)
        {
            if (string.IsNullOrWhiteSpace(url))
                return;
            EnsureTeamPumpRunning();
            OutboundTeamQueue.Enqueue(new OutboundTeamHttpItem
            {
                Url = url,
                Method = "POST",
                JsonBody = jsonBody ?? "{}",
                AuthToken = authToken ?? string.Empty
            });
        }

        public static void QueueOutboundPeerStatePoll(string url, string authToken)
        {
            if (string.IsNullOrWhiteSpace(url))
                return;
            EnsureTeamPumpRunning();
            OutboundTeamQueue.Enqueue(new OutboundTeamHttpItem
            {
                Url = url,
                Method = "GET",
                AuthToken = authToken ?? string.Empty,
                IsStatePoll = true
            });
        }

        public static TeamPeerState GetCachedPolledPeerState()
        {
            lock (TeamLock)
            {
                if (_cachedPolledPeerState == null)
                    return null;
                return JsonConvert.DeserializeObject<TeamPeerState>(JsonConvert.SerializeObject(_cachedPolledPeerState));
            }
        }

        public static void ClearCachedPolledPeerState()
        {
            lock (TeamLock)
            {
                _cachedPolledPeerState = null;
            }
        }

        private static async Task PumpTeamHttpAsync()
        {
            if (Interlocked.Exchange(ref _teamPumpInFlight, 1) == 1)
                return;

            try
            {
                while (OutboundTeamQueue.TryDequeue(out var item))
                {
                    try
                    {
                        using var req = new HttpRequestMessage(
                            item.Method == "GET" ? HttpMethod.Get : HttpMethod.Post,
                            item.Url);
                        if (!string.IsNullOrWhiteSpace(item.AuthToken))
                            req.Headers.TryAddWithoutValidation("X-Team-Token", item.AuthToken.Trim());
                        if (item.Method == "POST")
                            req.Content = new StringContent(item.JsonBody ?? "{}", Encoding.UTF8, "application/json");

                        using var resp = await TeamHttpClient.SendAsync(req).ConfigureAwait(false);
                        if (item.IsStatePoll)
                        {
                            if (resp.IsSuccessStatusCode)
                            {
                                string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                                var parsed = JsonConvert.DeserializeObject<TeamPeerState>(json);
                                if (parsed != null)
                                {
                                    parsed.PeerOnline = true;
                                    lock (TeamLock) { _cachedPolledPeerState = parsed; }
                                }
                            }
                            else
                            {
                                lock (TeamLock) { _cachedPolledPeerState = new TeamPeerState { PeerOnline = false, BotRunning = false }; }
                            }
                        }
                    }
                    catch
                    {
                        if (item.IsStatePoll)
                        {
                            lock (TeamLock) { _cachedPolledPeerState = new TeamPeerState { PeerOnline = false, BotRunning = false }; }
                        }
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _teamPumpInFlight, 0);
            }
        }

        public static bool ValidateTeamAuthToken(string headerToken, string expectedToken)
        {
            if (string.IsNullOrWhiteSpace(expectedToken))
                return true;

            return string.Equals((headerToken ?? string.Empty).Trim(), expectedToken.Trim(), StringComparison.Ordinal);
        }

        public static void SetTeamAuthTokenOverrideForTesting(string token) => _teamAuthTokenOverride = token;

        public static void ClearTeamIpcStateForTesting()
        {
            while (TeamCommandQueue.TryDequeue(out _)) { }
            while (OutboundTeamQueue.TryDequeue(out _)) { }
            lock (TeamLock)
            {
                _localTeamState = new TeamPeerState();
                _lastPeerHeartbeat = null;
                _cachedPolledPeerState = null;
                _teamAuthTokenOverride = null;
            }
        }

        public static TeamPeerState GetLocalTeamState()
        {
            lock (TeamLock)
            {
                var copy = JsonConvert.DeserializeObject<TeamPeerState>(JsonConvert.SerializeObject(_localTeamState)) ?? new TeamPeerState();
                copy.TaxiState = WaypointTaxiTask.State.ToString();
                copy.TaxiRequestId = WaypointTaxiTask.ActiveRequestId;
                copy.TaxiTargetAreaId = WaypointTaxiTask.CurrentTargetAreaId;
                copy.TaxiTargetAreaName = WaypointTaxiTask.CurrentTargetAreaName;
                copy.PortalOpen = WaypointTaxiTask.IsTaxiPortalOpen;
                copy.LastError = WaypointTaxiTask.LastTaxiError;
                return copy;
            }
        }

        public static void UpdateLocalTeamState(TeamPeerState state)
        {
            if (state == null)
                return;

            lock (TeamLock)
            {
                state.UpdatedUtc = DateTime.UtcNow;
                _localTeamState = state;
            }
        }

        public static TeamPeerState GetLastPeerHeartbeat()
        {
            lock (TeamLock)
            {
                if (_lastPeerHeartbeat == null)
                    return null;
                return JsonConvert.DeserializeObject<TeamPeerState>(JsonConvert.SerializeObject(_lastPeerHeartbeat));
            }
        }

        public static void UpdatePeerHeartbeat(TeamPeerState state)
        {
            if (state == null)
                return;

            lock (TeamLock)
            {
                state.PeerOnline = true;
                state.UpdatedUtc = DateTime.UtcNow;
                _lastPeerHeartbeat = state;
            }
        }

        public static bool EnqueueTeamCommand(TeamCommand cmd, out string reason)
        {
            if (cmd == null || cmd.Kind == TeamCommandKind.Unknown)
            {
                reason = "Missing or unknown command kind";
                return false;
            }

            if (cmd.Kind == TeamCommandKind.TaxiToWaypoint &&
                string.IsNullOrWhiteSpace(cmd.AreaId) &&
                string.IsNullOrWhiteSpace(cmd.RawArgument))
            {
                reason = "TaxiToWaypoint requires areaId or rawArgument";
                return false;
            }

            if (string.IsNullOrWhiteSpace(cmd.RequestId))
                cmd.RequestId = Guid.NewGuid().ToString("N");

            cmd.ReceivedUtc = DateTime.UtcNow;
            TeamCommandQueue.Enqueue(cmd);
            reason = "Accepted";
            return true;
        }

        public static bool TryDequeueTeamCommand(out TeamCommand cmd) => TeamCommandQueue.TryDequeue(out cmd);

        private static string GetConfiguredTeamAuthToken()
        {
            if (_teamAuthTokenOverride != null)
                return _teamAuthTokenOverride;

            try { return ForbiddenRitesSettings.Instance?.TeamAuthToken ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static string PluginDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "ForbiddenRitesBot");
        private static string SnapshotPath => Path.Combine(PluginDir, "LiveCharacterSnapshot.json");
        private static string QueuePath => Path.Combine(PluginDir, "PendingMarketBuyQueue.json");
        private static string StagedUpgradesPath => Path.Combine(PluginDir, "StagedUpgradeAlerts.json");
        private static string ArbitrageQueuePath => Path.Combine(PluginDir, "PendingArbitrageQueue.json");
        private static string ProfitLedgerPath => Path.Combine(PluginDir, "ProfitLedger.json");

        public static bool IsRunning => _isRunning;
        public static int ActivePort => _activePort;

        public static void Start() => Start(BridgePort);

        public static void Start(int port)
        {
            EnsureOrdersLoaded();
            BotLearnerService.Initialize(PluginDir);
            lock (LifecycleLock)
            {
                if (_isRunning)
                    return;

                _activePort = port > 0 ? port : BridgePort;
                try
                {
                    var listener = new HttpListener();
                    listener.Prefixes.Add($"http://127.0.0.1:{_activePort}/");
                    try
                    {
                        listener.Prefixes.Add($"http://localhost:{_activePort}/");
                        listener.Start();
                    }
                    catch (HttpListenerException)
                    {
                        // Retry with loopback IPv4 only when localhost URL ACL is unavailable
                        try { listener.Close(); } catch { }
                        listener = new HttpListener();
                        listener.Prefixes.Add($"http://127.0.0.1:{_activePort}/");
                        listener.Start();
                    }
                    _listener = listener;
                    _isRunning = true;
                    listener.BeginGetContext(OnHttpContext, listener);
                    Log.InfoFormat("[MarketBridgeService] Listening on http://127.0.0.1:{0}/ (active prefixes: {1})", _activePort, string.Join(", ", listener.Prefixes));
                }
                catch (Exception ex)
                {
                    _isRunning = false;
                    try { _listener?.Close(); } catch { }
                    _listener = null;
                    Log.WarnFormat("[MarketBridgeService] Could not start HTTP listener on port {0} (file fallback still active): {1}", _activePort, ex.Message);
                }
            }
        }

        public static void Shutdown() => Stop();

        public static void Stop()
        {
            HttpListener listenerToStop;
            lock (LifecycleLock)
            {
                _isRunning = false;
                listenerToStop = _listener;
                _listener = null;
            }

            try { BotLearnerService.FlushToDisk(); } catch { }
            try { listenerToStop?.Stop(); } catch { }
            try { listenerToStop?.Close(); } catch { }
            try { IdleEvent.Wait(TimeSpan.FromSeconds(2)); } catch { }
        }

        private static void OnHttpContext(IAsyncResult ar)
        {
            var listener = ar?.AsyncState as HttpListener ?? _listener;
            if (!_isRunning || listener == null)
                return;

            HttpListenerContext ctx = null;
            try
            {
                ctx = listener.EndGetContext(ar);
            }
            catch
            {
                return;
            }
            finally
            {
                if (_isRunning && ReferenceEquals(listener, _listener) && listener.IsListening)
                {
                    try { listener.BeginGetContext(OnHttpContext, listener); } catch { }
                }
            }

            if (ctx == null) return;

            lock (InFlightLock)
            {
                _inFlightRequests++;
                IdleEvent.Reset();
            }

            try
            {
                string path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
                if (string.IsNullOrEmpty(path)) path = "/";

                string responseJson;
                int statusCode = 200;

                if (ctx.Request.HttpMethod == "GET" && path == "/api/health")
                {
                    responseJson = JsonConvert.SerializeObject(new { ok = true, bridgePort = _activePort, utc = DateTime.UtcNow });
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/api/snapshot")
                {
                    lock (SyncLock)
                    {
                        responseJson = JsonConvert.SerializeObject(_latestSnapshot, Formatting.Indented);
                    }
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/api/orders")
                {
                    EnsureOrdersLoaded();
                    lock (SyncLock)
                    {
                        responseJson = JsonConvert.SerializeObject(Orders.OrderByDescending(o => o.CreatedAtUtc).ToList(), Formatting.Indented);
                    }
                }
                else if (ctx.Request.HttpMethod == "POST" && path == "/api/queue-buy")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    string body = reader.ReadToEnd();
                    var order = JsonConvert.DeserializeObject<MarketBuyOrder>(body);
                    string headerSessId = ctx.Request.Headers["X-Poe-SessId"];
                    if (string.IsNullOrWhiteSpace(headerSessId) && !string.IsNullOrWhiteSpace(body))
                    {
                        try
                        {
                            var rawObj = JObject.Parse(body);
                            headerSessId = rawObj.Value<string>("poeSessId") ?? rawObj.Value<string>("PoeSessId");
                        }
                        catch { }
                    }
                    bool snapInGame;
                    bool snapEternalLife;
                    lock (SyncLock)
                    {
                        snapInGame = _latestSnapshot.IsInGame;
                        snapEternalLife = _latestSnapshot.EternalLifeAllocated;
                    }
                    if (order == null || string.IsNullOrWhiteSpace(order.HideoutToken))
                    {
                        statusCode = 400;
                        responseJson = JsonConvert.SerializeObject(new { queued = false, error = "Missing hideoutToken" });
                    }
                    else if (!order.IsFlipOrder &&
                             snapInGame &&
                             !snapEternalLife &&
                             IsAtzirisDisdainItemName(order.ItemName))
                    {
                        statusCode = 400;
                        responseJson = JsonConvert.SerializeObject(new { queued = false, error = "Blocked Atziri's Disdain: Eternal Life passive is not allocated" });
                    }
                    else
                    {
                        order.OrderId = string.IsNullOrWhiteSpace(order.OrderId) ? Guid.NewGuid().ToString("N") : order.OrderId;
                        order.PoeSessId = string.Empty; // Never store POESESSID on persisted order objects
                        if (!string.IsNullOrWhiteSpace(headerSessId))
                            EphemeralOrderSessIds[order.OrderId] = headerSessId.Trim();
                        order.Status = "Pending";
                        order.StatusMessage = "Queued; waiting for bot Hideout/Town window";
                        order.CreatedAtUtc = DateTime.UtcNow;
                        order.UpdatedAtUtc = DateTime.UtcNow;

                        lock (SyncLock)
                        {
                            // Prevent duplicate pending order for same ItemId
                            if (!string.IsNullOrWhiteSpace(order.ItemId) &&
                                Orders.Any(o => o.ItemId == order.ItemId && (o.Status == "Pending" || o.Status == "Teleporting")))
                            {
                                responseJson = JsonConvert.SerializeObject(new { queued = false, error = "Item already queued" });
                            }
                            else
                            {
                                Orders.Add(order);
                                SaveOrdersLocked();
                                responseJson = JsonConvert.SerializeObject(new { queued = true, orderId = order.OrderId });
                            }
                        }
                    }
                }
                else if (ctx.Request.HttpMethod == "POST" && path == "/api/orders/clear")
                {
                    lock (SyncLock)
                    {
                        Orders.RemoveAll(o => o.Status != "Pending" && !(o.Status == "Teleporting" && string.Equals(o.OrderId, _activeOrderId, StringComparison.Ordinal)));
                        SaveOrdersLocked();
                    }
                    responseJson = JsonConvert.SerializeObject(new { cleared = true });
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/api/staged-upgrades")
                {
                    EnsureOrdersLoaded();
                    lock (SyncLock)
                    {
                        responseJson = JsonConvert.SerializeObject(StagedUpgrades.OrderByDescending(s => s.DiscoveredUtc).ToList(), Formatting.Indented);
                    }
                }
                else if (ctx.Request.HttpMethod == "POST" && path == "/api/stage-upgrades")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    string body = reader.ReadToEnd();
                    List<StagedUpgradeAlert> incoming = null;
                    bool parseError = false;
                    try { incoming = JsonConvert.DeserializeObject<List<StagedUpgradeAlert>>(body); }
                    catch (JsonException) { parseError = true; }
                    if (incoming == null)
                    {
                        try
                        {
                            var single = JsonConvert.DeserializeObject<StagedUpgradeAlert>(body);
                            if (single != null)
                            {
                                incoming = new List<StagedUpgradeAlert> { single };
                                parseError = false;
                            }
                        }
                        catch (JsonException) { parseError = true; }
                    }
                    if (parseError && incoming == null)
                    {
                        statusCode = 400;
                        responseJson = JsonConvert.SerializeObject(new { staged = 0, error = "Invalid JSON payload" });
                    }
                    else
                    {
                        int added = StageUpgradeAlerts(incoming);
                        responseJson = JsonConvert.SerializeObject(new { staged = added });
                    }
                }
                else if (ctx.Request.HttpMethod == "POST" && path == "/api/staged-upgrades/clear")
                {
                    ClearStagedUpgradeAlerts();
                    responseJson = JsonConvert.SerializeObject(new { cleared = true });
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/api/arbitrage-orders")
                {
                    EnsureOrdersLoaded();
                    lock (SyncLock)
                    {
                        responseJson = JsonConvert.SerializeObject(ArbitrageOrders.OrderByDescending(o => o.CreatedAtUtc).ToList(), Formatting.Indented);
                    }
                }
                else if (ctx.Request.HttpMethod == "POST" && path == "/api/queue-arbitrage")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    string body = reader.ReadToEnd();
                    var arbOrder = JsonConvert.DeserializeObject<CurrencyArbitrageOrder>(body);
                    if (arbOrder == null || string.IsNullOrWhiteSpace(arbOrder.WantCurrency) || string.IsNullOrWhiteSpace(arbOrder.HaveCurrency) ||
                        arbOrder.WantQuantity <= 0 || arbOrder.HaveQuantity <= 0)
                    {
                        statusCode = 400;
                        responseJson = JsonConvert.SerializeObject(new { queued = false, error = "Invalid arbitrage order (WantCurrency, HaveCurrency, WantQuantity, HaveQuantity required)" });
                    }
                    else
                    {
                        arbOrder.OrderId = string.IsNullOrWhiteSpace(arbOrder.OrderId) ? Guid.NewGuid().ToString("N") : arbOrder.OrderId;
                        arbOrder.Status = "Pending";
                        arbOrder.StatusMessage = "Queued for Faustus CurrencyExchangeUi";
                        arbOrder.CreatedAtUtc = DateTime.UtcNow;
                        arbOrder.UpdatedAtUtc = DateTime.UtcNow;

                        lock (SyncLock)
                        {
                            bool duplicate = ArbitrageOrders.Any(o =>
                                (o.Status == "Pending" || o.Status == "Executing") &&
                                string.Equals(o.WantCurrency, arbOrder.WantCurrency, StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(o.HaveCurrency, arbOrder.HaveCurrency, StringComparison.OrdinalIgnoreCase) &&
                                o.WantQuantity == arbOrder.WantQuantity &&
                                o.HaveQuantity == arbOrder.HaveQuantity);

                            if (duplicate)
                            {
                                responseJson = JsonConvert.SerializeObject(new { queued = false, error = "Identical arbitrage order already queued" });
                            }
                            else
                            {
                                ArbitrageOrders.Add(arbOrder);
                                SaveArbitrageOrdersLocked();
                                responseJson = JsonConvert.SerializeObject(new { queued = true, orderId = arbOrder.OrderId });
                            }
                        }
                    }
                }
                else if (ctx.Request.HttpMethod == "POST" && path == "/api/arbitrage-orders/clear")
                {
                    lock (SyncLock)
                    {
                        ArbitrageOrders.RemoveAll(o => o.Status != "Pending" && o.Status != "Executing");
                        SaveArbitrageOrdersLocked();
                    }
                    responseJson = JsonConvert.SerializeObject(new { cleared = true });
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/api/live-market-ratios")
                {
                    lock (SyncLock)
                    {
                        responseJson = JsonConvert.SerializeObject(new
                        {
                            scanPending = _liveMarketScanRequested,
                            quotes = LiveMarketQuotes.ToList()
                        }, Formatting.Indented);
                    }
                }
                else if (ctx.Request.HttpMethod == "POST" && path == "/api/scan-market-ratios")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    string body = reader.ReadToEnd();
                    List<LiveMarketScanPair> customPairs = null;
                    bool parseError = false;
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        try { customPairs = JsonConvert.DeserializeObject<List<LiveMarketScanPair>>(body); }
                        catch (JsonException) { parseError = true; }
                    }
                    if (parseError)
                    {
                        statusCode = 400;
                        responseJson = JsonConvert.SerializeObject(new { queued = false, error = "Invalid JSON payload" });
                    }
                    else
                    {
                        RequestLiveMarketScan(customPairs);
                        responseJson = JsonConvert.SerializeObject(new { queued = true, customPairCount = customPairs?.Count ?? 0 });
                    }
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/api/profit-ledger")
                {
                    EnsureOrdersLoaded();
                    lock (SyncLock)
                    {
                        var ordered = ProfitLedger.OrderByDescending(e => e.TimestampUtc).ToList();
                        responseJson = JsonConvert.SerializeObject(new
                        {
                            totalRealizedProfitEx = Math.Round(ordered.Sum(e => e.RealizedProfitEx), 2),
                            totalExpectedProfitEx = Math.Round(ordered.Sum(e => e.ExpectedRevenueEx - e.CostEx), 2),
                            totalGoldSpent = ordered.Sum(e => e.GoldSpent),
                            entryCount = ordered.Count,
                            entries = ordered
                        }, Formatting.Indented);
                    }
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/api/session-stats")
                {
                    EnsureOrdersLoaded();
                    var dps = DpsTracker.GetSnapshot();
                    lock (SyncLock)
                    {
                        responseJson = JsonConvert.SerializeObject(new
                        {
                            sessionStartUtc = _sessionStatsStartUtc,
                            lootedCount = _lootedCount,
                            currencyLootedCount = _currencyLootedCount,
                            uniqueLootedCount = _uniqueLootedCount,
                            t15PlusWaystonesLooted = _t15PlusWaystonesLooted,
                            farmingProfitEx = Math.Round(_farmingProfitEx, 2),
                            marketRealizedProfitEx = Math.Round(ProfitLedger.Sum(e => e.RealizedProfitEx), 2),
                            marketExpectedProfitEx = Math.Round(ProfitLedger.Sum(e => e.ExpectedRevenueEx - e.CostEx), 2),
                            marketTradeCount = ProfitLedger.Count,
                            recentDrops = RecentDrops.ToList(),
                            totalDamageDealt = dps.TotalDamageDealt,
                            generalCombatSeconds = Math.Round(dps.GeneralCombatSeconds, 1),
                            generalAverageDps = Math.Round(dps.GeneralAverageDps, 1),
                            bossDamageDealt = dps.BossDamageDealt,
                            bossCombatSeconds = Math.Round(dps.BossCombatSeconds, 1),
                            bossAverageDps = Math.Round(dps.BossAverageDps, 1),
                            craftingTelemetry = Poe2AutoCraftingEngine.GetTelemetrySnapshot()
                        });
                    }
                }
                else if (ctx.Request.HttpMethod == "POST" && path == "/api/session-stats/reset")
                {
                    ResetSessionStats();
                    responseJson = JsonConvert.SerializeObject(new { reset = true });
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/api/learner-stats")
                {
                    BotLearnerService.FlushToDisk();
                    responseJson = JsonConvert.SerializeObject(BotLearnerService.GetDiagnosticsSnapshot(), Formatting.Indented);
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/radar/static")
                {
                    responseJson = ZoneMapSnapshotService.GetStaticJson();
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/radar/live")
                {
                    responseJson = ZoneMapSnapshotService.GetLiveJson();
                }
                else if (path.StartsWith("/api/team/", StringComparison.OrdinalIgnoreCase))
                {
                    string expectedToken = GetConfiguredTeamAuthToken();
                    string headerToken = ctx.Request.Headers["X-Team-Token"];
                    if (!ValidateTeamAuthToken(headerToken, expectedToken))
                    {
                        statusCode = 401;
                        responseJson = JsonConvert.SerializeObject(new { error = "Unauthorized team token" });
                    }
                    else if (ctx.Request.HttpMethod == "GET" && path == "/api/team/state")
                    {
                        responseJson = JsonConvert.SerializeObject(GetLocalTeamState(), Formatting.Indented);
                    }
                    else if (ctx.Request.HttpMethod == "POST" && path == "/api/team/command")
                    {
                        using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                        string body = reader.ReadToEnd();
                        TeamCommand cmd = null;
                        try { cmd = JsonConvert.DeserializeObject<TeamCommand>(body); }
                        catch (JsonException) { cmd = null; }

                        if (cmd == null)
                        {
                            statusCode = 400;
                            responseJson = JsonConvert.SerializeObject(new { accepted = false, requestId = string.Empty, reason = "Invalid JSON payload" });
                        }
                        else if (!EnqueueTeamCommand(cmd, out string reason))
                        {
                            statusCode = 400;
                            responseJson = JsonConvert.SerializeObject(new { accepted = false, requestId = cmd.RequestId ?? string.Empty, reason });
                        }
                        else
                        {
                            responseJson = JsonConvert.SerializeObject(new { accepted = true, requestId = cmd.RequestId, reason });
                        }
                    }
                    else if (ctx.Request.HttpMethod == "POST" && path == "/api/team/heartbeat")
                    {
                        using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                        string body = reader.ReadToEnd();
                        TeamPeerState hb = null;
                        try { hb = JsonConvert.DeserializeObject<TeamPeerState>(body); }
                        catch (JsonException) { hb = null; }

                        if (hb == null)
                        {
                            statusCode = 400;
                            responseJson = JsonConvert.SerializeObject(new { accepted = false, error = "Invalid JSON payload" });
                        }
                        else
                        {
                            UpdatePeerHeartbeat(hb);
                            responseJson = JsonConvert.SerializeObject(new { accepted = true, updatedUtc = hb.UpdatedUtc });
                        }
                    }
                    else
                    {
                        statusCode = 404;
                        responseJson = JsonConvert.SerializeObject(new { error = "Team endpoint not found" });
                    }
                }
                else
                {
                    statusCode = 404;
                    responseJson = JsonConvert.SerializeObject(new { error = "Not found" });
                }

                byte[] buf = Encoding.UTF8.GetBytes(responseJson);
                ctx.Response.StatusCode = statusCode;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = buf.Length;
                ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                ctx.Response.Close();
            }
            catch (Exception ex)
            {
                try
                {
                    ctx.Response.StatusCode = 500;
                    byte[] buf = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { error = ex.Message }));
                    ctx.Response.OutputStream.Write(buf, 0, buf.Length);
                    ctx.Response.Close();
                }
                catch { }
            }
            finally
            {
                lock (InFlightLock)
                {
                    _inFlightRequests = Math.Max(0, _inFlightRequests - 1);
                    if (_inFlightRequests == 0)
                        IdleEvent.Set();
                }
            }
        }

        private static string TryGetItemClass(Item item)
        {
            if (item == null || !item.IsValid)
                return null;
            try
            {
                return item.Class;
            }
            catch (NullReferenceException)
            {
                return null;
            }
            catch (InvalidDataException)
            {
                return null;
            }
            catch
            {
                return null;
            }
        }

        public static void RefreshSnapshotTick(ForbiddenRitesSettings settings, bool force = false)
        {
            if (!force && SnapshotSw.ElapsedMilliseconds < 3000)
                return;

            SnapshotSw.Restart();

            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                    return;

                var bankroll = Poe2MarketAndMerchantEngine.AuditBankroll(settings);
                var area = LokiPoe.CurrentWorldArea;
                bool isTownOrHideout = area != null && (area.IsTown || area.IsHideoutArea);
                int charLevel = Math.Max(1, LokiPoe.Me.Level);

                int totalStr = 10, totalDex = 10, totalInt = 10;
                try
                {
                    var pComp = LokiPoe.Me.Components?.PlayerComponent;
                    if (pComp != null)
                    {
                        totalStr = Math.Max(1, pComp.Strength);
                        totalDex = Math.Max(1, pComp.Dexterity);
                        totalInt = Math.Max(1, pComp.Intelligence);
                    }
                }
                catch { }

                int spTotal = 0, spReserved = 0, spFree = 0;
                try
                {
                    var sp = LokiPoe.Me.Spirit;
                    spTotal = sp.Total;
                    spReserved = sp.Reserved;
                    spFree = Math.Max(0, sp.Total - sp.Reserved);
                }
                catch { }

                var activeProfile = Poe2BuildProfileEngine.GetActiveProfile(settings);
                var activeStage = Poe2BuildProfileEngine.GetActiveStage(settings);
                var mainHandEquipped = LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryMainHand?.Inventory?.Items?.FirstOrDefault();
                var offHandEquipped = LokiPoe.InGameState.InventoryUi.InventoryControl_PrimaryOffHand?.Inventory?.Items?.FirstOrDefault();

                string mainHandClass = TryGetItemClass(mainHandEquipped);
                string offHandClass = TryGetItemClass(offHandEquipped);

                string mainHandTradeCategory = Poe2BuildProfileEngine.ResolveSlotTradeCategory(
                    "PrimaryMainHand", mainHandClass, activeProfile, activeStage);
                string offHandTradeCategory = Poe2BuildProfileEngine.ResolveSlotTradeCategory(
                    "PrimaryOffHand", offHandClass, activeProfile, activeStage);

                bool isGiantsBlood = false;
                try { isGiantsBlood = Poe2LootTriageEngine.IsGiantsBloodAllocated(); } catch { }

                var slotsToInspect = new (string SlotName, string TradeCategory, Item Equipped)[]
                {
                    ("PrimaryMainHand", mainHandTradeCategory, mainHandEquipped),
                    ("PrimaryOffHand", offHandTradeCategory, offHandEquipped),
                    ("Boots", Poe2BuildProfileEngine.ResolveSlotTradeCategory("Boots", null, activeProfile, activeStage), LokiPoe.InGameState.InventoryUi.InventoryControl_Boots?.Inventory?.Items?.FirstOrDefault()),
                    ("Chest", Poe2BuildProfileEngine.ResolveSlotTradeCategory("Chest", null, activeProfile, activeStage), LokiPoe.InGameState.InventoryUi.InventoryControl_Chest?.Inventory?.Items?.FirstOrDefault()),
                    ("Head", Poe2BuildProfileEngine.ResolveSlotTradeCategory("Head", null, activeProfile, activeStage), LokiPoe.InGameState.InventoryUi.InventoryControl_Head?.Inventory?.Items?.FirstOrDefault()),
                    ("Gloves", Poe2BuildProfileEngine.ResolveSlotTradeCategory("Gloves", null, activeProfile, activeStage), LokiPoe.InGameState.InventoryUi.InventoryControl_Gloves?.Inventory?.Items?.FirstOrDefault()),
                    ("Neck", Poe2BuildProfileEngine.ResolveSlotTradeCategory("Neck", null, activeProfile, activeStage), LokiPoe.InGameState.InventoryUi.InventoryControl_Neck?.Inventory?.Items?.FirstOrDefault()),
                    ("Belt", Poe2BuildProfileEngine.ResolveSlotTradeCategory("Belt", null, activeProfile, activeStage), LokiPoe.InGameState.InventoryUi.InventoryControl_Belt?.Inventory?.Items?.FirstOrDefault()),
                    ("LeftRing", Poe2BuildProfileEngine.ResolveSlotTradeCategory("LeftRing", null, activeProfile, activeStage), LokiPoe.InGameState.InventoryUi.InventoryControl_LeftRing?.Inventory?.Items?.FirstOrDefault()),
                    ("RightRing", Poe2BuildProfileEngine.ResolveSlotTradeCategory("RightRing", null, activeProfile, activeStage), LokiPoe.InGameState.InventoryUi.InventoryControl_RightRing?.Inventory?.Items?.FirstOrDefault())
                };

                var slotSnapshots = new List<EquippedSlotSnapshot>();
                foreach (var s in slotsToInspect)
                {
                    if (string.IsNullOrWhiteSpace(s.TradeCategory))
                        continue;

                    var eq = s.Equipped;
                    double eqScore = eq != null && eq.IsValid ? Poe2LootTriageEngine.ComputeWitchWeightedScore(eq) : 0.0;
                    int eqStr = Poe2LootTriageEngine.GetStatSumMatching(eq, "Strength");
                    int eqDex = Poe2LootTriageEngine.GetStatSumMatching(eq, "Dexterity");
                    int eqInt = Poe2LootTriageEngine.GetStatSumMatching(eq, "Intelligence");
                    int eqSpirit = eq != null && eq.IsValid ? Poe2LootTriageEngine.GetItemSpiritContribution(eq) : 0;
                    var eqEleRes = eq != null && eq.IsValid ? Poe2LootTriageEngine.GetItemElementalResistances(eq) : (Fire: 0, Cold: 0, Lightning: 0);
                    int eqResist = Math.Max(
                        Poe2LootTriageEngine.GetStatSumMatching(eq, "Resistance"),
                        eqEleRes.Fire + eqEleRes.Cold + eqEleRes.Lightning);

                    int rawMaxStr = Math.Max(0, totalStr - eqStr);
                    int rawMaxDex = Math.Max(0, totalDex - eqDex);
                    int rawMaxInt = Math.Max(0, totalInt - eqInt);
                    bool applyGiantsBlood = isGiantsBlood && Poe2BuildProfileEngine.IsMartialWeaponCategory(s.TradeCategory);
                    int maxUsableStr = applyGiantsBlood ? rawMaxStr / 3 : rawMaxStr;
                    int maxUsableDex = applyGiantsBlood ? rawMaxDex / 3 : rawMaxDex;
                    int maxUsableInt = applyGiantsBlood ? rawMaxInt / 3 : rawMaxInt;

                    var statLines = new List<string>();
                    if (eq != null && eq.IsValid && eq.Stats != null)
                    {
                        foreach (var kvp in eq.Stats.Take(16))
                            statLines.Add($"{kvp.Key}: {kvp.Value}");
                    }

                    slotSnapshots.Add(new EquippedSlotSnapshot
                    {
                        SlotName = s.SlotName,
                        TradeCategory = s.TradeCategory,
                        EquippedItemName = eq?.FullName ?? eq?.Name ?? "(Empty)",
                        BaseType = eq?.Name ?? string.Empty,
                        ItemLevel = eq?.ItemLevel ?? 0,
                        RequiredLevel = eq?.RequiredLevel ?? 0,
                        EquippedScore = Math.Round(eqScore, 1),
                        GrantedStr = eqStr,
                        GrantedDex = eqDex,
                        GrantedInt = eqInt,
                        GrantedSpirit = eqSpirit,
                        GrantedTotalResist = eqResist,
                        GrantedFireRes = eqEleRes.Fire,
                        GrantedColdRes = eqEleRes.Cold,
                        GrantedLightningRes = eqEleRes.Lightning,
                        MaxUsableStr = maxUsableStr,
                        MaxUsableDex = maxUsableDex,
                        MaxUsableInt = maxUsableInt,
                        RequiredMinSpirit = Math.Max(0, eqSpirit - spFree),
                        RequiredMinTotalResist = charLevel >= 20 && eqResist > 15 ? eqResist - 10 : 0,
                        StatLines = statLines
                    });
                }

                var totalEleRes = Poe2LootTriageEngine.GetTotalEquippedElementalResistances();
                int zonePenalty = Poe2LootTriageEngine.GetCombatZoneResistancePenalty(charLevel);
                int effectiveGoldFloor = charLevel < 60 ? Math.Min(settings.MinGoldReserveFloor, 2000) : settings.MinGoldReserveFloor;

                bool eternalLifeAllocated = false;
                try { eternalLifeAllocated = AutoAllocatePassivesTask.IsEternalLifeAllocated(); } catch { }

                bool ciAllocated = false;
                try
                {
                    ciAllocated = LokiPoe.Me != null && LokiPoe.Me.MaxHealth == 1 && LokiPoe.Me.EnergyShieldMax > 100;
                    if (!ciAllocated)
                    {
                        var graph = LokiPoe.InstanceInfo.PassiveSkillGraph;
                        var allocIds = AutoAllocatePassivesTask.SafeGetPassiveSkillIds();
                        if (graph != null && allocIds != null)
                        {
                            foreach (int id in allocIds)
                            {
                                if (graph.TryGetValue((ushort)id, out var node) && node != null &&
                                    string.Equals(node.Name, "Chaos Inoculation", StringComparison.OrdinalIgnoreCase))
                                {
                                    ciAllocated = true;
                                    break;
                                }
                            }
                        }
                    }
                }
                catch { }

                var activeSlotMinGates = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
                if (activeStage?.SlotMinGates != null)
                {
                    foreach (var kvp in activeStage.SlotMinGates)
                    {
                        if (string.IsNullOrWhiteSpace(kvp.Key) || kvp.Value == null) continue;
                        activeSlotMinGates[kvp.Key] = new Dictionary<string, double>(kvp.Value, StringComparer.OrdinalIgnoreCase);
                    }
                }

                var snap = new LiveCharacterSnapshot
                {
                    GeneratedAtUtc = DateTime.UtcNow,
                    CharacterName = LokiPoe.Me.Name ?? string.Empty,
                    League = settings.ActiveTrade2League,
                    Level = charLevel,
                    AreaName = area?.Name ?? string.Empty,
                    IsInGame = true,
                    IsInTownOrHideout = isTownOrHideout,
                    IsInSellerHideout = LokiPoe.InGameState.IsLeaveHideoutButtonShowing,
                    Strength = totalStr,
                    Dexterity = totalDex,
                    Intelligence = totalInt,
                    SpiritTotal = spTotal,
                    SpiritReserved = spReserved,
                    SpiritFree = spFree,
                    TotalFireRes = totalEleRes.Fire,
                    TotalColdRes = totalEleRes.Cold,
                    TotalLightningRes = totalEleRes.Lightning,
                    CombatZoneResPenalty = zonePenalty,
                    EffectiveGoldReserveFloor = effectiveGoldFloor,
                    ActiveBuildProfile = activeProfile?.ProfileName ?? string.Empty,
                    ActiveBuildStage = activeStage?.StageName ?? string.Empty,
                    PreferredArmourDefense = activeStage?.PreferredArmourDefense ?? string.Empty,
                    EternalLifeAllocated = eternalLifeAllocated,
                    ChaosInoculationAllocated = ciAllocated,
                    ActiveSlotMinGates = activeSlotMinGates,
                    TargetUniques = activeStage?.TargetUniques?.ToList() ?? new List<string>(),
                    ActiveStatWeights = activeStage?.StatWeights != null
                        ? new Dictionary<string, double>(activeStage.StatWeights, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase),
                    Bankroll = bankroll,
                    CraftingTelemetry = Poe2AutoCraftingEngine.GetTelemetrySnapshot(),
                    EquippedSlots = slotSnapshots.OrderBy(x => x.EquippedScore).ToList()
                };

                lock (SyncLock)
                {
                    _latestSnapshot = snap;
                    Directory.CreateDirectory(PluginDir);
                    File.WriteAllText(SnapshotPath, JsonConvert.SerializeObject(snap, Formatting.Indented));
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[MarketBridgeService] RefreshSnapshotTick error: {0}", ex.Message);
            }
        }

        public static async Task<bool> ProcessNextPendingBuyOrderAsync(ForbiddenRitesSettings settings)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (LokiPoe.InGameState.IsLeaveHideoutButtonShowing)
                return false;

            EnsureOrdersLoaded();

            int playerGold = 0;
            try { playerGold = (int)Math.Min((uint)int.MaxValue, LokiPoe.InstanceInfo.PlayerGolds); } catch { }
            var bankroll = Poe2MarketAndMerchantEngine.AuditBankroll(settings);
            bool eternalLifeAllocated = false;
            try { eternalLifeAllocated = AutoAllocatePassivesTask.IsEternalLifeAllocated(); } catch { }

            MarketBuyOrder nextOrder = null;
            lock (SyncLock)
            {
                nextOrder = Orders.FirstOrDefault(o => o.Status == "Pending");
                if (nextOrder == null)
                    return false;

                int maxExCap = bankroll.MaxSingleItemExaltBudget > 0
                    ? Math.Min(settings.MaxSingleItemExaltHardCap, bankroll.MaxSingleItemExaltBudget)
                    : settings.MaxSingleItemExaltHardCap;
                double maxDivCap = nextOrder.MaxDivineBudget;
                if (!ValidateBuyOrderSafety(
                        nextOrder,
                        bankroll,
                        playerGold,
                        settings.MinGoldReserveFloor,
                        maxExCap,
                        maxDivCap,
                        eternalLifeAllocated,
                        out string rejectReason))
                {
                    nextOrder.Status = "Rejected";
                    nextOrder.StatusMessage = rejectReason;
                    nextOrder.UpdatedAtUtc = DateTime.UtcNow;
                    SaveOrdersLocked();
                    return false;
                }

                nextOrder.Status = "Teleporting";
                nextOrder.StatusMessage = "Dispatching /api/trade2/whisper hideout_token...";
                nextOrder.UpdatedAtUtc = DateTime.UtcNow;
                _activeOrderId = nextOrder.OrderId;
                SaveOrdersLocked();
            }

            EphemeralOrderSessIds.TryRemove(nextOrder.OrderId, out string ephemeralSessId);
            string sessId = !string.IsNullOrWhiteSpace(ephemeralSessId)
                ? ephemeralSessId
                : (!string.IsNullOrWhiteSpace(nextOrder.PoeSessId) ? nextOrder.PoeSessId : settings.Trade2PoeSessId);
            if (string.IsNullOrWhiteSpace(sessId))
            {
                UpdateOrderStatus(nextOrder.OrderId, "Failed", "No POESESSID synced from Trade2 Browser or Settings.");
                _activeOrderId = string.Empty;
                return false;
            }

            bool teleported = await Poe2MarketAndMerchantEngine.TriggerInstantBuyoutHideoutTeleportAsync(nextOrder.HideoutToken, settings, sessId);
            if (!teleported)
            {
                UpdateOrderStatus(nextOrder.OrderId, "Failed", "Trade2 /whisper hideout_token request failed or throttled.");
                _activeOrderId = string.Empty;
                return false;
            }

            // Wait up to 8s for the game client to zone into the seller's Hideout and open Ange's NPCBuyWindowUi
            var waitSw = Stopwatch.StartNew();
            while (waitSw.ElapsedMilliseconds < 8000)
            {
                if (LokiPoe.InGameState.IsLeaveHideoutButtonShowing && LokiPoe.InGameState.NPCBuyWindowUi.IsOpened)
                {
                    UpdateOrderStatus(nextOrder.OrderId, "Purchasing", "In seller hideout; verifying HighlightedItems...");
                    return true; // TownVendorAndStashTask will immediately invoke HandleSellerHideoutInstantBuyoutAsync on next tick
                }
                await Coroutine.Sleep(250);
            }

            UpdateOrderStatus(nextOrder.OrderId, "Failed", "Timed out waiting for seller hideout / NPCBuyWindowUi.");
            _activeOrderId = string.Empty;
            return false;
        }

        public static MarketBuyOrder GetActiveBuyOrder()
        {
            if (string.IsNullOrWhiteSpace(_activeOrderId))
                return null;

            lock (SyncLock)
            {
                return Orders.FirstOrDefault(o => o.OrderId == _activeOrderId);
            }
        }

        public static CurrencyArbitrageOrder GetNextPendingArbitrageOrder()
        {
            EnsureOrdersLoaded();
            lock (SyncLock)
            {
                return ArbitrageOrders.FirstOrDefault(o => o.Status == "Pending");
            }
        }

        public static void UpdateArbitrageOrderStatus(string orderId, string status, string message)
        {
            if (string.IsNullOrWhiteSpace(orderId))
                return;

            lock (SyncLock)
            {
                var ord = ArbitrageOrders.FirstOrDefault(o => o.OrderId == orderId);
                if (ord != null)
                {
                    ord.Status = status;
                    ord.StatusMessage = message;
                    ord.UpdatedAtUtc = DateTime.UtcNow;
                    SaveArbitrageOrdersLocked();
                }
            }
        }

        public static void RecordProfitLedgerEntry(ProfitLedgerEntry entry)
        {
            if (entry == null)
                return;

            EnsureOrdersLoaded();
            lock (SyncLock)
            {
                ProfitLedger.Add(entry);
                SaveProfitLedgerLocked();
            }
        }

        public static void RecordLootedItem(string name, string rarity, string itemClass, double estimatedEx, int stackCount = 1)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            lock (SyncLock)
            {
                _lootedCount++;
                bool isCurrency = string.Equals(itemClass, "StackableCurrency", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(rarity, "Currency", StringComparison.OrdinalIgnoreCase);
                bool isUnique = string.Equals(rarity, "Unique", StringComparison.OrdinalIgnoreCase);

                if (isCurrency) _currencyLootedCount++;
                if (isUnique) _uniqueLootedCount++;

                double totalEx = Math.Max(0, estimatedEx);
                _farmingProfitEx += totalEx;

                if (string.Equals(itemClass, "Waystone", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Waystone", StringComparison.OrdinalIgnoreCase))
                {
                    if (name.Contains("Tier 15", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Tier 16", StringComparison.OrdinalIgnoreCase))
                    {
                        _t15PlusWaystonesLooted += Math.Max(1, stackCount);
                    }
                }

                if (isUnique || totalEx >= 0.25)
                {
                    RecentDrops.Insert(0, new LootDropEntry
                    {
                        Name = name,
                        Rarity = rarity ?? string.Empty,
                        ItemClass = itemClass ?? string.Empty,
                        ValueEx = Math.Round(totalEx, 2),
                        StackCount = Math.Max(1, stackCount),
                        TimestampUtc = DateTime.UtcNow
                    });
                    if (RecentDrops.Count > 12)
                        RecentDrops.RemoveRange(12, RecentDrops.Count - 12);
                }
            }
        }

        public static void ResetSessionStats()
        {
            lock (SyncLock)
            {
                _sessionStatsStartUtc = DateTime.UtcNow;
                _lootedCount = 0;
                _currencyLootedCount = 0;
                _uniqueLootedCount = 0;
                _t15PlusWaystonesLooted = 0;
                _farmingProfitEx = 0;
                RecentDrops.Clear();
            }
        }

        public static double GetFarmingProfitExSnapshot()
        {
            lock (SyncLock)
            {
                return _farmingProfitEx;
            }
        }

        public static int GetT15PlusWaystonesLootedSnapshot()
        {
            lock (SyncLock)
            {
                return _t15PlusWaystonesLooted;
            }
        }

        public static void MarkActiveOrderOutcome(string status, string message)
        {
            if (string.IsNullOrWhiteSpace(_activeOrderId))
                return;

            UpdateOrderStatus(_activeOrderId, status, message);
            _activeOrderId = string.Empty;
        }

        public static void RequestLiveMarketScan(List<LiveMarketScanPair> pairs = null)
        {
            lock (SyncLock)
            {
                _liveMarketScanRequested = true;
                _liveMarketScanPairs = pairs != null ? new List<LiveMarketScanPair>(pairs) : new List<LiveMarketScanPair>();
            }
        }

        public static bool TryConsumeLiveMarketScanRequest(out List<LiveMarketScanPair> pairs)
        {
            lock (SyncLock)
            {
                if (!_liveMarketScanRequested)
                {
                    pairs = null;
                    return false;
                }
                _liveMarketScanRequested = false;
                pairs = new List<LiveMarketScanPair>(_liveMarketScanPairs);
                return true;
            }
        }

        public static void SetLiveMarketQuotes(IEnumerable<LiveMarketRatioQuote> quotes)
        {
            lock (SyncLock)
            {
                LiveMarketQuotes.Clear();
                if (quotes != null)
                    LiveMarketQuotes.AddRange(quotes);
            }
        }

        public static void UpdateOrderStatus(string orderId, string status, string message)
        {
            lock (SyncLock)
            {
                var ord = Orders.FirstOrDefault(o => o.OrderId == orderId);
                if (ord != null)
                {
                    ord.Status = status;
                    ord.StatusMessage = message;
                    ord.UpdatedAtUtc = DateTime.UtcNow;
                    SaveOrdersLocked();
                }
            }
        }

        public static bool IsAtzirisDisdainItemName(string itemName)
        {
            if (string.IsNullOrWhiteSpace(itemName))
                return false;
            return itemName.Contains("Atziri's Disdain", StringComparison.OrdinalIgnoreCase) ||
                   itemName.Contains("Atziris Disdain", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ValidateBuyOrderSafety(
            MarketBuyOrder order,
            StashBankrollSnapshot bankroll,
            int playerGold,
            int goldReserveFloor,
            int maxExaltCap,
            double maxDivineCap,
            bool eternalLifeAllocated,
            out string rejectReason)
        {
            rejectReason = string.Empty;
            if (order == null || string.IsNullOrWhiteSpace(order.HideoutToken))
            {
                rejectReason = "Missing order or hideout_token";
                return false;
            }

            if (order.GoldFee > 0 && playerGold - order.GoldFee < goldReserveFloor)
            {
                rejectReason = $"Gold ({playerGold}) - Fee ({order.GoldFee}) < Reserve ({goldReserveFloor})";
                return false;
            }

            if (!HasEnoughCurrency(bankroll, order.PriceAmount, order.PriceCurrency, out int ownedAmt))
            {
                rejectReason = $"Insufficient {order.PriceCurrency}: need {order.PriceAmount:0.##}, have {ownedAmt}";
                return false;
            }

            if (!order.IsFlipOrder)
            {
                if (!eternalLifeAllocated && IsAtzirisDisdainItemName(order.ItemName))
                {
                    rejectReason = "Blocked Atziri's Disdain: Eternal Life passive is not allocated";
                    return false;
                }

                bool isDivine = (order.PriceCurrency ?? string.Empty).Contains("divine", StringComparison.OrdinalIgnoreCase);
                double effectiveDivCap = order.MaxDivineBudget >= 0 ? order.MaxDivineBudget : maxDivineCap;
                if (isDivine)
                {
                    if (effectiveDivCap >= 0)
                    {
                        if (order.PriceAmount > effectiveDivCap)
                        {
                            rejectReason = $"Price {order.PriceAmount:0.##} Div exceeds MaxDiv {effectiveDivCap:0.##}.";
                            return false;
                        }
                    }
                    else
                    {
                        double effExCap = order.MaxExaltBudget > 0
                            ? (maxExaltCap > 0 ? Math.Min(maxExaltCap, order.MaxExaltBudget) : order.MaxExaltBudget)
                            : maxExaltCap;
                        if (effExCap > 0 && order.NormalizedPriceEx > effExCap)
                        {
                            rejectReason = $"Price {order.NormalizedPriceEx:0.##} Ex exceeds MaxEx ({effExCap:0.##})";
                            return false;
                        }
                    }
                }
                else if (effectiveDivCap > 0 && order.MaxExaltBudget <= 0 && maxExaltCap <= 0)
                {
                    double liveDivRate = Poe2AutoCraftingEngine.GetCurrencyExaltRate("Divine Orb", 380.0);
                    double maxExEquiv = effectiveDivCap * liveDivRate;
                    if (order.NormalizedPriceEx > maxExEquiv)
                    {
                        rejectReason = $"Price {order.NormalizedPriceEx:0.##} Ex exceeds MaxDivEquiv ({maxExEquiv:0.##} Ex)";
                        return false;
                    }
                }
                else
                {
                    double effExCap = order.MaxExaltBudget > 0
                        ? (maxExaltCap > 0 ? Math.Min(maxExaltCap, order.MaxExaltBudget) : order.MaxExaltBudget)
                        : maxExaltCap;
                    if (effExCap > 0 && order.NormalizedPriceEx > effExCap)
                    {
                        rejectReason = $"Price {order.NormalizedPriceEx:0.##} Ex exceeds MaxEx ({effExCap:0.##})";
                        return false;
                    }
                }
            }

            return true;
        }

        public static List<StagedUpgradeAlert> GetStagedUpgradeAlerts()
        {
            EnsureOrdersLoaded();
            lock (SyncLock)
            {
                return StagedUpgrades.OrderByDescending(s => s.DiscoveredUtc).ToList();
            }
        }

        public static int StageUpgradeAlerts(IEnumerable<StagedUpgradeAlert> alerts)
        {
            if (alerts == null)
                return 0;

            EnsureOrdersLoaded();
            int added = 0;
            lock (SyncLock)
            {
                var seenIds = new HashSet<string>(
                    StagedUpgrades.Select(s => s.ItemId).Where(id => !string.IsNullOrWhiteSpace(id)),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var alert in alerts)
                {
                    if (alert == null) continue;
                    if (!string.IsNullOrWhiteSpace(alert.ItemId) && !seenIds.Add(alert.ItemId))
                        continue;

                    alert.AlertId = string.IsNullOrWhiteSpace(alert.AlertId) ? Guid.NewGuid().ToString("N") : alert.AlertId;
                    alert.Status = string.IsNullOrWhiteSpace(alert.Status) ? "Staged" : alert.Status;
                    StagedUpgrades.Insert(0, alert);
                    added++;
                }

                while (StagedUpgrades.Count > 100)
                    StagedUpgrades.RemoveAt(StagedUpgrades.Count - 1);

                if (added > 0)
                    SaveStagedUpgradesLocked();
            }
            return added;
        }

        public static void ClearStagedUpgradeAlerts()
        {
            EnsureOrdersLoaded();
            lock (SyncLock)
            {
                StagedUpgrades.Clear();
                SaveStagedUpgradesLocked();
            }
        }

        private static bool HasEnoughCurrency(StashBankrollSnapshot b, double requiredAmount, string currency, out int owned)
        {
            owned = 0;
            if (b == null || requiredAmount <= 0) return true;
            string c = (currency ?? string.Empty).Trim().ToLowerInvariant();

            if (c.Contains("exalt")) owned = b.ExaltedOrbs;
            else if (c.Contains("divine")) owned = b.DivineOrbs;
            else if (c.Contains("chaos")) owned = b.ChaosOrbs;
            else if (c.Contains("regal")) owned = b.RegalOrbs;
            else if (c.Contains("alch")) owned = b.AlchemyOrbs;
            else if (c.Contains("annul")) owned = b.AnnulmentOrbs;
            else if (c.Contains("transmute")) owned = b.TransmutationOrbs;
            else if (c.Contains("aug")) owned = b.AugmentationOrbs;
            else if (c.Contains("vaal")) owned = b.VaalOrbs;
            else return true; // Unknown currency: let Ange NPCBuyWindowUi.GetItemCost verify in hideout

            return !b.StashScanned || owned >= Math.Ceiling(requiredAmount);
        }

        private static void EnsureOrdersLoaded()
        {
            if (_ordersLoaded)
                return;

            lock (SyncLock)
            {
                if (_ordersLoaded) return;
                _ordersLoaded = true;
                try
                {
                    if (File.Exists(QueuePath))
                    {
                        var loaded = JsonConvert.DeserializeObject<List<MarketBuyOrder>>(File.ReadAllText(QueuePath));
                        if (loaded != null)
                        {
                            foreach (var o in loaded)
                            {
                                o.PoeSessId = string.Empty; // Strip any legacy persisted POESESSID
                                if (string.Equals(o.Status, "Teleporting", StringComparison.OrdinalIgnoreCase))
                                {
                                    o.Status = "Failed";
                                    o.StatusMessage = "Interrupted by bot restart while teleporting.";
                                    o.UpdatedAtUtc = DateTime.UtcNow;
                                }
                            }
                            Orders.AddRange(loaded);
                        }
                    }
                }
                catch { }
                try
                {
                    if (File.Exists(StagedUpgradesPath))
                    {
                        var loadedStaged = JsonConvert.DeserializeObject<List<StagedUpgradeAlert>>(File.ReadAllText(StagedUpgradesPath));
                        if (loadedStaged != null)
                            StagedUpgrades.AddRange(loadedStaged);
                    }
                }
                catch { }
                try
                {
                    if (File.Exists(ArbitrageQueuePath))
                    {
                        var loadedArb = JsonConvert.DeserializeObject<List<CurrencyArbitrageOrder>>(File.ReadAllText(ArbitrageQueuePath));
                        if (loadedArb != null)
                            ArbitrageOrders.AddRange(loadedArb);
                    }
                }
                catch { }
                try
                {
                    if (File.Exists(ProfitLedgerPath))
                    {
                        var loadedLedger = JsonConvert.DeserializeObject<List<ProfitLedgerEntry>>(File.ReadAllText(ProfitLedgerPath));
                        if (loadedLedger != null)
                            ProfitLedger.AddRange(loadedLedger);
                    }
                }
                catch { }
            }
        }

        private static void WriteFileAtomic(string path, string content)
        {
            Directory.CreateDirectory(PluginDir);
            string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmp, content);
            File.Move(tmp, path, overwrite: true);
        }

        private static void SaveOrdersLocked()
        {
            try { WriteFileAtomic(QueuePath, JsonConvert.SerializeObject(Orders, Formatting.Indented)); }
            catch { }
        }

        private static void SaveStagedUpgradesLocked()
        {
            try { WriteFileAtomic(StagedUpgradesPath, JsonConvert.SerializeObject(StagedUpgrades, Formatting.Indented)); }
            catch { }
        }

        private static void SaveArbitrageOrdersLocked()
        {
            try { WriteFileAtomic(ArbitrageQueuePath, JsonConvert.SerializeObject(ArbitrageOrders, Formatting.Indented)); }
            catch { }
        }

        private static void SaveProfitLedgerLocked()
        {
            try { WriteFileAtomic(ProfitLedgerPath, JsonConvert.SerializeObject(ProfitLedger, Formatting.Indented)); }
            catch { }
        }
    }
}
