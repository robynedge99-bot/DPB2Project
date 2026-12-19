using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ForbiddenRitesMarketApp.Models;
using ForbiddenRitesMarketApp.Services;
using Microsoft.Web.WebView2.Core;

namespace ForbiddenRitesMarketApp
{
    public partial class MainWindow : Window
    {
        private readonly BotBridgeClient _bridge = new();
        private readonly Trade2Client _trade2 = new();
        private readonly EconomyRateService _rates = new();
        private readonly UpgradeEvaluator _evaluator = new();
        private readonly PobReduxMcpClient _pob = new();
        private readonly FlipScannerService _flipScanner = new();
        private readonly Trade2LiveSniper _liveSniper;
        private readonly LocalTradeProxyServer _proxyServer;
        private readonly DispatcherTimer _pollTimer = new() { Interval = TimeSpan.FromSeconds(3) };
        private readonly DispatcherTimer _autoScanTimer = new() { Interval = TimeSpan.FromMinutes(5) };
        private readonly ObservableCollection<FlipOrder> _flipDeals = new();
        private readonly ObservableCollection<StagedUpgradeAlert> _stagedAlerts = new();
        private readonly Queue<DateTime> _autoFlipTimestamps = new();
        private readonly HashSet<string> _queuedFlipItemIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _queuedUpgradeItemIds = new(StringComparer.OrdinalIgnoreCase);

        private LiveCharacterSnapshot _snapshot;
        private bool _isSearching;
        private bool _isPollingBridge;
        private bool _initializedFromSnapshot;
        private bool _webViewInitStarted;

        public MainWindow()
        {
            InitializeComponent();
            _liveSniper = new Trade2LiveSniper(_trade2);
            _proxyServer = new LocalTradeProxyServer(_trade2, 17890, _rates);
            _liveSniper.StatusChanged += msg => Dispatcher.InvokeAsync(() => TxtSniperStatus.Text = msg);
            _liveSniper.ListingsReceived += listings => _ = Dispatcher.InvokeAsync(async () =>
            {
                try { await OnLiveSniperListingsAsync(listings); }
                catch (Exception ex) { SetLog($"Sniper handler error: {ex.Message}"); }
            });
            _liveSniper.UpgradePollStatusChanged += msg => Dispatcher.InvokeAsync(() => TxtUpgradePollStatus.Text = msg);
            _liveSniper.UpgradeAlertsStaged += alerts => _ = Dispatcher.InvokeAsync(async () =>
            {
                try { await OnUpgradeAlertsStagedAsync(alerts); }
                catch (Exception ex) { SetLog($"Upgrade alert handler error: {ex.Message}"); }
            });
            GridFlipDeals.ItemsSource = _flipDeals;
            GridStagedAlerts.ItemsSource = _stagedAlerts;
            Loaded += MainWindow_Loaded;
            Closed += (_, _) =>
            {
                _pollTimer.Stop();
                _autoScanTimer.Stop();
                _liveSniper.Dispose();
                _proxyServer.Dispose();
            };
            _pollTimer.Tick += async (_, _) =>
            {
                if (_isPollingBridge) return;
                _isPollingBridge = true;
                try { await RefreshBridgeStateAsync(); }
                catch (Exception ex) { SetLog($"Bridge poll warning: {ex.Message}"); }
                finally { _isPollingBridge = false; }
            };
            _autoScanTimer.Tick += async (_, _) =>
            {
                if (ChkAutoScanFlips.IsChecked == true && !_isSearching)
                    await RunFlipAndArbitrageScanAsync();
            };
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try { _proxyServer.Start(); }
            catch (Exception ex) { SetLog($"Local proxy warning: {ex.Message}"); }
            await RefreshBridgeStateAsync();
            _pollTimer.Start();
            if (ChkAutoScanFlips.IsChecked == true)
                _autoScanTimer.Start();
            if (TradeWebView.IsLoaded)
                await InitWebViewAsync();
            else
                TradeWebView.Loaded += async (_, _) => await InitWebViewAsync();
        }

        private async Task InitWebViewAsync()
        {
            if (_webViewInitStarted) return;
            _webViewInitStarted = true;
            try
            {
                string userDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ForbiddenRitesMarketApp", "WebView2");
                var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
                await TradeWebView.EnsureCoreWebView2Async(env);
                var navDone = new TaskCompletionSource<bool>();
                TradeWebView.CoreWebView2.NavigationCompleted += async (_, _) =>
                {
                    await SyncCookiesFromWebViewAsync();
                    navDone.TrySetResult(true);
                };
                TradeWebView.Source = new Uri("https://www.pathofexile.com/trade2");
                await SyncCookiesFromWebViewAsync();
                if (!_trade2.HasSessionCookie)
                    await Task.WhenAny(navDone.Task, Task.Delay(5000));
                if (_trade2.HasSessionCookie && MainTabs.SelectedIndex == 2)
                    MainTabs.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                SetLog($"WebView2 init warning: {ex.Message}");
            }
        }

        private async Task SyncCookiesFromWebViewAsync()
        {
            try
            {
                if (TradeWebView.CoreWebView2 == null) return;
                var cookies = await TradeWebView.CoreWebView2.CookieManager.GetCookiesAsync("https://www.pathofexile.com");
                string poeSessId = cookies.FirstOrDefault(c => c.Name == "POESESSID")?.Value ?? string.Empty;
                string cfClear = cookies.FirstOrDefault(c => c.Name == "cf_clearance")?.Value ?? string.Empty;
                string ua = TradeWebView.CoreWebView2.Settings.UserAgent;

                _trade2.UpdateSessionCookies(poeSessId, cfClear, ua);

                if (_trade2.HasSessionCookie)
                {
                    TxtSessionStatus.Text = "Trade2 Session: Synced ✓";
                    TxtSessionStatus.Foreground = Brushes.LightGreen;
                }
                else
                {
                    TxtSessionStatus.Text = "Trade2 Session: Not Logged In (Tab 3)";
                    TxtSessionStatus.Foreground = Brushes.IndianRed;
                }
            }
            catch (Exception ex)
            {
                SetLog($"Cookie sync error: {ex.Message}");
            }
        }

