---
trigger: model_decision
description: Guardrails for PoE2 Trade2 API queries, ForbiddenRitesMarketApp flipping/arbitrage, and Poe2MarketAndMerchantEngine execution.
---

# PoE2 Trade2 Flipping & Arbitrage Guardrails

Apply these rules whenever modifying or running `ForbiddenRitesMarketApp`, `MarketBridgeService`, `Poe2MarketAndMerchantEngine`, or Trade2 API scripts:

1. **Dual-Mode `/api/trade2` Query Complexity**:
   - Unauthenticated `POST /api/trade2/search/poe2/{league}` rejects `>= 3`-stat `"type": "weight"` queries with `HTTP 400: Query is too complex`.
   - Use `"type": "weight"` (`sort: {"statgroup.0": "desc"}`) **only** when authenticated (`POESESSID`), with automatic fallback to a **lean 2-filter `"type": "and"`** query on `HTTP 400` or when unauthenticated.
   - Always include `"status": {"option": "securable"}`, `"price": {"option": "exalted", "max": ...}`, `"fee": {"max": ...}`, `"rarity": {"option": "rare"}` for rare gear searches (never `"nonunique"`, which lets 2-mod Magic items crowd results). Keep `"collapse": {"option": "true"}` and `"corrupted": {"option": "false"}` for `/api/trade2` API queries **only** — omit `"collapse"` and `"mirrored"` from generated browser URLs so Trade2's frontend does not throw `Failed to load search state`.
   - When encoding GZIP-Base64 browser URLs (`/trade2/search/poe2/{league}/{H4sI...}`), always encode the **unwrapped** inner `query` object (`{"status": ..., "stats": [...], "filters": {...}}`) — never the outer `{"query": ..., "sort": ...}` `POST /api/trade2/search` wrapper, which causes Trade2's frontend to show `Failed to load search state`.
   - Never make a second `/api/trade2` API call just to generate a non-collapsed browser URL; use `Search-Poe2Trade2.py`'s local `browser_url` output or `pob-redux`'s `weighted_trade_link` (`0` API calls). Check `http://127.0.0.1:17890/api/session/status` before running multi-slot scans so `--weight` routes through `ForbiddenRitesMarketApp`.
   - Use `equipment_filters` (`es`, `spirit`, `rune_sockets`) whenever a slot requires a minimum defence, Spirit, or socket floor.
   - Omit `str`/`dex`/`int` from `req_filters` on `accessory.*` categories.

2. **Conservative Flipping & Gold Caps**:
   - Enforce `MinMarginPct >= 30%`, `MinProfitEx >= 2.0`, `MaxBankrollPct <= 25%` of total `ExaltedOrbs`, `GoldReserveFloor >= 30,000`, and `MaxGoldPerExalt <= 5,000`.
   - Never value an item from its single lowest listing; validate resale floor using the `2nd/3rd` lowest `securable` listing or `poe2scout` / `poe.ninja` median to filter bait/price-fixer listings.

3. **Faustus Maker-Side Only**:
   - Never execute blind **Taker** triangular currency arbitrage (spreads lose `~35%+`). Only place **Maker-side** limit orders at best bid/ask on high-volume pairs (`data.aurecueil.uk/poe2/current.json`).

4. **Anti-Landmine Verification (`NPCBuyWindowUi`)**:
   - Before calling `FastMove` in a seller hideout, always verify `DoesCostMatchOrder` (`GetItemCost` currency and amount match the queued `MarketBuyOrder`) to block identical-item bait-stacking scams.

5. **Closed-Loop PoB2 Upgrade Verification (`pob-redux` + `Search-Poe2Trade2.py --sim-pob2`)**:
   - Whenever searching for character gear upgrades, sync live character state (`Invoke-McpEval.ps1`) and simulate top `securable` candidates in `pob-redux` (`http://127.0.0.1:7315/mcp` via `checkpoint` → `equip_item_raw` → `build_summary` → `rollback`) before recommending or buying.
   - Never rely solely on `optimise_gear` (which skips Unique slots); explicitly test low-level leveling Uniques (`Body Armour`, `Boots`) against rare Trade2 upgrades.
   - Present simulated `pob_delta` (`MinionDPS`/`CombinedDPS`, `TotalEHP`, `Spirit`, `Resists`), price, and Gold fee, and confirm with the user before purchasing.

