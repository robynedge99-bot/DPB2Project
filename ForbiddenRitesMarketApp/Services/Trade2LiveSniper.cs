using System.IO;
using System.Net.WebSockets;
using System.Text;
using ForbiddenRitesMarketApp.Models;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// Authenticated WebSocket live-sniping client for
    /// wss://www.pathofexile.com/api/trade2/live/poe2/{league}/{queryId}
    /// AND rate-limited Gear Upgrade Alert poller / headless staging engine.
    /// Sends POESESSID / cf_clearance cookies, auto-reconnects with exponential backoff,
    /// and batches incoming IDs through Trade2Client (strictly respecting Trade2RateLimiter).
    /// </summary>
    public sealed class Trade2LiveSniper : IDisposable
    {
        private readonly Trade2Client _trade2;
        private readonly UpgradeEvaluator _evaluator = new();
        private readonly object _alertsLock = new();
        private readonly List<StagedUpgradeAlert> _stagedAlerts = new();
        private readonly HashSet<string> _stagedItemIds = new(StringComparer.OrdinalIgnoreCase);

        private CancellationTokenSource _cts;
        private Task _runTask;
        private CancellationTokenSource _upgradePollCts;
        private Task _upgradePollTask;
        private int _upgradePollSlotCursor;

        public bool IsRunning => _runTask != null && !_runTask.IsCompleted;
        public bool IsUpgradePolling => _upgradePollTask != null && !_upgradePollTask.IsCompleted;
        public bool AutoBuyUpgradesEnabled { get; set; } = false;
        public string ActiveLeague { get; private set; } = string.Empty;
        public string ActiveQueryId { get; private set; } = string.Empty;
        public UpgradeEvaluator Evaluator => _evaluator;

        public event Action<List<Trade2ListingItem>> ListingsReceived;
        public event Action<string> StatusChanged;
        public event Action<List<StagedUpgradeAlert>> UpgradeAlertsStaged;
        public event Action<string> UpgradePollStatusChanged;

        public Trade2LiveSniper(Trade2Client trade2)
        {
            _trade2 = trade2;
        }

        public async Task StartAsync(string league, string queryId)
        {
            await StopAsync();

            if (string.IsNullOrWhiteSpace(_trade2.PoeSessId))
            {
                StatusChanged?.Invoke("Live Sniper requires POESESSID (log in via Tab 3 first).");
                return;
            }
            if (string.IsNullOrWhiteSpace(league) || string.IsNullOrWhiteSpace(queryId))
            {
                StatusChanged?.Invoke("Live Sniper requires both League and Query ID.");
                return;
            }

            ActiveLeague = league.Trim();
            ActiveQueryId = queryId.Trim();
            _cts = new CancellationTokenSource();
            _runTask = RunLoopAsync(ActiveLeague, ActiveQueryId, _cts.Token);
        }

        public async Task StopAsync()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
                if (_runTask != null)
                {
                    try { await _runTask.ConfigureAwait(false); } catch { }
                }
                _cts.Dispose();
                _cts = null;
                _runTask = null;
            }
            StatusChanged?.Invoke("Live Sniper: Stopped");
        }

        private async Task RunLoopAsync(string league, string queryId, CancellationToken ct)
        {
            int backoffSec = 2;
            string wsUrl = $"wss://www.pathofexile.com/api/trade2/live/poe2/{Uri.EscapeDataString(league)}/{Uri.EscapeDataString(queryId)}";

            while (!ct.IsCancellationRequested)
            {
                using var ws = new ClientWebSocket();
                try
                {
                    string cookieHeader = $"POESESSID={_trade2.PoeSessId}";
                    if (!string.IsNullOrWhiteSpace(_trade2.CfClearance))
                        cookieHeader += $"; cf_clearance={_trade2.CfClearance}";

                    ws.Options.SetRequestHeader("Cookie", cookieHeader);
                    ws.Options.SetRequestHeader("User-Agent", _trade2.UserAgent);
                    ws.Options.SetRequestHeader("Origin", "https://www.pathofexile.com");

                    StatusChanged?.Invoke($"Live Sniper: Connecting to {league}/{queryId}...");
                    await ws.ConnectAsync(new Uri(wsUrl), ct).ConfigureAwait(false);

                    backoffSec = 2;
                    StatusChanged?.Invoke($"Live Sniper: Connected ({league}/{queryId})");

                    var buffer = new byte[16384];
                    while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        using var ms = new MemoryStream();
                        WebSocketReceiveResult result;
                        do
                        {
                            result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                            if (result.MessageType == WebSocketMessageType.Close)
                            {
                                StatusChanged?.Invoke($"Live Sniper: Server closed ({result.CloseStatus})");
                                break;
                            }
                            if (result.Count > 0)
                                ms.Write(buffer, 0, result.Count);
                        }
                        while (!result.EndOfMessage);

                        if (result.MessageType == WebSocketMessageType.Close)
                            break;

                        string msg = Encoding.UTF8.GetString(ms.ToArray());
                        if (string.IsNullOrWhiteSpace(msg)) continue;

                        await HandleMessageAsync(queryId, msg, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    StatusChanged?.Invoke($"Live Sniper error: {ex.Message} — reconnecting in {backoffSec}s");
                }

                if (ct.IsCancellationRequested) break;
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(backoffSec), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                backoffSec = Math.Min(30, backoffSec * 2);
            }
        }

        private async Task HandleMessageAsync(string queryId, string rawJson, CancellationToken ct)
        {
            try
            {
                var obj = JObject.Parse(rawJson);
                if (obj["new"] is not JArray newArr || newArr.Count == 0)
                    return;

                var ids = newArr.Select(t => t.ToString()).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
                if (ids.Count == 0) return;

                StatusChanged?.Invoke($"Live Sniper: +{ids.Count} new listing(s) — fetching via rate limiter...");
                var listings = await _trade2.FetchListingsAsync(queryId, ids, Math.Min(10, ids.Count), ct).ConfigureAwait(false);
                if (listings.Count > 0)
                    ListingsReceived?.Invoke(listings);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                StatusChanged?.Invoke($"Live Sniper fetch warning: {ex.Message}");
            }
        }

        public IReadOnlyList<StagedUpgradeAlert> GetStagedAlerts()
        {
            lock (_alertsLock)
            {
                return _stagedAlerts.ToList();
            }
        }

        public void ClearStagedAlerts()
        {
            lock (_alertsLock)
            {
                _stagedAlerts.Clear();
                _stagedItemIds.Clear();
            }
        }

        public bool DismissStagedAlert(string itemIdOrAlertId)
        {
            if (string.IsNullOrWhiteSpace(itemIdOrAlertId))
                return false;

            lock (_alertsLock)
            {
                int idx = _stagedAlerts.FindIndex(a =>
                    string.Equals(a.AlertId, itemIdOrAlertId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a.ItemId, itemIdOrAlertId, StringComparison.OrdinalIgnoreCase));
                if (idx < 0)
                    return false;
                _stagedAlerts.RemoveAt(idx);
                return true;
            }
        }

        public bool ShouldAutoBuyAlert(StagedUpgradeAlert alert)
        {
            return AutoBuyUpgradesEnabled &&
                   alert != null &&
                   alert.HasHideoutToken &&
                   string.Equals(alert.Status, "Staged", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Deterministic, headless evaluation and staging of securable Trade2 listings into the
        /// Upgrade Alerts queue without requiring WPF Dispatcher or MainWindow coupling.
        /// </summary>
        public List<StagedUpgradeAlert> EvaluateAndStageUpgradeListings(
            LiveCharacterSnapshot snapshot,
            EquippedSlotSnapshot slot,
            IEnumerable<Trade2ListingItem> listings,
            EconomyRateService rates,
            UpgradeEvaluationOptions options,
            string searchUrl = "")
        {
            var newlyStaged = new List<StagedUpgradeAlert>();
            if (snapshot == null || slot == null || listings == null)
                return newlyStaged;

            var effectiveOptions = new UpgradeEvaluationOptions
            {
                SearchUrl = string.IsNullOrWhiteSpace(options?.SearchUrl) ? (searchUrl ?? string.Empty) : options.SearchUrl,
                GoldReserveFloorOverride = options?.GoldReserveFloorOverride,
                MaxExaltBudget = options?.MaxExaltBudget,
                MaxDivineBudget = options?.MaxDivineBudget,
                MinScoreDelta = options?.MinScoreDelta ?? 0.0,
                MinRoiPerExalt = options?.MinRoiPerExalt ?? 0.0,
                RequireHideoutTokenForStaging = options?.RequireHideoutTokenForStaging ?? false
            };

            var ranked = _evaluator.EvaluateAndRank(snapshot, slot, listings, rates ?? new EconomyRateService(), effectiveOptions);
            foreach (var cand in ranked)
            {
                if (!cand.PassesConstraints)
                    continue;
                if (cand.ScoreDelta < effectiveOptions.MinScoreDelta)
                    continue;
                if (cand.RoiPerExalt < effectiveOptions.MinRoiPerExalt)
                    continue;
                if (effectiveOptions.RequireHideoutTokenForStaging && !cand.HasHideoutToken)
                    continue;

                string itemId = !string.IsNullOrWhiteSpace(cand.Listing?.Id)
                    ? cand.Listing.Id
                    : $"{slot.SlotName}:{cand.DisplayName}:{cand.NormalizedPriceEx:0.##}";

                lock (_alertsLock)
                {
                    if (!_stagedItemIds.Add(itemId))
                        continue;

                    var alert = new StagedUpgradeAlert
                    {
                        ItemId = itemId,
                        SlotName = cand.SlotName,
                        DisplayName = cand.DisplayName,
                        PriceDisplay = cand.PriceDisplay,
                        NormalizedPriceEx = cand.NormalizedPriceEx,
                        GoldFee = cand.GoldFee,
                        EquippedScore = cand.EquippedScore,
                        CandidateScore = cand.CandidateScore,
                        ScoreDelta = cand.ScoreDelta,
                        RoiPerExalt = cand.RoiPerExalt,
                        ConstraintSummary = cand.ConstraintSummary,
                        SearchUrl = cand.SearchUrl,
                        Status = "Staged",
                        DiscoveredUtc = DateTime.UtcNow,
                        Listing = cand.Listing ?? new Trade2ListingItem()
                    };

                    _stagedAlerts.Insert(0, alert);
                    while (_stagedAlerts.Count > 100)
                        _stagedAlerts.RemoveAt(_stagedAlerts.Count - 1);

                    newlyStaged.Add(alert);
                }
            }

            if (newlyStaged.Count > 0)
                UpgradeAlertsStaged?.Invoke(newlyStaged);

            return newlyStaged;
        }

        public async Task StartUpgradePollingAsync(
            Func<LiveCharacterSnapshot> snapshotProvider,
            Func<UpgradeEvaluationOptions> optionsProvider,
            EconomyRateService rates,
            TimeSpan? pollInterval = null,
            Func<string> leagueProvider = null)
        {
            await StopUpgradePollingAsync().ConfigureAwait(false);

            if (snapshotProvider == null)
            {
                UpgradePollStatusChanged?.Invoke("Upgrade Poll: Waiting for character snapshot.");
                return;
            }

            var interval = pollInterval.HasValue && pollInterval.Value >= TimeSpan.FromSeconds(15)
                ? pollInterval.Value
                : TimeSpan.FromSeconds(45);

            _upgradePollCts = new CancellationTokenSource();
            _upgradePollTask = RunUpgradePollLoopAsync(
                snapshotProvider,
                optionsProvider ?? (() => new UpgradeEvaluationOptions()),
                rates ?? new EconomyRateService(),
                interval,
                leagueProvider,
                _upgradePollCts.Token);
        }

        public async Task StopUpgradePollingAsync()
        {
            if (_upgradePollCts != null)
            {
                try { _upgradePollCts.Cancel(); } catch { }
                if (_upgradePollTask != null)
                {
                    try { await _upgradePollTask.ConfigureAwait(false); } catch { }
                }
                _upgradePollCts.Dispose();
                _upgradePollCts = null;
                _upgradePollTask = null;
            }
            UpgradePollStatusChanged?.Invoke("Upgrade Poll: Idle");
        }

        private async Task RunUpgradePollLoopAsync(
            Func<LiveCharacterSnapshot> snapshotProvider,
            Func<UpgradeEvaluationOptions> optionsProvider,
            EconomyRateService rates,
            TimeSpan interval,
            Func<string> leagueProvider,
            CancellationToken ct)
        {
            UpgradePollStatusChanged?.Invoke($"Upgrade Poll: Running ({interval.TotalSeconds:0}s)");

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var snap = snapshotProvider();
                    var opts = optionsProvider() ?? new UpgradeEvaluationOptions();
                    if (snap == null || snap.EquippedSlots == null || snap.EquippedSlots.Count == 0)
                    {
                        UpgradePollStatusChanged?.Invoke("Upgrade Poll: Waiting for character snapshot...");
                    }
                    else if (_trade2.RateLimiter.IsRateLimited)
                    {
                        double rem = _trade2.RateLimiter.GetBlockedRemainingSeconds();
                        UpgradePollStatusChanged?.Invoke($"Upgrade Poll: Rate-limit cooldown ({rem:0.#}s)");
                    }
                    else
                    {
                        string league = leagueProvider?.Invoke();
                        if (string.IsNullOrWhiteSpace(league))
                            league = string.IsNullOrWhiteSpace(snap.League) ? "Conquerors of Wraeclast" : snap.League;

                        await rates.RefreshAsync(league).ConfigureAwait(false);

                        var candidateSlots = snap.EquippedSlots
                            .Where(s => s != null && !string.IsNullOrWhiteSpace(s.TradeCategory))
                            .OrderBy(s => s.EquippedScore)
                            .Take(4)
                            .ToList();

                        if (candidateSlots.Count > 0)
                        {
                            var slot = candidateSlots[_upgradePollSlotCursor % candidateSlots.Count];
                            _upgradePollSlotCursor++;

                            int goldFloor = opts.GoldReserveFloorOverride ?? snap.EffectiveGoldReserveFloor;
                            int maxGoldFee = Math.Max(0, snap.Bankroll.Gold - goldFloor);
                            int maxEx = opts.MaxExaltBudget.HasValue ? Math.Max(0, (int)Math.Ceiling(opts.MaxExaltBudget.Value)) : 15;

                            UpgradePollStatusChanged?.Invoke($"Upgrade Poll: Checking {slot.SlotName} in '{league}'...");
                            var search = await _trade2.SearchSecurableAsync(
                                league,
                                slot,
                                snap.Level,
                                maxEx,
                                snap,
                                maxGoldFee,
                                ct,
                                opts.MaxDivineBudget,
                                rates.DivineToExaltRate).ConfigureAwait(false);

                            string searchUrl = !string.IsNullOrWhiteSpace(search.QueryId)
                                ? $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}/{Uri.EscapeDataString(search.QueryId)}"
                                : $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}";

                            var fetched = await _trade2.FetchListingsAsync(search.QueryId, search.ResultIds, 10, ct).ConfigureAwait(false);
                            var staged = EvaluateAndStageUpgradeListings(snap, slot, fetched, rates, opts, searchUrl);
                            UpgradePollStatusChanged?.Invoke(
                                staged.Count > 0
                                    ? $"Upgrade Poll: Staged +{staged.Count} upgrade(s) for {slot.SlotName}"
                                    : $"Upgrade Poll: {slot.SlotName} ({fetched.Count} checked, 0 new)");
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    UpgradePollStatusChanged?.Invoke($"Upgrade Poll warning: {ex.Message}");
                }

                try
                {
                    await Task.Delay(interval, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        public void Dispose()
        {
            try { _cts?.Cancel(); } catch { }
            _cts?.Dispose();
            try { _upgradePollCts?.Cancel(); } catch { }
            _upgradePollCts?.Dispose();
        }
    }
}