        private async Task RefreshBridgeStateAsync()
        {
            var snap = await _bridge.GetSnapshotAsync();
            if (snap != null)
            {
                _snapshot = snap;
                TxtBotStatus.Text = _bridge.IsHttpConnected ? "Bot Bridge: Connected (HTTP)" : "Bot Bridge: File Snapshot";
                TxtBotStatus.Foreground = _bridge.IsHttpConnected ? Brushes.LightGreen : Brushes.Orange;

                TxtCharSummary.Text = $"{snap.CharacterName} (Lv {snap.Level}) | {snap.League} | {snap.AreaName}";
                string scanTag = snap.Bankroll.StashScanned ? "" : " (stash unscanned)";
                TxtBankroll.Text = $"Gold: {snap.Bankroll.Gold:N0} | Ex: {snap.Bankroll.ExaltedOrbs} | Regal: {snap.Bankroll.RegalOrbs} | Alch: {snap.Bankroll.AlchemyOrbs} | Chaos: {snap.Bankroll.ChaosOrbs} | Div: {snap.Bankroll.DivineOrbs}{scanTag}";
                TxtCharAttrs.Text = $"Lv {snap.Level} | Str {snap.Strength} | Dex {snap.Dexterity} | Int {snap.Intelligence} | Spirit: {snap.SpiritFree} free ({snap.SpiritReserved}/{snap.SpiritTotal}) | Net Res (F/C/L): {snap.TotalFireRes - snap.CombatZoneResPenalty}% / {snap.TotalColdRes - snap.CombatZoneResPenalty}% / {snap.TotalLightningRes - snap.CombatZoneResPenalty}% (-{snap.CombatZoneResPenalty}% zone) | EternalLife: {(snap.EternalLifeAllocated ? "YES" : "NO")} | CI: {(snap.ChaosInoculationAllocated ? "YES" : "NO")}";
                string profileText = string.IsNullOrWhiteSpace(snap.ActiveBuildProfile) ? "Default Witch" : $"{snap.ActiveBuildProfile} [{snap.ActiveBuildStage}]";
                string uniquesText = snap.TargetUniques != null && snap.TargetUniques.Count > 0 ? $" | Target Uniques: {string.Join(", ", snap.TargetUniques)}" : "";
                var ct = snap.CraftingTelemetry ?? new AutoCraftingTelemetrySnapshot();
                string craftText = $" | AutoCraft: {ct.CraftsAttempted} crafts ({ct.SelfUpgradesCrafted} upg, {ct.ProfitStopHitsListed} profit-stops, ~{ct.EstimatedCraftedValueEx:0.#} Ex val / {ct.CurrencySpentEx:0.#} Ex spent, Plans={ct.ActiveCraftPlansCount})";
                TxtBuildProfile.Text = $"Build Profile: {profileText} | Gold Reserve Floor: {snap.EffectiveGoldReserveFloor:N0}{uniquesText}{craftText}";

                if (!_initializedFromSnapshot)
                {
                    _initializedFromSnapshot = true;
                    TxtGoldFloor.Text = snap.EffectiveGoldReserveFloor.ToString();
                    TxtFlipGoldFloor.Text = Math.Max(30000, snap.EffectiveGoldReserveFloor).ToString();
                    foreach (System.Windows.Controls.ComboBoxItem item in CmbLeague.Items)
                    {
                        if (string.Equals(item.Content?.ToString(), snap.League, StringComparison.OrdinalIgnoreCase))
                        {
                            CmbLeague.SelectedItem = item;
                            break;
                        }
                    }
                }

                GridSlots.ItemsSource = snap.EquippedSlots;
                if (snap.EquippedSlots.Count > 0)
                {
                    string prevSlotName = (CmbSlot.SelectedItem as EquippedSlotSnapshot)?.SlotName;
                    CmbSlot.ItemsSource = snap.EquippedSlots;
                    var matched = prevSlotName != null
                        ? snap.EquippedSlots.FirstOrDefault(s => string.Equals(s.SlotName, prevSlotName, StringComparison.OrdinalIgnoreCase))
                        : null;
                    CmbSlot.SelectedItem = matched ?? snap.EquippedSlots[0];
                }
            }

            GridOrders.ItemsSource = await _bridge.GetOrdersAsync();
            await RefreshLedgerAsync();
        }

        private async void BtnRefreshBot_Click(object sender, RoutedEventArgs e) => await RefreshBridgeStateAsync();
        private async void BtnSyncCookies_Click(object sender, RoutedEventArgs e) => await SyncCookiesFromWebViewAsync();
        private void BtnGoTrade2_Click(object sender, RoutedEventArgs e) => TradeWebView.Source = new Uri("https://www.pathofexile.com/trade2");
        private async void BtnRefreshQueue_Click(object sender, RoutedEventArgs e) => GridOrders.ItemsSource = await _bridge.GetOrdersAsync();

        private async void BtnClearQueue_Click(object sender, RoutedEventArgs e)
        {
            await _bridge.ClearCompletedOrdersAsync();
            GridOrders.ItemsSource = await _bridge.GetOrdersAsync();
            await RefreshLedgerAsync();
        }

