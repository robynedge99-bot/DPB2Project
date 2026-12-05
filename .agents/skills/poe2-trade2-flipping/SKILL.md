---
name: poe2-trade2-flipping
description: >-
  Search Path of Exile 2 (PoE2) Trade2 Instant Buyout (securable) listings,
  compute PoB Redux / deficit-aware character upgrades, scan item flips, and
  execute Maker-side Faustus Currency Exchange arbitrage via ForbiddenRitesMarketApp
  and ForbiddenRitesBot.
---

# PoE2 Trade2 Searching, Flipping & Arbitrage Skill (`poe2-trade2-flipping`)

Use this skill when:
1. Finding wearable gear upgrades for a live character (`DPBMcpEval` + `pob-redux` + `/api/trade2`).
2. Scanning for profitable `securable` item flips or `wss://.../api/trade2/live/poe2/...` snipes.
3. Scanning or queuing Maker-side `CurrencyExchangeUi` arbitrage orders.

---

## 1. Fast CLI / Agent Trade2 Search (`Search-Poe2Trade2.py`)

Use [`scripts/Search-Poe2Trade2.py`](./scripts/Search-Poe2Trade2.py) for ~0.5s unauthenticated `securable` searches with lean 2-filter `"and"` queries (staying under GGG's unauthenticated complexity limit):

```powershell
python ".agents/skills/poe2-trade2-flipping/scripts/Search-Poe2Trade2.py" `
  --league "Runes of Aldur" --category "armour.chest" --rarity rare `
  --max-level 43 --max-exalts 2 --max-fee 28087 --min-es 80 --no-corrupted `
  --stat "explicit.stat_3299347043:50" --stat "explicit.stat_3372524247:12"
```

- **Supported Flags**: `--rarity` (default `rare`), `--min-es`, `--min-spirit`, `--min-sockets` (`rune_sockets`), `--gem-sockets`, `--gem-level`, `--no-corrupted`, `--collapse` (API-only; `browser_url` omits it locally), `--weight` (uses `type: "weight"` + `sort: {"statgroup.0": "desc"}` when `127.0.0.1:17890` proxy or `POE_SESSID` is active, with `HTTP 400` fallback), `--sim-pob2` (simulates each fetched listing in local PoB Redux `127.0.0.1:7315` via `checkpoint` → `equip_item_raw` → `build_summary` → `rollback` and attaches `pob_delta`), and `--pob-slot` (optional override).
- **Authenticated Proxy (`127.0.0.1:17890`)**: When `ForbiddenRitesMarketApp` is running, `Search-Poe2Trade2.py` automatically routes through `http://127.0.0.1:17890/api/trade2/query-and-fetch` using WebView2's `POESESSID` + `cf_clearance` + `Trade2RateLimiter`.
- **Untapped Categories**: Supports `flask.charm`, `gem.activegem`, `jewel`, `armour.focus`, `map.waystone`, `map.tablet`, `sanctum.relic`, etc.
- **Pseudo + Weighted Hunting**: Prefer `pseudo.pseudo_total_life`, `pseudo.pseudo_total_elemental_resistance`, `pseudo.pseudo_total_chaos_resistance`, and `pseudo.pseudo_total_energy_shield` over single-element `explicit.*` filters so implicits, Strength (`+2 Life/Str`), and multi-res items rank properly. On `accessory.ring`, include `+1 Spell Skills` (`explicit.stat_124131830`, unlocks iLvl 45), `Cast Speed` (`explicit.stat_2891184298`), `Chaos Dmg` (`explicit.stat_736967255`), and `Spell Dmg` (`explicit.stat_2974417149`) when using `--weight`.
- **Rate Limits**: Keep searches `>= 1.5s` apart (`trade-search-request-limit`: `5:10s`, `15:60s`, `30:300s`).
- **Jewellery Rule**: Never pass `--max-str`, `--max-dex`, or `--max-int` on `accessory.*` categories.

---

## 2. Live Character Upgrade Workflow (`DPBMcpEval` + `pob-redux` + Trade2)

1. **Read Live Character & Stash**:
   - Use `scripts/Invoke-McpEval.ps1 -CodeFile <scratch.cs>` to read `LokiPoe.Me.Level`, `PlayerComponent` (`Strength`/`Dexterity`/`Intelligence`), `Spirit`, `GetStat(StatTypeGGG.*ResistancePct)`, `PlayerGolds`, and `StashUi.CurrencyTab` (or `DPB2_Live/Plugins/ForbiddenRitesBot/LastKnownBankroll.json` when stash is closed).
2. **Deep-Dive via `pob-redux` MCP** (`http://127.0.0.1:7315/mcp`):
   - Call `build_summary` and verify `mainSkill` is the actual multi-link DPS skill (not a `0`-support minion/granted skill—call `set_main_skill` if needed) before `optimise_gear` (`aim: "balanced"`, `apply: false`, `item_level: <Level>`).
   - Use `weighted_trade_link` for zero-API-call PoB2-weighted browser queries before spending `/api/trade2` rate-limit tokens.
   - **Outdated Unique Guard**: `optimise_gear` skips Unique slots (`unique kept`). Always also check low-level Uniques (e.g., `Body Armour`, `Boots`) against rare Trade2 upgrades so leveling Uniques aren't silently ignored.
3. **Fetch & Simulate Live Listings (`--sim-pob2`)**:
   - Run `Search-Poe2Trade2.py --collapse --sim-pob2` across the top candidate slots with `fee.max = Gold - Reserve`, `lvl.max = Level`, and net attribute headroom.
   - Rank by real simulated `pob_delta` (`MinionDPS_pct` / `CombinedDPS`, `TotalEHP`, `Spirit`, `Life`, `ES`, `Resists`) per Exalt, catching hidden traps (e.g., Spirit loss or Cold/Fire resist drops).
4. **Confirm Before Purchasing**:
   - Present the top simulated picks with exact `pob_delta`, price, Gold fee, and clean GZIP-Base64 Trade2 links (without `--collapse`), and wait for user confirmation before queuing/buying.

---

## 3. Flipping & Faustus Arbitrage (`ForbiddenRitesMarketApp` + `ForbiddenRitesBot`)

- **Desktop App**: `ForbiddenRitesMarketApp/bin/Release/net10.0-windows/ForbiddenRitesMarketApp.exe`
  - Sign in once in WebView2 to capture `POESESSID` + `cf_clearance` (unlocks `hideout_token`, `WSS` live sniping via `Trade2LiveSniper`, and full `type: "weight"` queries).
  - **`5. Flip & Arbitrage` Tab** (`FlipScannerService.cs`):
    - **Trade2 Flips**: Compares `securable` listings against `2nd/3rd`-floor and `poe2scout`/`poe.ninja` medians (`>= 30%` net margin, `>= 2 Ex` min profit, `<= 25%` bankroll cap, `>= 30k` Gold reserve, `<= 5k` Gold/Ex ROI).
    - **Faustus Arbitrage**: Computes **Maker-side** bid/ask limit-order spreads from `data.aurecueil.uk/poe2/current.json` (never blind Taker triangular swaps).
- **Bot Bridge (`http://127.0.0.1:17889/`)**:
  - `POST /api/queue-buy` (with `IsFlipOrder`, `TargetRelistPriceEx`, `MinProfitEx`) → `HandleSellerHideoutInstantBuyoutAsync` (verifies `GetItemCost` anti-landmine) → auto-relists in Ange `MerchantUI` (`DisplayNoteUi`).
  - `POST /api/queue-arbitrage` → `HandleFaustusArbitrageAsync` (`CurrencyExchangeUi` Maker-side order placement).

---

## 4. Price-Check Proxy, Cross-Currency/Reforge Arbitrage & Live `MarketRatios`

- **Tier 3 Rare Price-Check (`POST http://127.0.0.1:17890/api/trade2/price-check`)**:
  - `Trade2Client.PriceCheckItemAsync` queries `securable`, non-corrupted/mirrored listings using up to `3` top value-driving affixes (`HTTP 400` fallback to `2/0` filters), returning `FirstFloorEx`, `SecondFloorEx`, `ThirdFloorEx`, and `MedianEx`.
  - `Trade2RateLimiter` enforces consecutive `429` exponential backoff (`15s * 2^(n-1)`, capped at `120s`, honoring `RetryAfter`).
- **Expanded `ScanFaustusArbitrageAsync`**:
  - Scans **Cross-Currency Maker** routes (`Exalted` ↔ `Chaos` ↔ `Divine`), **3-to-1 Reforge Arbitrage** (`ScanReforgeArbitrage` over `poe.ninja` Essences, Runes, and Liquid Emotions), and PoE2 per-orb Gold fees (`EstimateCurrencyExchangeGoldFee`: `120`/Exalt, `160`/Chaos, `800`/Divine, `1000`/Chance, `1`/Wisdom).
- **Live Two-Way In-Game `MarketRatios` Scan (`127.0.0.1:17889`)**:
  - `POST /api/scan-market-ratios` queues `Poe2MarketAndMerchantEngine.HandleLiveMarketScanAsync` (runs in Hideout even when `EnableMarketAndMerchantAutomation == false`) to inspect forward + `SwapCurrencies()` reverse `MarketRatios` (`Stock >= 5` Blocking Orders) and store results at `GET /api/live-market-ratios`.

See also: `../../../reports/poe2-flipping-market-research.md`, [`knowledgebase/11-poe2-trade2-deep-dive-and-market-app.md`](../../../knowledgebase/11-poe2-trade2-deep-dive-and-market-app.md), and [`knowledgebase/20-poe2-3tier-pricing-and-whisper-trade.md`](../../../knowledgebase/20-poe2-3tier-pricing-and-whisper-trade.md).
