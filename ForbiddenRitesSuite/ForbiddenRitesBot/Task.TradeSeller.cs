using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    public class TradeSellerTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        private enum TradeState
        {
            Idle,
            InviteAndReturnToHideout,
            FetchItemFromStash,
            WaitForBuyerInHideout,
            ExecuteTradeWindow,
            ReturnItemToStash,
            ReturnToMapPortal
        }

        private static TradeWhisperRequest _activeRequest;
        private static TradeState _state = TradeState.Idle;
        private static bool _startedInMap;
        private static int _fetchedItemLocalId;
        private static string _fetchedItemName = string.Empty;
        private static string _fetchedTabName = string.Empty;
        private static bool _sentAckWhisper;
        private static bool _sentInvite;
        private static bool _sentTradeRequest;
        private static bool _placedItemInYourOffer;
        private static string _lastHoveredOtherOfferSignature = string.Empty;
        private static readonly Stopwatch _stateSw = new Stopwatch();
        private static readonly Stopwatch _portalCooldownSw = new Stopwatch();
        private static readonly Stopwatch _busyWhisperThrottleSw = new Stopwatch();

        public static bool HasActiveTrade => _activeRequest != null;

        public string Name => "TradeSellerTask";
        public string Description => "Handles incoming PoE2 trade whispers, portals to Hideout safely, verifies stash price & OtherOffer anti-scam, and completes or dry-runs trades.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public void Start()
        {
            WhisperTradeListener.Reset();
            ResetTradeState();
        }

        public void Stop()
        {
            ResetTradeState();
        }

        public void Tick() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);

        private static void ResetTradeState()
        {
            _activeRequest = null;
            _state = TradeState.Idle;
            _startedInMap = false;
            _fetchedItemLocalId = 0;
            _fetchedItemName = string.Empty;
            _fetchedTabName = string.Empty;
            _sentAckWhisper = false;
            _sentInvite = false;
            _sentTradeRequest = false;
            _placedItemInYourOffer = false;
            _lastHoveredOtherOfferSignature = string.Empty;
            _stateSw.Reset();
            _portalCooldownSw.Reset();
        }

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            var settings = ForbiddenRitesSettings.Instance;
            if (settings.TradeSellerMode == TradeSellerMode.Disabled)
            {
                if (_activeRequest != null)
                    ResetTradeState();
                return false;
            }

            WhisperTradeListener.PollWhispers();

            if (_activeRequest == null)
            {
                if (!WhisperTradeListener.TryDequeue(out var nextReq))
                    return false;

                if (settings.TradeSellerMode == TradeSellerMode.DryRunLogOnly)
                {
                    Log.InfoFormat(
                        "[TradeSellerTask] [DRY-RUN LOG ONLY] Trade whisper from '{0}' for '{1}' ({2} {3} ~= {4:F1} Ex) in tab '{5}' ({6},{7}).",
                        nextReq.BuyerName, nextReq.ItemName, nextReq.ListedAmount, nextReq.CanonicalCurrency,
                        nextReq.EstimatedExaltValue, nextReq.StashTabName, nextReq.Left, nextReq.Top);
                    return false;
                }

                var safety = MapPortalSafetyGuard.CheckCurrentArea();
                if (!safety.IsSafeToPortalOut)
                {
                    if ((DateTime.UtcNow - nextReq.ReceivedAtUtc).TotalSeconds < 25)
                    {
                        WhisperTradeListener.RequeueFront(nextReq);
                    }
                    else
                    {
                        Log.WarnFormat("[TradeSellerTask] Dropping stale whisper from '{0}' ({1}) — unsafe to portal out ({2}).",
                            nextReq.BuyerName, nextReq.ItemName, safety.Reason);
                        if (settings.TradeSellerNaturalReplies &&
                            (!_busyWhisperThrottleSw.IsRunning || _busyWhisperThrottleSw.ElapsedMilliseconds >= 15000))
                        {
                            _busyWhisperThrottleSw.Restart();
                            await WhisperTradeListener.SendWhisperAsync(nextReq.BuyerName, WhisperTradeListener.PickNaturalBusyReply());
                        }
                    }
                    return false;
                }

                _activeRequest = nextReq;
                _state = TradeState.InviteAndReturnToHideout;
                _startedInMap = LokiPoe.CurrentWorldArea?.IsMap == true;
                _fetchedItemLocalId = 0;
                _fetchedItemName = string.Empty;
                _fetchedTabName = nextReq.StashTabName;
                _sentAckWhisper = false;
                _sentInvite = false;
                _sentTradeRequest = false;
                _placedItemInYourOffer = false;
                _lastHoveredOtherOfferSignature = string.Empty;
                _stateSw.Restart();
                _portalCooldownSw.Reset();

                Log.InfoFormat("[TradeSellerTask] Accepted trade request ({0}) from '{1}' for '{2}' ({3} {4}, Tab='{5}' {6},{7}).",
                    settings.TradeSellerMode, _activeRequest.BuyerName, _activeRequest.ItemName,
                    _activeRequest.ListedAmount, _activeRequest.CanonicalCurrency,
                    _activeRequest.StashTabName, _activeRequest.Left, _activeRequest.Top);
            }

            switch (_state)
            {
                case TradeState.InviteAndReturnToHideout:
                    return await HandleInviteAndReturnToHideoutAsync(settings);
                case TradeState.FetchItemFromStash:
                    return await HandleFetchItemFromStashAsync(settings);
                case TradeState.WaitForBuyerInHideout:
                    return await HandleWaitForBuyerInHideoutAsync(settings);
                case TradeState.ExecuteTradeWindow:
                    return await HandleExecuteTradeWindowAsync(settings);
                case TradeState.ReturnItemToStash:
                    return await HandleReturnItemToStashAsync();
                case TradeState.ReturnToMapPortal:
                    return await HandleReturnToMapPortalAsync();
                default:
                    ResetTradeState();
                    return false;
            }
        }

        private async Task<bool> HandleInviteAndReturnToHideoutAsync(ForbiddenRitesSettings settings)
        {
            if (!_sentAckWhisper)
            {
                _sentAckWhisper = true;
                if (settings.TradeSellerNaturalReplies)
                {
                    int eta = LokiPoe.CurrentWorldArea?.IsHideoutArea == true ? 8 : 16;
                    await WhisperTradeListener.SendWhisperAsync(_activeRequest.BuyerName, WhisperTradeListener.PickNaturalAckReply(eta));
                }
            }

            if (!_sentInvite)
            {
                _sentInvite = true;
                await WhisperTradeListener.SendChatCommandAsync($"/invite {_activeRequest.BuyerName}");
                await Coroutine.Sleep(250);
            }

            var area = LokiPoe.CurrentWorldArea;
            if (area != null && area.IsHideoutArea)
            {
                _state = TradeState.FetchItemFromStash;
                _stateSw.Restart();
                return true;
            }

            if (_stateSw.ElapsedMilliseconds > 30000)
            {
                Log.WarnFormat("[TradeSellerTask] Timed out returning to Hideout for '{0}'; aborting trade.", _activeRequest.BuyerName);
                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                ResetTradeState();
                return true;
            }

            if (area != null && area.IsTown)
            {
                if (area.Act <= 3 && !area.Id.Contains("Hideout", StringComparison.OrdinalIgnoreCase) &&
                    !AtlasProgressionService.IsEndgameUnlocked())
                {
                    Log.WarnFormat("[TradeSellerTask] Campaign Act {0} town without Endgame Hideout unlocked; aborting trade with '{1}'.",
                        area.Act, _activeRequest.BuyerName);
                    await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                    ResetTradeState();
                    return true;
                }
                Log.Info("[TradeSellerTask] In town — warping to Hideout via ChatPanel.Commands.hideout(true).");
                LokiPoe.InGameState.ChatPanel.Commands.hideout(true);
                await Coroutine.Sleep(1500);
                return true;
            }

            // In map: look for an existing nearby Portal or open one
            var portal = LokiPoe.ObjectManager.GetObjectsByType<Portal>()
                .Where(p => p != null && p.IsValid && p.IsTargetable && p.Distance <= 45f)
                .OrderBy(p => p.Distance)
                .FirstOrDefault();

            if (portal != null)
            {
                if (portal.Distance > 15f && PlayerMoverManager.Current != null)
                {
                    PlayerMoverManager.Current.MoveTowards(portal.Position);
                    await Coroutine.Sleep(100);
                    return true;
                }

                await Coroutines.InteractWith(portal, false);
                await Coroutine.Sleep(800);
                return true;
            }

            if (!_portalCooldownSw.IsRunning || _portalCooldownSw.ElapsedMilliseconds >= 4500)
            {
                _portalCooldownSw.Restart();
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                await Coroutines.FinishCurrentAction(true);
                await Coroutine.Sleep(120);
                LokiPoe.InGameState.OpenPortal();
                await Coroutine.Sleep(600);
            }
            else
            {
                await Coroutine.Sleep(120);
            }

            return true;
        }

        private async Task<bool> HandleFetchItemFromStashAsync(ForbiddenRitesSettings settings)
        {
            if (_stateSw.ElapsedMilliseconds > 25000)
            {
                Log.WarnFormat("[TradeSellerTask] Timed out fetching '{0}' from stash; aborting trade.", _activeRequest.ItemName);
                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = _startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle;
                if (_state == TradeState.Idle) ResetTradeState();
                else _stateSw.Restart();
                return true;
            }

            if (!LokiPoe.InGameState.StashUi.IsOpened)
            {
                var stash = LokiPoe.ObjectManager.GetObjectsByType<Stash>()
                    .Where(s => s != null && s.IsValid && s.IsTargetable)
                    .OrderBy(s => s.Distance)
                    .FirstOrDefault();

                if (stash == null)
                {
                    await Coroutine.Sleep(250);
                    return true;
                }

                if (stash.Distance > 16f && PlayerMoverManager.Current != null)
                {
                    PlayerMoverManager.Current.MoveTowards(stash.Position);
                    await Coroutine.Sleep(100);
                    return true;
                }

                await Coroutines.InteractWith(stash, false);
                await Coroutine.Sleep(350);
                return true;
            }

            // Switch to target stash tab
            string currentTabName = LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(_activeRequest.StashTabName) &&
                !string.Equals(currentTabName.Trim(), _activeRequest.StashTabName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                var tabCtrl = LokiPoe.InGameState.StashUi.TabControl;
                if (tabCtrl != null)
                {
                    var swRes = tabCtrl.SwitchToTabMouse(_activeRequest.StashTabName);
                    if (swRes != DreamPoeBot.Loki.Game.SwitchToTabResult.None)
                        tabCtrl.SwitchToTabKeyboard(_activeRequest.StashTabName);
                }
                await Coroutine.Sleep(350);
                return true;
            }

            // Locate item by (left - 1, top - 1) in Normal/Quad tabs, fallback to AllItems name match
            int targetX = Math.Max(0, _activeRequest.Left - 1);
            int targetY = Math.Max(0, _activeRequest.Top - 1);
            Item targetItem = null;
            try
            {
                targetItem = LokiPoe.InGameState.StashUi.InventoryControl?.Inventory?.Items?
                    .FirstOrDefault(i => i != null && i.IsValid &&
                                         i.LocationTopLeft.X == targetX &&
                                         i.LocationTopLeft.Y == targetY);
            }
            catch { }

            if (targetItem == null)
            {
                Log.WarnFormat("[TradeSellerTask] Could not find '{0}' in tab '{1}' at ({2},{3}); aborting trade (cross-tab fallback disabled).",
                    _activeRequest.ItemName, _activeRequest.StashTabName, targetX, targetY);
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 250, 2, "TradeSeller.ItemNotFound");
                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = _startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle;
                if (_state == TradeState.Idle) ResetTradeState();
                else _stateSw.Restart();
                return true;
            }

            // Verify item.DisplayNote / StashTabInfo.DisplayName price against whispered offer (reject underpays)
            string tabDisplayName = LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName ?? string.Empty;
            string itemDisplayNote = string.Empty;
            try { itemDisplayNote = targetItem.DisplayNote ?? string.Empty; } catch { }

            if (!VerifyListedPriceMatchesOffer(itemDisplayNote, tabDisplayName, _activeRequest.CanonicalCurrency, _activeRequest.ListedAmount, out string priceFailReason))
            {
                Log.WarnFormat("[TradeSellerTask] Rejecting underpay/mismatch from '{0}' for '{1}': {2}",
                    _activeRequest.BuyerName, _activeRequest.ItemName, priceFailReason);
                if (settings.TradeSellerNaturalReplies)
                    await WhisperTradeListener.SendWhisperAsync(_activeRequest.BuyerName, WhisperTradeListener.PickNaturalPriceMismatchReply());
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 250, 2, "TradeSeller.PriceMismatch");
                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = _startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle;
                if (_state == TradeState.Idle) ResetTradeState();
                else _stateSw.Restart();
                return true;
            }

            _fetchedItemName = targetItem.FullName ?? targetItem.Name ?? _activeRequest.ItemName;
            string targetBaseName = targetItem.Name ?? string.Empty;
            int targetStashLocalId = targetItem.LocalId;
            var preMoveLocalIds = new HashSet<int>(
                (LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items ?? Enumerable.Empty<Item>())
                    .Where(i => i != null && i.IsValid)
                    .Select(i => i.LocalId));

            var stashInvCtrl = LokiPoe.InGameState.StashUi.InventoryControl;
            if (stashInvCtrl == null)
            {
                Log.WarnFormat("[TradeSellerTask] StashUi.InventoryControl is null (specialty tab?); aborting trade for '{0}'.", _fetchedItemName);
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 250, 2, "TradeSeller.NullStashInvCtrl");
                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = _startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle;
                if (_state == TradeState.Idle) ResetTradeState();
                else _stateSw.Restart();
                return true;
            }

            var fmRes = stashInvCtrl.FastMove(targetStashLocalId);
            await Coroutine.Sleep(300);

            var mainItemsAfterMove = (LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items ?? Enumerable.Empty<Item>())
                .Where(i => i != null && i.IsValid)
                .ToList();

            var invItem = mainItemsAfterMove.FirstOrDefault(i =>
                              !preMoveLocalIds.Contains(i.LocalId) &&
                              (string.Equals(i.FullName, _fetchedItemName, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(i.Name, targetBaseName, StringComparison.OrdinalIgnoreCase)))
                          ?? mainItemsAfterMove.FirstOrDefault(i =>
                              !preMoveLocalIds.Contains(i.LocalId));

            if (invItem == null)
            {
                Log.WarnFormat("[TradeSellerTask] FastMove from stash did not place '{0}' in main inventory (result={1}); aborting.", _fetchedItemName, fmRes);
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 250, 2, "TradeSeller.FastMoveFail");
                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = _startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle;
                if (_state == TradeState.Idle) ResetTradeState();
                else _stateSw.Restart();
                return true;
            }

            _fetchedItemLocalId = invItem.LocalId;
            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 250, 2, "TradeSeller.CloseAfterFetch");

            _state = TradeState.WaitForBuyerInHideout;
            _stateSw.Restart();
            return true;
        }

        private async Task<bool> HandleWaitForBuyerInHideoutAsync(ForbiddenRitesSettings settings)
        {
            int timeoutMs = Math.Clamp(settings.TradeSellerBuyerTimeoutSeconds, 10, 300) * 1000;
            if (_stateSw.ElapsedMilliseconds >= timeoutMs)
            {
                Log.WarnFormat("[TradeSellerTask] Buyer '{0}' did not arrive in Hideout within {1}s; kicking and returning item to stash.",
                    _activeRequest.BuyerName, settings.TradeSellerBuyerTimeoutSeconds);
                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = TradeState.ReturnItemToStash;
                _stateSw.Restart();
                return true;
            }

            if (LokiPoe.InGameState.TradeUi.IsOpened)
            {
                _state = TradeState.ExecuteTradeWindow;
                _stateSw.Restart();
                return true;
            }

            bool buyerInHideout = IsBuyerInHideout(_activeRequest.BuyerName);
            if (!buyerInHideout)
            {
                await Coroutine.Sleep(350);
                return true;
            }

            if (!_sentTradeRequest)
            {
                _sentTradeRequest = true;
                Log.InfoFormat("[TradeSellerTask] Buyer '{0}' is in Hideout — sending /tradewith {0}.", _activeRequest.BuyerName);
                await WhisperTradeListener.SendChatCommandAsync($"/tradewith {_activeRequest.BuyerName}");
                _state = TradeState.ExecuteTradeWindow;
                _stateSw.Restart();
                return true;
            }

            await Coroutine.Sleep(250);
            return true;
        }

        private async Task<bool> HandleExecuteTradeWindowAsync(ForbiddenRitesSettings settings)
        {
            int timeoutMs = Math.Clamp(settings.TradeSellerBuyerTimeoutSeconds, 10, 300) * 1000;
            if (!LokiPoe.InGameState.TradeUi.IsOpened)
            {
                if (_stateSw.ElapsedMilliseconds > Math.Min(15000, timeoutMs))
                {
                    Log.WarnFormat("[TradeSellerTask] TradeUi did not open for '{0}'; kicking and returning item to stash.", _activeRequest.BuyerName);
                    await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                    _state = TradeState.ReturnItemToStash;
                    _stateSw.Restart();
                    return true;
                }

                if (_stateSw.ElapsedMilliseconds > 6000 && _sentTradeRequest)
                {
                    _sentTradeRequest = false;
                    await WhisperTradeListener.SendChatCommandAsync($"/tradewith {_activeRequest.BuyerName}");
                }

                await Coroutine.Sleep(300);
                return true;
            }

            var tradeCtrl = LokiPoe.InGameState.TradeUi.TradeControl;
            if (tradeCtrl == null)
            {
                await Coroutine.Sleep(200);
                return true;
            }

            // Place our item into YourOffer
            if (!_placedItemInYourOffer)
            {
                var mainInv = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                var invItem = mainInv?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid && i.LocalId == _fetchedItemLocalId)
                              ?? mainInv?.Inventory?.Items?.FirstOrDefault(i => i != null && i.IsValid &&
                                  string.Equals(i.FullName ?? i.Name, _fetchedItemName, StringComparison.OrdinalIgnoreCase));

                if (invItem != null)
                {
                    mainInv.FastMove(invItem.LocalId);
                    await Coroutine.Sleep(300);
                }

                bool inYourOffer = tradeCtrl.InventoryControl_YourOffer?.Inventory?.Items?
                    .Any(i => i != null && i.IsValid) == true;
                if (inYourOffer)
                {
                    _placedItemInYourOffer = true;
                }
                else if (_stateSw.ElapsedMilliseconds > 10000)
                {
                    Log.WarnFormat("[TradeSellerTask] Failed to place '{0}' in YourOffer; cancelling.", _fetchedItemName);
                    tradeCtrl.Cancel(true);
                    await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                    _state = TradeState.ReturnItemToStash;
                    _stateSw.Restart();
                }
                return true;
            }

            // Hover-verify all items in OtherOffer only when items are present and the offer signature changed
            var otherOfferCtrl = tradeCtrl.InventoryControl_OtherOffer;
            if (otherOfferCtrl != null)
            {
                var rawOtherItems = (otherOfferCtrl.Inventory?.Items ?? Enumerable.Empty<Item>())
                    .Where(i => i != null && i.IsValid)
                    .OrderBy(i => i.LocationTopLeft.Y)
                    .ThenBy(i => i.LocationTopLeft.X)
                    .ToList();

                string sig = rawOtherItems.Count == 0
                    ? string.Empty
                    : string.Join("|", rawOtherItems.Select(i => $"{i.LocalId}:{i.Name}:{i.StackCount}"));

                if (rawOtherItems.Count > 0 && !string.Equals(sig, _lastHoveredOtherOfferSignature, StringComparison.Ordinal))
                {
                    otherOfferCtrl.ViewItemsInInventory((inv, it) => true, () => !LokiPoe.InGameState.TradeUi.IsOpened);
                    _lastHoveredOtherOfferSignature = sig;
                    await Coroutine.Sleep(200);
                }
            }

            if (!LokiPoe.InGameState.TradeUi.IsOpened)
            {
                // Trade closed externally (buyer cancelled or completed)
                bool stillInInventory = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items?
                    .Any(i => i != null && i.IsValid && i.LocalId == _fetchedItemLocalId) == true;
                if (!string.IsNullOrWhiteSpace(_activeRequest?.BuyerName))
                    await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = stillInInventory ? TradeState.ReturnItemToStash : (_startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle);
                if (_state == TradeState.Idle) ResetTradeState();
                else _stateSw.Restart();
                return true;
            }

            var otherItems = (otherOfferCtrl?.Inventory?.Items ?? Enumerable.Empty<Item>())
                .Where(i => i != null && i.IsValid)
                .Select(i => (i.Name ?? i.FullName ?? string.Empty, Math.Max(1, i.StackCount)))
                .ToList();

            bool offerValid = VerifyOtherOfferItems(
                otherItems,
                _activeRequest.CanonicalCurrency,
                _activeRequest.ListedAmount,
                out string verifyFailReason);

            if (settings.TradeSellerMode == TradeSellerMode.DryRunStageVerify)
            {
                if (!offerValid && otherItems.Count == 0 && _stateSw.ElapsedMilliseconds < timeoutMs)
                {
                    await Coroutine.Sleep(250);
                    return true;
                }
                if (offerValid)
                {
                    Log.InfoFormat("[TradeSellerTask] [DRY-RUN PASS] Verified OtherOffer for '{0}': {1} {2} from '{3}'. Cancelling and returning item to stash.",
                        _activeRequest.ItemName, _activeRequest.ListedAmount, _activeRequest.CanonicalCurrency, _activeRequest.BuyerName);
                }
                else
                {
                    Log.WarnFormat("[TradeSellerTask] [DRY-RUN FAIL] OtherOffer mismatch for '{0}' from '{1}': {2}. Cancelling and returning item to stash.",
                        _activeRequest.ItemName, _activeRequest.BuyerName, verifyFailReason);
                }

                tradeCtrl.Cancel(true);
                await Coroutine.Sleep(300);
                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = TradeState.ReturnItemToStash;
                _stateSw.Restart();
                return true;
            }

            // LiveAutoAccept mode
            if (!offerValid || !tradeCtrl.OtherAcceptedTheOffert)
            {
                if (_stateSw.ElapsedMilliseconds >= timeoutMs)
                {
                    Log.WarnFormat("[TradeSellerTask] Trade window timed out waiting for valid offer/accept from '{0}' ({1}). Cancelling.",
                        _activeRequest.BuyerName, offerValid ? "Buyer did not accept" : verifyFailReason);
                    tradeCtrl.Cancel(true);
                    await Coroutine.Sleep(300);
                    await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                    _state = TradeState.ReturnItemToStash;
                    _stateSw.Restart();
                }
                else
                {
                    await Coroutine.Sleep(250);
                }
                return true;
            }

            // Re-verify OtherOffer immediately before Accept(true) to prevent last-millisecond currency swap scams
            var finalItems = (otherOfferCtrl?.Inventory?.Items ?? Enumerable.Empty<Item>())
                .Where(i => i != null && i.IsValid)
                .Select(i => (i.Name ?? i.FullName ?? string.Empty, Math.Max(1, i.StackCount)))
                .ToList();

            if (!VerifyOtherOfferItems(finalItems, _activeRequest.CanonicalCurrency, _activeRequest.ListedAmount, out string finalFail))
            {
                Log.WarnFormat("[TradeSellerTask] [ANTI-SCAM] Final OtherOffer re-verify failed before Accept(true): {0}. Cancelling!", finalFail);
                tradeCtrl.Cancel(true);
                await Coroutine.Sleep(300);
                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = TradeState.ReturnItemToStash;
                _stateSw.Restart();
                return true;
            }

            Log.InfoFormat("[TradeSellerTask] Accepting trade with '{0}' for '{1}' ({2} {3}).",
                _activeRequest.BuyerName, _activeRequest.ItemName, _activeRequest.ListedAmount, _activeRequest.CanonicalCurrency);
            tradeCtrl.Accept(true);
            await Coroutine.Sleep(600);

            if (!LokiPoe.InGameState.TradeUi.IsOpened)
            {
                if (settings.TradeSellerNaturalReplies)
                    await WhisperTradeListener.SendWhisperAsync(_activeRequest.BuyerName, WhisperTradeListener.PickNaturalThankYouReply());

                await WhisperTradeListener.SendChatCommandAsync($"/kick {_activeRequest.BuyerName}");
                _state = _startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle;
                if (_state == TradeState.Idle) ResetTradeState();
                else _stateSw.Restart();
            }

            return true;
        }

        private async Task<bool> HandleReturnItemToStashAsync()
        {
            if (_stateSw.ElapsedMilliseconds > 20000)
            {
                Log.WarnFormat("[TradeSellerTask] Timed out returning '{0}' to stash.", _fetchedItemName);
                _state = _startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle;
                if (_state == TradeState.Idle) ResetTradeState();
                else _stateSw.Restart();
                return true;
            }

            var mainInvItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items;
            var invItem = mainInvItems?.FirstOrDefault(i => i != null && i.IsValid && i.LocalId == _fetchedItemLocalId)
                          ?? mainInvItems?.FirstOrDefault(i => i != null && i.IsValid &&
                              !string.IsNullOrWhiteSpace(_fetchedItemName) &&
                              string.Equals(i.FullName ?? i.Name, _fetchedItemName, StringComparison.OrdinalIgnoreCase));

            if (invItem == null)
            {
                _state = _startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle;
                if (_state == TradeState.Idle) ResetTradeState();
                else _stateSw.Restart();
                return true;
            }

            if (!LokiPoe.InGameState.StashUi.IsOpened)
            {
                var stash = LokiPoe.ObjectManager.GetObjectsByType<Stash>()
                    .Where(s => s != null && s.IsValid && s.IsTargetable)
                    .OrderBy(s => s.Distance)
                    .FirstOrDefault();

                if (stash == null)
                {
                    await Coroutine.Sleep(250);
                    return true;
                }

                if (stash.Distance > 16f && PlayerMoverManager.Current != null)
                {
                    PlayerMoverManager.Current.MoveTowards(stash.Position);
                    await Coroutine.Sleep(100);
                    return true;
                }

                await Coroutines.InteractWith(stash, false);
                await Coroutine.Sleep(350);
                return true;
            }

            string currentTabName = LokiPoe.InGameState.StashUi.StashTabInfo?.DisplayName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(_fetchedTabName) &&
                !string.Equals(currentTabName.Trim(), _fetchedTabName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                var tabCtrl = LokiPoe.InGameState.StashUi.TabControl;
                if (tabCtrl != null)
                {
                    var swRes = tabCtrl.SwitchToTabMouse(_fetchedTabName);
                    if (swRes != DreamPoeBot.Loki.Game.SwitchToTabResult.None)
                        tabCtrl.SwitchToTabKeyboard(_fetchedTabName);
                }
                await Coroutine.Sleep(350);
                return true;
            }

            LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.FastMove(invItem.LocalId);
            await Coroutine.Sleep(300);
            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.StashUi.IsOpened, 250, 2, "TradeSeller.CloseAfterReturn");

            _state = _startedInMap ? TradeState.ReturnToMapPortal : TradeState.Idle;
            if (_state == TradeState.Idle) ResetTradeState();
            else _stateSw.Restart();
            return true;
        }

        private async Task<bool> HandleReturnToMapPortalAsync()
        {
            if (LokiPoe.CurrentWorldArea?.IsMap == true || !MapDeviceTask.IsMapOpenedAndUnfinished)
            {
                ResetTradeState();
                return true;
            }

            if (_stateSw.ElapsedMilliseconds > 25000)
            {
                Log.Warn("[TradeSellerTask] Timed out re-entering map portal after trade.");
                ResetTradeState();
                return true;
            }

            var portal = MapDeviceTask.FindActiveUncompletedMapPortal(allowCompletedSuffixForUnfinishedMap: true);
            if (portal == null)
            {
                await Coroutine.Sleep(300);
                return true;
            }

            if (portal.Distance > 15f && PlayerMoverManager.Current != null)
            {
                PlayerMoverManager.Current.MoveTowards(portal.Position);
                await Coroutine.Sleep(100);
                return true;
            }

            await Coroutines.InteractWith(portal, false);
            await Coroutine.Sleep(800);
            if (LokiPoe.CurrentWorldArea?.IsMap == true)
                ResetTradeState();

            return true;
        }

        private static bool IsBuyerInHideout(string buyerName)
        {
            if (string.IsNullOrWhiteSpace(buyerName))
                return false;

            try
            {
                if (LokiPoe.InGameState.PartyHud.IsInSameZone(buyerName))
                    return true;
            }
            catch { }

            try
            {
                return LokiPoe.ObjectManager.GetObjectsByType<Player>()
                    .Any(p => p != null && p.IsValid &&
                              string.Equals(p.Name?.Trim(), buyerName.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        public static bool VerifyOtherOfferItems(
            IEnumerable<(string Name, int StackCount)> otherItems,
            string expectedCanonicalCurrency,
            double expectedAmount,
            out string failureReason)
        {
            failureReason = string.Empty;
            if (string.IsNullOrWhiteSpace(expectedCanonicalCurrency) || expectedAmount <= 0)
            {
                failureReason = "Invalid expected currency or amount";
                return false;
            }

            var list = otherItems?.ToList() ?? new List<(string Name, int StackCount)>();
            if (list.Count == 0)
            {
                failureReason = "OtherOffer is empty";
                return false;
            }

            bool isFractional = Math.Abs(expectedAmount - Math.Round(expectedAmount)) > 1e-6;
            bool allowExaltChange = isFractional &&
                                    !string.Equals(expectedCanonicalCurrency, "Exalted Orb", StringComparison.OrdinalIgnoreCase);
            double expectedEx = allowExaltChange
                ? WhisperTradeListener.EstimateWhisperExaltValue(expectedAmount, expectedCanonicalCurrency)
                : 0.0;
            double totalEx = 0.0;
            int totalStack = 0;

            foreach (var (name, stackCount) in list)
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    failureReason = "Unnamed item in OtherOffer";
                    return false;
                }

                string normalized = WhisperTradeListener.NormalizeTradeCurrencyName(name);
                bool matchesExpected = string.Equals(normalized, expectedCanonicalCurrency, StringComparison.OrdinalIgnoreCase) ||
                                       string.Equals(name.Trim(), expectedCanonicalCurrency, StringComparison.OrdinalIgnoreCase);
                bool isExaltChange = allowExaltChange &&
                                     string.Equals(normalized, "Exalted Orb", StringComparison.OrdinalIgnoreCase);
                if (!matchesExpected && !isExaltChange)
                {
                    failureReason = $"Unexpected item '{name}' in OtherOffer (expected '{expectedCanonicalCurrency}')";
                    return false;
                }

                int amt = Math.Max(1, stackCount);
                if (matchesExpected)
                    totalStack += amt;
                if (allowExaltChange)
                    totalEx += WhisperTradeListener.EstimateWhisperExaltValue(amt, normalized);
            }

            if (allowExaltChange)
            {
                if (totalEx + 0.05 < expectedEx * 0.99)
                {
                    failureReason = $"Insufficient mixed currency value: ~{totalEx:F1} Ex < ~{expectedEx:F1} Ex ({expectedAmount} {expectedCanonicalCurrency})";
                    return false;
                }
                return true;
            }

            int requiredAmount = (int)Math.Ceiling(expectedAmount - 1e-6);
            if (totalStack < requiredAmount)
            {
                failureReason = $"Insufficient stack total: {totalStack} < {requiredAmount} {expectedCanonicalCurrency}";
                return false;
            }

            return true;
        }

        private static readonly HashSet<string> KnownTradeCurrencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Exalted Orb", "Divine Orb", "Chaos Orb", "Regal Orb", "Orb of Alchemy",
            "Vaal Orb", "Orb of Annulment", "Orb of Chance", "Mirror of Kalandra",
            "Greater Exalted Orb", "Perfect Exalted Orb", "Greater Chaos Orb", "Perfect Chaos Orb"
        };

        private static readonly Regex PriceTagRegex = new Regex(
            @"~(?:b/o|price)\s+(?<amount>\d+(?:\.\d+)?)\s+(?<currency>(?:greater|perfect)\s+(?:exalted|chaos)\s+orb|orb\s+of\s+(?:alchemy|annulment|chance)|mirror\s+of\s+kalandra|(?:exalted|divine|chaos|regal|alchemy|vaal|annul|chance|mirror)(?:\s+orbs?)?|[a-zA-Z\-]+)\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static bool VerifyListedPriceMatchesOffer(
            string itemDisplayNote,
            string stashTabDisplayName,
            string whisperedCanonicalCurrency,
            double whisperedAmount,
            out string failureReason)
        {
            failureReason = string.Empty;
            Match match = !string.IsNullOrWhiteSpace(itemDisplayNote)
                ? PriceTagRegex.Match(itemDisplayNote)
                : Match.Empty;

            if (!match.Success && !string.IsNullOrWhiteSpace(stashTabDisplayName))
                match = PriceTagRegex.Match(stashTabDisplayName);

            if (!match.Success)
            {
                failureReason = "Untagged item/tab (no ~b/o or ~price tag); failing closed.";
                return false;
            }

            if (!double.TryParse(match.Groups["amount"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double listedAmount) || listedAmount <= 0)
            {
                failureReason = $"Invalid listed price amount '{match.Groups["amount"].Value}'";
                return false;
            }

            string rawListedCur = match.Groups["currency"].Value.Trim();
            string listedCurrency = WhisperTradeListener.NormalizeTradeCurrencyName(rawListedCur);
            if (!KnownTradeCurrencies.Contains(listedCurrency))
            {
                failureReason = $"Unrecognized listed currency '{rawListedCur}'; failing closed.";
                return false;
            }
            if (!KnownTradeCurrencies.Contains(whisperedCanonicalCurrency))
            {
                failureReason = $"Unrecognized offered currency '{whisperedCanonicalCurrency}'; failing closed.";
                return false;
            }
            double listedEx = WhisperTradeListener.EstimateWhisperExaltValue(listedAmount, listedCurrency);
            double offeredEx = WhisperTradeListener.EstimateWhisperExaltValue(whisperedAmount, whisperedCanonicalCurrency);

            if (offeredEx + 0.01 < listedEx * 0.99)
            {
                failureReason = $"Offered {whisperedAmount} {whisperedCanonicalCurrency} (~{offeredEx:F1} Ex) < Listed {listedAmount} {listedCurrency} (~{listedEx:F1} Ex)";
                return false;
            }

            return true;
        }
    }
}