        private async void BtnSearchSlotFromGrid_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is EquippedSlotSnapshot slot)
            {
                CmbSlot.SelectedItem = slot;
                MainTabs.SelectedIndex = 1;
                await RunUpgradeSearchAsync(slot);
            }
        }

        private async void BtnSearchUpgrades_Click(object sender, RoutedEventArgs e)
        {
            if (CmbSlot.SelectedItem is EquippedSlotSnapshot slot)
                await RunUpgradeSearchAsync(slot);
            else
                SetLog("Wait for ForbiddenRitesBot character snapshot before searching.");
        }

        private UpgradeEvaluationOptions ReadUpgradeOptions(string searchUrl = "")
        {
            double maxEx = double.TryParse(TxtMaxExalts.Text, out double mEx) ? Math.Max(0.0, mEx) : 15.0;
            double? maxDiv = double.TryParse(TxtMaxDivines.Text, out double mDiv) ? Math.Max(0.0, mDiv) : 0.0;
            double minDelta = double.TryParse(TxtMinDelta.Text, out double mD) ? mD : 15.0;
            double minRoi = double.TryParse(TxtMinRoi.Text, out double mR) ? mR : 3.0;
            int goldFloor = int.TryParse(TxtGoldFloor.Text, out int gF)
                ? Math.Max(0, gF)
                : (_snapshot?.EffectiveGoldReserveFloor ?? 30000);

            return new UpgradeEvaluationOptions
            {
                SearchUrl = searchUrl ?? string.Empty,
                GoldReserveFloorOverride = goldFloor,
                MaxExaltBudget = maxEx,
                MaxDivineBudget = maxDiv,
                MinScoreDelta = minDelta,
                MinRoiPerExalt = minRoi
            };
        }

        private void ChkAutoBuy_Changed(object sender, RoutedEventArgs e)
        {
            if (_liveSniper != null)
                _liveSniper.AutoBuyUpgradesEnabled = ChkAutoBuy.IsChecked == true;
        }

        private async Task RunUpgradeSearchAsync(EquippedSlotSnapshot slot)
        {
            if (_isSearching || _snapshot == null || slot == null || string.IsNullOrWhiteSpace(slot.TradeCategory)) return;
            _isSearching = true;
            SetSearchButtonsEnabled(false);

            try
            {
                await SyncCookiesFromWebViewAsync();
                var opts = ReadUpgradeOptions();
                int maxEx = Math.Max(0, (int)Math.Ceiling(opts.MaxExaltBudget ?? 15.0));
                double minDelta = opts.MinScoreDelta;
                double minRoi = opts.MinRoiPerExalt;
                int goldFloor = opts.GoldReserveFloorOverride ?? _snapshot.EffectiveGoldReserveFloor;

                string league = GetSelectedLeague();

                SetLog($"Refreshing economy rates & searching Trade2 'securable' in '{league}' for {slot.SlotName} ({slot.TradeCategory})...");
                await _rates.RefreshAsync(league);

                int maxGoldFee = Math.Max(0, _snapshot.Bankroll.Gold - goldFloor);
                var search = await _trade2.SearchSecurableAsync(
                    league, slot, _snapshot.Level, maxEx, _snapshot, maxGoldFee,
                    default, opts.MaxDivineBudget, _rates.DivineToExaltRate);
                SetLog($"Found {search.ResultIds.Count} securable listings. Fetching top 30 details...");

                string searchUrl = !string.IsNullOrWhiteSpace(search.QueryId)
                    ? $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}/{Uri.EscapeDataString(search.QueryId)}"
                    : $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}";

                opts.SearchUrl = searchUrl;
                var items = await _trade2.FetchListingsAsync(search.QueryId, search.ResultIds, 30);
                var ranked = _evaluator.EvaluateAndRank(_snapshot, slot, items, _rates, opts);
                if (ChkSimPob2.IsChecked == true)
                {
                    int simCount = await _pob.SimulateTopCandidatesAsync(ranked, 5);
                    if (simCount > 0)
                        SetLog($"Simulated top {simCount} candidates in PoB2.");
                }

                GridUpgrades.ItemsSource = ranked;
                var newlyStaged = _liveSniper.EvaluateAndStageUpgradeListings(_snapshot, slot, items, _rates, opts, searchUrl);
                if (newlyStaged.Count > 0)
                    await _bridge.StageUpgradeAlertsAsync(newlyStaged);

                int validCount = ranked.Count(r => r.PassesConstraints && r.ScoreDelta >= minDelta);
                SetLog($"Search={search.ResultIds.Count} IDs | Fetched={items.Count} | Evaluated={ranked.Count} for {slot.SlotName} ({validCount} valid +{minDelta:0.#}+, +{newlyStaged.Count} staged).");

                if (ChkAutoBuy.IsChecked == true && _liveSniper.AutoBuyUpgradesEnabled)
                {
                    var best = ranked.FirstOrDefault(r =>
                        r.PassesConstraints &&
                        r.HasHideoutToken &&
                        r.ScoreDelta >= minDelta &&
                        r.RoiPerExalt >= minRoi);

                    if (best != null)
                        await QueueCandidateAsync(best, isAutoStaged: true);
                }
            }
            catch (Exception ex)
            {
                SetLog($"Search error: {ex.Message}");
            }
            finally
            {
                _isSearching = false;
                SetSearchButtonsEnabled(true);
            }
        }

        private async void BtnScanWeakest3_Click(object sender, RoutedEventArgs e)
        {
            if (_isSearching || _snapshot == null || _snapshot.EquippedSlots.Count == 0) return;
            _isSearching = true;
            SetSearchButtonsEnabled(false);

            try
            {
                await SyncCookiesFromWebViewAsync();
                var opts = ReadUpgradeOptions();
                int maxEx = Math.Max(0, (int)Math.Ceiling(opts.MaxExaltBudget ?? 15.0));
                double minDelta = opts.MinScoreDelta;
                double minRoi = opts.MinRoiPerExalt;
                int goldFloor = opts.GoldReserveFloorOverride ?? _snapshot.EffectiveGoldReserveFloor;
                string league = GetSelectedLeague();

                await _rates.RefreshAsync(league);
                var allRanked = new List<CandidateUpgradeResult>();
                var allStaged = new List<StagedUpgradeAlert>();
                var weakest3 = _snapshot.EquippedSlots
                    .Where(s => s != null && !string.IsNullOrWhiteSpace(s.TradeCategory))
                    .OrderBy(s => s.EquippedScore)
                    .Take(3)
                    .ToList();
                if (weakest3.Count == 0)
                {
                    SetLog("No searchable equipped slots with a Trade2 category.");
                    return;
                }

                foreach (var slot in weakest3)
                {
                    SetLog($"Scanning weakest slot {slot.SlotName} ({slot.EquippedScore:F1}) in '{league}'...");
                    int maxGoldFee = Math.Max(0, _snapshot.Bankroll.Gold - goldFloor);
                    var search = await _trade2.SearchSecurableAsync(
                        league, slot, _snapshot.Level, maxEx, _snapshot, maxGoldFee,
                        default, opts.MaxDivineBudget, _rates.DivineToExaltRate);
                    string searchUrl = !string.IsNullOrWhiteSpace(search.QueryId)
                        ? $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}/{Uri.EscapeDataString(search.QueryId)}"
                        : $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}";
                    var slotOpts = ReadUpgradeOptions(searchUrl);
                    var items = await _trade2.FetchListingsAsync(search.QueryId, search.ResultIds, 10);
                    allRanked.AddRange(_evaluator.EvaluateAndRank(_snapshot, slot, items, _rates, slotOpts));
                    allStaged.AddRange(_liveSniper.EvaluateAndStageUpgradeListings(_snapshot, slot, items, _rates, slotOpts, searchUrl));
                }

                if (allStaged.Count > 0)
                    await _bridge.StageUpgradeAlertsAsync(allStaged);

                var combined = allRanked
                    .OrderByDescending(r => r.PassesConstraints)
                    .ThenByDescending(r => r.IsTargetUnique)
                    .ThenByDescending(r => r.RoiPerExalt)
                    .ThenByDescending(r => r.ScoreDelta)
                    .ToList();

                if (ChkSimPob2.IsChecked == true)
                {
                    int simCount = await _pob.SimulateTopCandidatesAsync(combined, 5);
                    if (simCount > 0)
                        SetLog($"Simulated top {simCount} candidates in PoB2.");
                }

                GridUpgrades.ItemsSource = combined;
                int validCount = combined.Count(r => r.PassesConstraints && r.ScoreDelta >= minDelta);
                SetLog($"Scanned weakest 3 slots ({string.Join(", ", weakest3.Select(s => s.SlotName))}): {combined.Count} items ({validCount} valid, +{allStaged.Count} staged).");

                if (ChkAutoBuy.IsChecked == true && _liveSniper.AutoBuyUpgradesEnabled)
                {
                    var best = combined.FirstOrDefault(r =>
                        r.PassesConstraints && r.HasHideoutToken &&
                        r.ScoreDelta >= minDelta && r.RoiPerExalt >= minRoi);
                    if (best != null)
                        await QueueCandidateAsync(best, isAutoStaged: true);
                }
            }
            catch (Exception ex)
            {
                SetLog($"Weakest-3 scan error: {ex.Message}");
            }
            finally
            {
                _isSearching = false;
                SetSearchButtonsEnabled(true);
            }
        }

        private async void BtnSearchTargetUniques_Click(object sender, RoutedEventArgs e)
        {
            if (_isSearching || _snapshot == null) return;
            var targets = _snapshot.TargetUniques;
            if (targets == null || targets.Count == 0)
            {
                SetLog("No TargetUniques defined in the active BuildProfile stage.");
                return;
            }

            _isSearching = true;
            SetSearchButtonsEnabled(false);

            try
            {
                await SyncCookiesFromWebViewAsync();
                var opts = ReadUpgradeOptions();
                int maxEx = Math.Max(0, (int)Math.Ceiling(opts.MaxExaltBudget ?? 15.0));
                int goldFloor = opts.GoldReserveFloorOverride ?? _snapshot.EffectiveGoldReserveFloor;
                int maxGoldFee = Math.Max(0, _snapshot.Bankroll.Gold - goldFloor);
                string league = GetSelectedLeague();

                await _rates.RefreshAsync(league);
                var defaultSlot = _snapshot.EquippedSlots
                    .Where(s => s != null && !string.IsNullOrWhiteSpace(s.TradeCategory))
                    .OrderBy(s => s.EquippedScore)
                    .FirstOrDefault() ?? new EquippedSlotSnapshot { SlotName = "TargetUnique" };
                var allUniques = new List<CandidateUpgradeResult>();
                var stagedUniques = new List<StagedUpgradeAlert>();

                foreach (string uniqueName in targets.Take(4))
                {
                    SetLog($"Searching Target Unique '{uniqueName}' in '{league}'...");
                    var search = await _trade2.SearchTargetUniqueAsync(
                        league, uniqueName, _snapshot.Level, maxEx, default, maxGoldFee,
                        opts.MaxDivineBudget, _rates.DivineToExaltRate);
                    if (search.ResultIds.Count == 0) continue;

                    string searchUrl = !string.IsNullOrWhiteSpace(search.QueryId)
                        ? $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}/{Uri.EscapeDataString(search.QueryId)}"
                        : $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}";
                    var slotOpts = ReadUpgradeOptions(searchUrl);
                    var targetSlot = ResolveTargetUniqueSlot(uniqueName) ?? defaultSlot;
                    var items = await _trade2.FetchListingsAsync(search.QueryId, search.ResultIds, 10);
                    allUniques.AddRange(_evaluator.EvaluateAndRank(_snapshot, targetSlot, items, _rates, slotOpts));
                    stagedUniques.AddRange(_liveSniper.EvaluateAndStageUpgradeListings(_snapshot, targetSlot, items, _rates, slotOpts, searchUrl));
                }

                if (stagedUniques.Count > 0)
                    await _bridge.StageUpgradeAlertsAsync(stagedUniques);

                GridUpgrades.ItemsSource = allUniques;
                SetLog($"Target Uniques scan ({string.Join(", ", targets)}): found {allUniques.Count} securable listings (+{stagedUniques.Count} staged).");
            }
            catch (Exception ex)
            {
                SetLog($"Target Unique search error: {ex.Message}");
            }
            finally
            {
                _isSearching = false;
                SetSearchButtonsEnabled(true);
            }
        }

        private EquippedSlotSnapshot ResolveTargetUniqueSlot(string uniqueName)
        {
            if (_snapshot?.EquippedSlots == null || string.IsNullOrWhiteSpace(uniqueName))
                return null;
            if (uniqueName.Contains("Atziri", StringComparison.OrdinalIgnoreCase))
                return _snapshot.EquippedSlots.FirstOrDefault(s => s.SlotName.Equals("Head", StringComparison.OrdinalIgnoreCase));
            if (uniqueName.Contains("Enfolding", StringComparison.OrdinalIgnoreCase))
                return _snapshot.EquippedSlots.FirstOrDefault(s => s.SlotName.Equals("Chest", StringComparison.OrdinalIgnoreCase));
            if (uniqueName.Contains("Windscream", StringComparison.OrdinalIgnoreCase) ||
                uniqueName.Contains("Wanderlust", StringComparison.OrdinalIgnoreCase) ||
                uniqueName.Contains("Luminous", StringComparison.OrdinalIgnoreCase))
                return _snapshot.EquippedSlots.FirstOrDefault(s => s.SlotName.Equals("Boots", StringComparison.OrdinalIgnoreCase));
            if (uniqueName.Contains("Lifesprig", StringComparison.OrdinalIgnoreCase))
                return _snapshot.EquippedSlots.FirstOrDefault(s => s.SlotName.Equals("PrimaryMainHand", StringComparison.OrdinalIgnoreCase));
            return null;
        }

        private async void BtnToggleUpgradePoller_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_liveSniper.IsUpgradePolling)
                {
                    await _liveSniper.StopUpgradePollingAsync();
                    BtnToggleUpgradePoller.Content = "Start Upgrade Poll";
                    return;
                }

                await SyncCookiesFromWebViewAsync();
                int sec = int.TryParse(TxtUpgradePollSec.Text, out int s) ? Math.Clamp(s, 15, 600) : 45;
                await _liveSniper.StartUpgradePollingAsync(
                    () => _snapshot,
                    () => Dispatcher.HasShutdownStarted ? new UpgradeEvaluationOptions() : Dispatcher.Invoke(() => ReadUpgradeOptions()),
                    _rates,
                    TimeSpan.FromSeconds(sec),
                    () => Dispatcher.HasShutdownStarted ? "Conquerors of Wraeclast" : Dispatcher.Invoke(GetSelectedLeague));
                if (_liveSniper.IsUpgradePolling)
                    BtnToggleUpgradePoller.Content = "Stop Upgrade Poll";
            }
            catch (Exception ex)
            {
                SetLog($"Upgrade poller error: {ex.Message}");
            }
        }

        private async Task OnUpgradeAlertsStagedAsync(List<StagedUpgradeAlert> newAlerts)
        {
            if (newAlerts == null || newAlerts.Count == 0)
                return;

            var trulyNew = new List<StagedUpgradeAlert>();
            foreach (var alert in newAlerts)
            {
                if (_stagedAlerts.Any(a => string.Equals(a.ItemId, alert.ItemId, StringComparison.OrdinalIgnoreCase)))
                    continue;
                _stagedAlerts.Insert(0, alert);
                trulyNew.Add(alert);
            }
            while (_stagedAlerts.Count > 100)
                _stagedAlerts.RemoveAt(_stagedAlerts.Count - 1);

            if (trulyNew.Count == 0)
                return;

            await _bridge.StageUpgradeAlertsAsync(trulyNew);

            var top = trulyNew[0];
            NotifyProfitAlert($"[UPGRADE ALERT] {top.SlotName}: {top.DisplayName} ({top.PriceDisplay}, +{top.ScoreDelta:0.#} score)");

            if (ChkAutoBuy.IsChecked == true && _liveSniper.AutoBuyUpgradesEnabled)
            {
                foreach (var alert in trulyNew.Where(a => _liveSniper.ShouldAutoBuyAlert(a)))
                {
                    await QueueStagedAlertAsync(alert, isAutoStaged: true);
                }
            }
        }

        private void BtnOpenStagedTradePage_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is StagedUpgradeAlert alert &&
                !string.IsNullOrWhiteSpace(alert.SearchUrl))
            {
                if (TradeWebView.CoreWebView2 != null)
                {
                    TradeWebView.Source = new Uri(alert.SearchUrl);
                    MainTabs.SelectedIndex = 2;
                    SetLog($"Opened Trade2 search in Browser tab for staged '{alert.DisplayName}'.");
                }
                else
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(alert.SearchUrl) { UseShellExecute = true });
                }
            }
        }

        private async void BtnQueueStagedUpgrade_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if ((sender as FrameworkElement)?.Tag is StagedUpgradeAlert alert)
                    await QueueStagedAlertAsync(alert, isAutoStaged: false);
            }
            catch (Exception ex)
            {
                SetLog($"Queue staged upgrade error: {ex.Message}");
            }
        }

        private void BtnDismissStagedUpgrade_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is StagedUpgradeAlert alert)
            {
                _liveSniper.DismissStagedAlert(alert.ItemId);
                _stagedAlerts.Remove(alert);
            }
        }

        private async void BtnClearStagedAlerts_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _liveSniper.ClearStagedAlerts();
                _stagedAlerts.Clear();
                await _bridge.ClearStagedUpgradeAlertsAsync();
                SetLog("Cleared staged upgrade alerts.");
            }
            catch (Exception ex)
            {
                SetLog($"Clear staged alerts error: {ex.Message}");
            }
        }

        private void SetSearchButtonsEnabled(bool enabled)
        {
            BtnSearchUpgrades.IsEnabled = enabled;
            BtnScanWeakest3.IsEnabled = enabled;
            BtnSearchTargetUniques.IsEnabled = enabled;
        }

        private void BtnOpenTradePage_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is CandidateUpgradeResult candidate &&
                !string.IsNullOrWhiteSpace(candidate.SearchUrl))
            {
                if (TradeWebView.CoreWebView2 != null)
                {
                    TradeWebView.Source = new Uri(candidate.SearchUrl);
                    MainTabs.SelectedIndex = 2;
                    SetLog($"Opened Trade2 search in Browser tab for '{candidate.DisplayName}'.");
                }
                else
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(candidate.SearchUrl) { UseShellExecute = true });
                }
            }
        }

        private async void BtnQueueBuy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if ((sender as FrameworkElement)?.Tag is CandidateUpgradeResult candidate)
                    await QueueCandidateAsync(candidate);
            }
            catch (Exception ex)
            {
                SetLog($"Queue buy error: {ex.Message}");
            }
        }

        private async Task QueueCandidateAsync(CandidateUpgradeResult candidate, bool isAutoStaged = false)
        {
            if (!candidate.HasHideoutToken)
            {
                SetLog("Cannot queue buy: No hideout_token returned. Log into pathofexile.com in Tab 3 (Trade2 Browser) first!");
                return;
            }

            if (!string.IsNullOrWhiteSpace(candidate.Listing.Id) && _queuedUpgradeItemIds.Contains(candidate.Listing.Id))
                return;

            var opts = ReadUpgradeOptions();
            var order = new MarketBuyOrder
            {
                ItemId = candidate.Listing.Id,
                ItemName = candidate.DisplayName,
                SlotName = candidate.SlotName,
                HideoutToken = candidate.Listing.HideoutToken,
                PoeSessId = _trade2.PoeSessId,
                PriceAmount = candidate.Listing.PriceAmount,
                PriceCurrency = candidate.Listing.PriceCurrency,
                NormalizedPriceEx = candidate.NormalizedPriceEx,
                GoldFee = candidate.GoldFee,
                ExpectedScore = candidate.CandidateScore,
                EquippedScore = candidate.EquippedScore,
                IsAutoStaged = isAutoStaged,
                MaxExaltBudget = opts.MaxExaltBudget ?? 0,
                MaxDivineBudget = opts.MaxDivineBudget ?? -1
            };

            if (!BotBridgeClient.ValidateOrderSafety(order, _snapshot, opts, out string rejectReason))
            {
                SetLog($"Blocked buy order for '{candidate.DisplayName}': {rejectReason}");
                return;
            }

            var (ok, msg) = await _bridge.QueueBuyOrderAsync(order);
            SetLog(msg);
            if (ok)
            {
                if (!string.IsNullOrWhiteSpace(candidate.Listing.Id))
                    _queuedUpgradeItemIds.Add(candidate.Listing.Id);
                GridOrders.ItemsSource = await _bridge.GetOrdersAsync();
            }
            await RefreshLedgerAsync();
        }

        private async Task QueueStagedAlertAsync(StagedUpgradeAlert alert, bool isAutoStaged)
        {
            if (alert == null || !alert.HasHideoutToken)
            {
                SetLog("Cannot queue staged alert: No hideout_token.");
                return;
            }

            if (!string.IsNullOrWhiteSpace(alert.ItemId) && _queuedUpgradeItemIds.Contains(alert.ItemId))
                return;

            var opts = ReadUpgradeOptions();
            var order = new MarketBuyOrder
            {
                ItemId = alert.ItemId,
                ItemName = alert.DisplayName,
                SlotName = alert.SlotName,
                HideoutToken = alert.Listing?.HideoutToken ?? string.Empty,
                PoeSessId = _trade2.PoeSessId,
                PriceAmount = alert.Listing?.PriceAmount ?? alert.NormalizedPriceEx,
                PriceCurrency = alert.Listing?.PriceCurrency ?? "exalted",
                NormalizedPriceEx = alert.NormalizedPriceEx,
                GoldFee = alert.GoldFee,
                ExpectedScore = alert.CandidateScore,
                EquippedScore = alert.EquippedScore,
                IsAutoStaged = isAutoStaged,
                MaxExaltBudget = opts.MaxExaltBudget ?? 0,
                MaxDivineBudget = opts.MaxDivineBudget ?? -1
            };

            if (!BotBridgeClient.ValidateOrderSafety(order, _snapshot, opts, out string rejectReason))
            {
                SetLog($"Blocked staged upgrade '{alert.DisplayName}': {rejectReason}");
                alert.Status = "Blocked";
                return;
            }

            var (ok, msg) = await _bridge.QueueBuyOrderAsync(order);
            SetLog($"[UPGRADE] {msg}");
            if (ok)
            {
                alert.Status = "Queued";
                if (!string.IsNullOrWhiteSpace(alert.ItemId))
                    _queuedUpgradeItemIds.Add(alert.ItemId);
                GridOrders.ItemsSource = await _bridge.GetOrdersAsync();
            }
            await RefreshLedgerAsync();
        }

        private void SetLog(string msg)
        {
            TxtLogLine.Text = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        }

        private FlipGuardrailConfig ReadFlipGuardrails()
        {
            return new FlipGuardrailConfig
            {
                MinMarginPct = double.TryParse(TxtFlipMinMargin.Text, out double m) ? Math.Max(0, m) : 30.0,
                MinProfitEx = double.TryParse(TxtFlipMinProfit.Text, out double p) ? Math.Max(0, p) : 2.0,
                MaxBankrollPct = double.TryParse(TxtFlipMaxBankPct.Text, out double b) ? Math.Clamp(b, 1, 100) : 25.0,
                MaxGoldPerExalt = double.TryParse(TxtFlipMaxGoldPerEx.Text, out double g) ? Math.Max(100, g) : 5000.0,
                GoldReserveFloor = int.TryParse(TxtFlipGoldFloor.Text, out int f) ? Math.Max(0, f) : 30000
            };
        }

        private string GetSelectedLeague()
        {
            return (CmbLeague.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString()
                   ?? (string.IsNullOrWhiteSpace(_snapshot?.League) ? null : _snapshot.League)
                   ?? "Conquerors of Wraeclast";
        }

        private void ChkAutoScanFlips_Changed(object sender, RoutedEventArgs e)
        {
            if (_autoScanTimer == null) return;
            if (ChkAutoScanFlips.IsChecked == true)
                _autoScanTimer.Start();
            else
                _autoScanTimer.Stop();
        }

        private async void BtnScanFlips_Click(object sender, RoutedEventArgs e)
        {
            await RunFlipAndArbitrageScanAsync();
        }

        private async Task RunFlipAndArbitrageScanAsync()
        {
            if (_isSearching) return;
            _isSearching = true;
            BtnScanFlips.IsEnabled = false;
            SetSearchButtonsEnabled(false);

            try
            {
                await SyncCookiesFromWebViewAsync();
                string league = GetSelectedLeague();
                var cfg = ReadFlipGuardrails();

                SetLog($"Refreshing poe2scout/poe.ninja baselines & Faustus spreads for '{league}'...");
                int baselineCount = await _flipScanner.RefreshBaselinesAsync(league, _rates);

                var arbTask = _flipScanner.ScanFaustusArbitrageAsync(league, _rates, _snapshot, cfg);
                var flipTask = _flipScanner.ScanTrade2FlipsAsync(league, _trade2, _rates, _snapshot, cfg, maxTargets: 8);

                await Task.WhenAll(arbTask, flipTask);

                var arbs = await arbTask;
                var flips = await flipTask;

                GridArbitrage.ItemsSource = arbs;
                _flipDeals.Clear();
                foreach (var f in flips)
                    _flipDeals.Add(f);

                int passCount = flips.Count(f => f.PassesGuardrails);
                SetLog($"Baselines={baselineCount} | Flips={flips.Count} ({passCount} pass guardrails) | Faustus Arbitrage={arbs.Count} pairs.");

                var topFlip = flips.FirstOrDefault(f => f.PassesGuardrails);
                if (topFlip != null)
                    NotifyProfitAlert($"[FLIP ALERT] {topFlip.ItemName}: +{topFlip.EstimatedNetProfitEx:0.##} Ex ({topFlip.ProfitMarginPct:0.#}% margin)");
                else if (arbs.FirstOrDefault(a => a.SpreadPct >= 30.0 && a.NetProfitEx >= 2.0) is { } topArb)
                    NotifyProfitAlert($"[FAUSTUS ARB] {topArb.PairDisplay}: {topArb.SpreadPct:0.#}% spread (+{topArb.NetProfitEx:0.##} Ex)");

                if (ChkFullAutoFlip.IsChecked == true)
                {
                    foreach (var deal in flips.Where(f => f.PassesGuardrails && f.HasHideoutToken))
                        await TryAutoQueueFlipAsync(deal);
                }
            }
            catch (Exception ex)
            {
                SetLog($"Flip/Arbitrage scan error: {ex.Message}");
            }
            finally
            {
                _isSearching = false;
                BtnScanFlips.IsEnabled = true;
                SetSearchButtonsEnabled(true);
            }
        }

        private async void BtnToggleLiveSniper_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_liveSniper.IsRunning)
                {
                    await _liveSniper.StopAsync();
                    BtnToggleLiveSniper.Content = "Start Live Sniper";
                    return;
                }

                await SyncCookiesFromWebViewAsync();
                string league = GetSelectedLeague();
                string queryId = TxtLiveQueryId.Text?.Trim() ?? string.Empty;

                await _liveSniper.StartAsync(league, queryId);
                if (_liveSniper.IsRunning)
                    BtnToggleLiveSniper.Content = "Stop Live Sniper";
            }
            catch (Exception ex)
            {
                SetLog($"Live sniper error: {ex.Message}");
            }
        }

        private async Task OnLiveSniperListingsAsync(List<Trade2ListingItem> listings)
        {
            string league = GetSelectedLeague();
            var cfg = ReadFlipGuardrails();
            string searchUrl = !string.IsNullOrWhiteSpace(_liveSniper.ActiveQueryId)
                ? $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(league)}/{Uri.EscapeDataString(_liveSniper.ActiveQueryId)}"
                : string.Empty;

            foreach (var item in listings)
            {
                FlipTarget baseline = null;
                if (!string.IsNullOrWhiteSpace(item.Name) && _flipScanner.Baselines.TryGetValue(item.Name, out var b))
                    baseline = b;

                var deal = _flipScanner.EvaluateListing(
                    item, baseline, _rates, _snapshot, cfg,
                    secondFloorEx: baseline?.BaselineMedianEx ?? 0,
                    thirdFloorEx: baseline?.BaselineMedianEx ?? 0,
                    baselineMedianEx: baseline?.BaselineMedianEx ?? 0,
                    source: "LiveSnipe",
                    searchUrl: searchUrl);

                _flipDeals.Insert(0, deal);
                while (_flipDeals.Count > 200)
                    _flipDeals.RemoveAt(_flipDeals.Count - 1);

                if (deal.PassesGuardrails)
                    NotifyProfitAlert($"[LIVE SNIPE] {deal.ItemName}: +{deal.EstimatedNetProfitEx:0.##} Ex ({deal.ProfitMarginPct:0.#}% margin)");

                if (ChkFullAutoFlip.IsChecked == true && deal.PassesGuardrails && deal.HasHideoutToken)
                    await TryAutoQueueFlipAsync(deal);
            }
        }

        private DateTime _lastAlertUtc = DateTime.MinValue;

        private void NotifyProfitAlert(string summary)
        {
            SetLog(summary);
            if ((DateTime.UtcNow - _lastAlertUtc).TotalSeconds < 5)
                return;
            _lastAlertUtc = DateTime.UtcNow;
            try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
        }

        private async Task TryAutoQueueFlipAsync(FlipOrder deal)
        {
            if (string.IsNullOrWhiteSpace(deal.Listing.Id) || _queuedFlipItemIds.Contains(deal.Listing.Id))
                return;

            var cutoff = DateTime.UtcNow.AddMinutes(-10);
            while (_autoFlipTimestamps.Count > 0 && _autoFlipTimestamps.Peek() < cutoff)
                _autoFlipTimestamps.Dequeue();

            if (_autoFlipTimestamps.Count >= 3)
            {
                SetLog($"Full-Auto safety cap reached (3 flips / 10m) — skipped '{deal.ItemName}'.");
                return;
            }

            _autoFlipTimestamps.Enqueue(DateTime.UtcNow);
            await QueueFlipOrderAsync(deal);
        }

        private void BtnOpenFlipPage_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is FlipOrder deal &&
                !string.IsNullOrWhiteSpace(deal.SearchUrl))
            {
                if (TradeWebView.CoreWebView2 != null)
                {
                    TradeWebView.Source = new Uri(deal.SearchUrl);
                    MainTabs.SelectedIndex = 2;
                }
                else
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(deal.SearchUrl) { UseShellExecute = true });
                }
            }
        }

        private async void BtnQueueFlip_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if ((sender as FrameworkElement)?.Tag is FlipOrder deal)
                    await QueueFlipOrderAsync(deal);
            }
            catch (Exception ex)
            {
                SetLog($"Queue flip error: {ex.Message}");
            }
        }

        private async Task QueueFlipOrderAsync(FlipOrder deal)
        {
            if (!deal.HasHideoutToken)
            {
                SetLog("Cannot queue flip: No hideout_token. Log into pathofexile.com in Tab 3 first!");
                return;
            }

            var cfg = ReadFlipGuardrails();
            var order = new MarketBuyOrder
            {
                ItemId = deal.Listing.Id,
                ItemName = deal.ItemName,
                SlotName = "Flip",
                HideoutToken = deal.Listing.HideoutToken,
                PoeSessId = _trade2.PoeSessId,
                PriceAmount = deal.Listing.PriceAmount,
                PriceCurrency = deal.Listing.PriceCurrency,
                NormalizedPriceEx = deal.BuyPriceEx,
                GoldFee = deal.GoldFee,
                IsFlipOrder = true,
                TargetRelistPriceEx = deal.TargetRelistPriceEx,
                MinProfitEx = cfg.MinProfitEx
            };

            var (ok, msg) = await _bridge.QueueBuyOrderAsync(order);
            SetLog($"[FLIP] {msg}");
            if (ok)
            {
                if (!string.IsNullOrWhiteSpace(deal.Listing.Id))
                    _queuedFlipItemIds.Add(deal.Listing.Id);
                GridOrders.ItemsSource = await _bridge.GetOrdersAsync();
            }
        }

        private async void BtnQueueArbitrage_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if ((sender as FrameworkElement)?.Tag is ArbitrageOrder arb)
                {
                    string status = arb.StatusMessage ?? string.Empty;
                    if (status.Contains("[CRAFT]", StringComparison.OrdinalIgnoreCase) ||
                        status.Contains("Reforge:", StringComparison.OrdinalIgnoreCase) ||
                        status.Contains("Weighted Reforge:", StringComparison.OrdinalIgnoreCase) ||
                        status.Contains("Rune Extraction", StringComparison.OrdinalIgnoreCase))
                    {
                        SetLog($"[ARBITRAGE] Refused to queue non-Faustus crafting/extraction opportunity: {status}");
                        return;
                    }

                    var (ok, msg) = await _bridge.QueueArbitrageOrderAsync(arb);
                    SetLog($"[ARBITRAGE] {msg}");
                    if (ok)
                        await RefreshLedgerAsync();
                }
            }
            catch (Exception ex)
            {
                SetLog($"Queue arbitrage error: {ex.Message}");
            }
        }

        private async void BtnRefreshLedger_Click(object sender, RoutedEventArgs e)
        {
            try { await RefreshLedgerAsync(); }
            catch (Exception ex) { SetLog($"Refresh ledger error: {ex.Message}"); }
        }

        private async Task RefreshLedgerAsync()
        {
            var entries = await _bridge.GetProfitLedgerAsync();
            GridProfitLedger.ItemsSource = entries;
            double totalProfit = entries.Sum(e => e.NetProfitEx);
            long totalGold = entries.Sum(e => (long)e.GoldSpent);
            TxtLedgerSummary.Text = $"Total Net Profit: {totalProfit:0.##} Ex | Total Gold Spent: {totalGold:N0} | Entries: {entries.Count}";
        }
    }
}