6. **In-Game `CurrencyExchangeUi.MarketRatios` & Gold-Fee Contracts**:
   - `LokiPoe.InGameState.CurrencyExchangeUi.MarketRatios` returns **both** Ask orders (top, ascending `IHave/IWant` up to `IsConsolidatedStock`) and Bid orders (bottom, descending `IHave/IWant` after `IsConsolidatedStock` or a `>10%` drop) in a single read. Always skip `Stock < 5` dust/bait orders to locate the real Blocking Order, and use `SwapCurrencies()` when Bid depth is empty or scanning two-way core currency pairs (`Divine`/`Chaos`/`Exalted`).
   - Enforce `CurrencyExchangeUi`'s `10`-active-order cap before calling `LockAndPlaceOrder()`, and check its `bool` return value before marking a `CurrencyArbitrageOrder` completed.
   - Calculate PoE2 Currency Exchange Gold fees per unit of **requested (`IWant`)** currency via `CurrencyExchangeGoldFeeService` (`ForbiddenRitesMarketApp/Data/CurrencyExchangeGoldFees.json`, 687 exact `poe2db.tw/us/Currency_Exchange` fees), falling back to the inline heuristic (`120`/Exalt, `160`/Chaos, `800`/Divine, `1000`/Chance, `1`/Wisdom) for unlisted items.

7. **Whisper-Trade (`TradeSellerTask` / `WhisperTradeListener`) & Portal-Safety Contracts**:
   - **Map-Portal Safety (`MapPortalSafetyGuard`)**: In PoE2, entering/exiting your own Town Portal is free — only **deaths** consume map attempts (`initialAttempts = hasPinnacle1Portal ? 1 : Math.Max(1, 6 + MapContainsPosPortals)`). Never portal out mid-map if `remainingAttempts < 1`, `CanOpenTownPortal == false`, `MapDisablePortalUse != 0`, `DisablePlayerPortals != 0`, `AnyHostileWithin(55f)`, or inside Boss arenas, Trials (`Sekhemas`/`Chaos`), Abyss Depths, or Delirium sprints.
   - **`ChatPanel.Messages` Ring Buffer & Dual Regex**: `ChatPanel.CurrentChatLines` is 0-based while `Messages.Count` is 1-based, and PoE2's fixed-capacity chat evicts index `0` while keeping `Count` constant. Always seed & check `SeenMessageHashes` (`MessageHash`) + tail hash, and match both PoE2 trade whisper formats (with `in <league> (...)` and league-less `in stash tab "..." (stash position: ...)`).
   - **`TradeUi` Anti-Scam & `ViewItemsInInventory` Stop Predicate**: `InventoryControlWrapper.ViewItemsInInventory(del, workDone)` aborts when `workDone()` returns `true` — pass `() => !TradeUi.IsOpened`. Track `OtherOffer` item signatures to avoid `250ms` hover spam, snapshot `InventorySlot.Main` `LocalId`s + `targetItem.Name` *before* `FastMove`, fall back to `StashTabInfo.DisplayName` when `item.DisplayNote` lacks `~b/o`/`~price`, and re-verify `OtherOffer` immediately before `TradeControl.Accept(true)`. Default `TradeSellerMode` to `DryRunLogOnly` → `DryRunStageVerify` before `LiveAutoAccept`.

8. **Trade2 Rate-Limit Storm & Tier-3 Proxy Safety Contracts (`ForbiddenRitesMarketApp` + `Poe2MarketAndMerchantEngine`)**:
   - **Serialize & Space All Trade2 Calls (`Trade2RateLimiter`)**: Guard `TryAcquireTurnAsync` with a `SemaphoreSlim(1, 1)` turn gate and `>= 1.8s` minimum inter-request spacing (`MinSpacingSeconds`) so concurrent callers never burst before the first GGG response populates rate-limit buckets.
   - **Client Timeout Must Exceed Limiter Fast-Fail**: Keep `Tier3ProxyHttpClient.Timeout` (`8.0s`) strictly greater than `Trade2Client.PriceCheckItemAsync`'s `ExecuteSearchAsync` fast-fail wait (`2.5s`) so the bot never cancels an in-flight proxy call and orphans a GGG hit.
   - **Negative-Cache, Per-Visit Cap & Conservative Background Scans**: Negative-cache 429/HTTP/0-listing Tier-3 responses in `Tier3PriceCache`, cap `ProcessAngeMerchantUiAsync` to `MaxTier3ChecksPerVisit = 3` per Hideout visit (with `>= 2.0s` spacing), cap Rare price-check fallbacks to `2` searches (`trimmedFilters.Count`, `0`), and default `ChkAutoScanFlips` to `IsChecked="False"` (`5m` interval).
