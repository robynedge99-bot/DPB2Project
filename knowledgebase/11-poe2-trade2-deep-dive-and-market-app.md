# Path of Exile 2 Trade2 Deep Dive & `ForbiddenRitesMarketApp` Architecture

## 1. How `https://www.pathofexile.com/trade2` Works Under the Hood

### 1.1 Core Endpoints (Empirically Verified)
| Endpoint | Method | Auth Required | Purpose |
| :--- | :--- | :--- | :--- |
| `/api/trade2/data/leagues` | `GET` | No | Active PoE2 realms & leagues (`Forbidden Rites`, `Runes of Aldur`, `Standard`, HC variants) |
| `/api/trade2/data/stats` | `GET` | No | All Trade2 stat filter IDs (`explicit`, `implicit`, `enchant`, `rune`, `desecrated`, `pseudo`) |
| `/api/trade2/search/poe2/{league}` | `POST` | Optional (`POESESSID`) | Executes JSON query; returns `id` (which is also the stateless GZIP-Base64 `H4sI...` hash), `complexity`, and up to 100 `result` item IDs |
| `/api/trade2/fetch/{ids}?query={id}` | `GET` | **Yes for `hideout_token`** | Fetches up to 10 item listings per request. Returns `listing.price`, `listing.fee` (buyer Gold fee), `listing.hideout_token` (only when `POESESSID` is valid!), and `item.*` |
| `/api/trade2/whisper` | `POST` | **Yes (`POESESSID`)** | Body `{"token": "<hideout_token>"}` teleports the logged-in in-game character to the seller's Hideout and opens Ange's `NPCBuyWindowUi` with the item highlighted |
| `wss://www.pathofexile.com/api/trade2/live/poe2/{league}/{queryId}` | `WSS` | **Yes (`POESESSID`)** | Live-search WebSocket stream pushing new item IDs as they are indexed |

### 1.2 Critical PoE2-Specific Schema Differences (vs. PoE1)
1. **Instant Buyout (`"status": { "option": "securable" }`)**:
   - Filters strictly for items listed in a seller's **Ange Merchant Tab** (asynchronous, offline-capable).
   - Unauthenticated `/api/trade2/fetch` calls omit `listing.hideout_token`. You **must** pass a valid `POESESSID` cookie for the same GGG account currently logged into the PoE2 client.
2. **Gold Buyer Fee (`listing.fee`)**:
   - Every Instant Buyout listing carries a Gold tax (`listing.fee`, e.g., `22444` Gold) paid by the buyer in addition to the listed currency (`Exalted`, `Divine`, `Chaos`).
3. **PoE2 Mod Objects & Markup**:
   - `item.explicitMods` (and `implicitMods`, `enchantMods`, `runeMods`, `desecratedMods`) are JSON objects `{ "description": "...", "domain": "explicit", "hash": "stat.explicit.stat_...", "mods": [...] }` rather than plain strings, and contain bracketed tooltip markup like `[StunThreshold|Stun Threshold]`.

### 1.3 Empirically Verified Rate-Limit Policies
GGG enforces multi-window sliding token buckets via `X-Rate-Limit-Policy`, `X-Rate-Limit-Ip`, `X-Rate-Limit-Ip-State`, `X-Rate-Limit-Account`, and `X-Rate-Limit-Account-State`:
- `trade-search-request-limit`: `5:10:60, 15:60:300, 30:300:1800, 600:21600:3600`
- `trade-fetch-request-limit`: `12:4:10, 16:12:300, 50:300:300, 1000:21600:1800`
- Always leave a **1-token safety buffer** below each window ceiling to absorb GGG edge-server phantom hits and avoid HTTP `429` lockouts.

---

## 2. External Tools & Public PoE2 APIs
- **`data.aurecueil.uk/poe2/current.json`**: Zero-auth hourly R2 cache of GGG's Currency Exchange API (used by `EconomyRateService` to normalize Divine/Chaos/Annul/Regal/Alch prices into **Exalted Orb** equivalents).
- **`poe2scout.com` (`/api/poe2/*`)**: Canonical PoE2 market & Unique price/RenderArt intelligence.
- **`PathOfTrading` (`github.com/Aurecueil/PathOfTrading`)**: Reference desktop architecture for 5-window Trade2 rate-limiting, `weighted_v2` stat groups, and `hideout_token` WebSocket sniping.

---

## 3. `ForbiddenRitesMarketApp` <-> `ForbiddenRitesBot` Bridge Architecture

1. **In-Bot Bridge ([`MarketBridgeService.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/MarketBridgeService.cs))**:
   - Exposes `http://127.0.0.1:17889/` (`GET /api/snapshot`, `GET /api/orders`, `POST /api/queue-buy`, `POST /api/orders/clear`, `POST /api/queue-arbitrage`, `GET /api/arbitrage-orders`, `POST /api/arbitrage-orders/clear`, `GET /api/profit-ledger`) plus durable JSON fallbacks in `DPB2_Live/Plugins/ForbiddenRitesBot/` (`LastKnownBankroll.json`, `PendingMarketBuyQueue.json`, `PendingArbitrageQueue.json`, `PendingFlipRelistItems.json`, `ProfitLedger.json`).
   - Wired into [`ForbiddenRitesBot.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/ForbiddenRitesBot.cs) (`Start`, `Tick`, `Stop`, and `TownVendorAndStashTask`).
   - Dispatches `POST /api/trade2/whisper` in **Town or Hideout**, verifies `DoesCostMatchOrder` (`GetItemCost` anti-landmine check) in [`HandleSellerHideoutInstantBuyoutAsync`](../ForbiddenRitesSuite/ForbiddenRitesBot/Poe2MarketAndMerchantEngine.cs), auto-relists `IsFlipOrder` items in Ange's `MerchantUI` (`DisplayNoteUi`), and executes Maker-side `CurrencyExchangeUi` orders via `HandleFaustusArbitrageAsync`.
2. **Standalone Desktop App ([`ForbiddenRitesMarketApp`](../ForbiddenRitesMarketApp/ForbiddenRitesMarketApp.csproj))**:
   - **WebView2 Browser Tab**: Log into `https://www.pathofexile.com/trade2` once; `CoreWebView2.CookieManager` automatically syncs `POESESSID` and `cf_clearance`.
   - **Dual-Mode Trade2 Search ([`Trade2Client.cs`](../ForbiddenRitesMarketApp/Services/Trade2Client.cs))**: Uses server-side `weight` queries when `POESESSID` is present, with automatic lean 2-filter `and` fallback on `HTTP 400` / unauthenticated calls.
   - **Constraint-Aware ROI Ranker ([`UpgradeEvaluator.cs`](../ForbiddenRitesMarketApp/Services/UpgradeEvaluator.cs))**: Ranks `securable` listings by `ROI = ΔScore / NormalizedPriceEx` with deficit-aware dynamic resistance weights.
   - **Flipping & Maker-Side Arbitrage ([`FlipScannerService.cs`](../ForbiddenRitesMarketApp/Services/FlipScannerService.cs) & [`Trade2LiveSniper.cs`](../ForbiddenRitesMarketApp/Services/Trade2LiveSniper.cs))**: Live `WSS` sniping, `2nd/3rd`-floor anti-bait validation, Maker-side `CurrencyExchangeUi` spread scanner (`>= 30%` margin, `>= 2` Exalt profit, `<= 25%` bankroll cap, `>= 30k` Gold reserve, `<= 5k` Gold/Ex ROI), and Profit Ledger. See `reports/poe2-flipping-market-research.md`.
