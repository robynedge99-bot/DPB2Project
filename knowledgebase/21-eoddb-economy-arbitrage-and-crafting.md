# EODdb.com & EODGamerz — PoE2 Economy, Arbitrage & Crafting Reference

**Source:** `https://eoddb.com/poe2/` (`campaign`, `economy`, `crafting`, `library`, `members`), `@EODGamerzSG` (`VJWz9NUy2pU` + Members library), and Discord `915222133624414278` (`#poe2-faq`, `#poe2-market-updates`, `#poe2-members-chat`, `#poe2-item-triage`).
**Ingested:** `2026-12-06` (Active League: `Forbidden Rites`).

---

## 1. Core Economic Principles (`VJWz9NUy2pU` & 5-League Data)

1. **Dual-Purpose Orbs & Gold Friction:**
   - Orbs are both crafting tools and stores of value; **Gold** is a transaction fee for `CurrencyExchangeUi` and async `Merchant's Tab`.
   - **Exalted Orb Decay Invariant:** Across all 5 tracked PoE2 leagues (`First League`, `Hunt`, `Abyss`, `Vaal`, `Runes`), Exalted Orbs peak early and decay sharply by day 45 (`0.013×` to `0.322×` of reference day). Never store surplus long-term wealth in Exalted Orbs; rotate surplus above working liquidity into **Divine Orbs**, **Chaos Orbs**, or **Mirror of Kalandra** (`11.55×–31.14×` appreciation by day 45).
2. **Tier 1 Trap & Bulk Crafter Economics:**
   - A `T1` modifier has value only if popular meta builds want those lines together.
   - Bulk crafters hit multiple sellable combinations across builds; single-target self-crafting is almost always more expensive than buying finished/semi-finished gear.
3. **Active vs. Passive Income:**
   - Early league: **Active** (campaign speedrun -> Kingsmarch `CurrencyExchangeUi` -> mapping/bossing) funds character power.
   - Mid league: **Passive** (inventory compounding via Currency Exchange arbitrage, Reforging, Salvage/Extraction, and Trade2 flipping) out-earns mapping.
   - Late league: Trade velocity slows while Mirror prices keep climbing; active bossing/farming regains share.

---

## 2. Arbitrage & Crafting Formulas (`eoddb.com/poe2/`)

### 2.1 Reforge Family Arbitrage (`ReforgingBenchUi`)
Feed `3 × cheapest item` in a family (Catalysts, Refined Catalysts, or Soul Cores) into `ReforgingBenchUi`:
- **Live Spread Rule (`Alt` on Currency Exchange):**
  - `I Want` (buy cost of cheapest input) = top of **Available Trades**.
  - `I Have` (sell price of outputs) = top of **Competing Trades** (`I Have > I Want`).
- **Member Model Support:** `FlipScannerService` defaults to uniform family weights and automatically loads `evidence/eoddb-arbitrage-model.json` (gitignored) if you export your own member model.

### 2.2 Quality-Ring Salvage Formula (`/poe2/calculator/salvage`)
- `CatalystsReturned = round(QualityPct / 5)` across 4 trade search bands:
  - `3–7%` -> `1` catalyst
  - `8–12%` -> `2` catalysts
  - `13–17%` -> `3` catalysts
  - `18–20%` -> `4` catalysts

### 2.3 Rune Extraction Arbitrage (`/poe2/calculator/extraction`)
- `N`-socketed base (`1–6` sockets) + `N × Greater Iron Rune` + `N × Masterwork Rune` + `1 × Orb of Extraction` -> `N × Perfect Iron Rune`.

### 2.4 Fracture Attempt Ladder (`/poe2/calculator/fracture`)
- `Fracturing Orb` (`1 in 4` on 4-line item): `~31.6%` of runs still miss after 4 orbs, `~5.6%` still miss after 10 orbs. Always verify bankroll covers cold streaks before fracturing.

---

## 3. Stack Integration Points & Bring-Your-Own Membership
- [`FlipScannerService.cs`](../ForbiddenRitesMarketApp/Services/FlipScannerService.cs): `ScanEmpiricalWeightedReforgeArbitrage`, `ScanExtractionArbitrage`, and `EstimateCatalystSalvageCount`.
- [`Poe2MarketAndMerchantEngine.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/Poe2MarketAndMerchantEngine.cs): `EvaluateExaltedTreasuryRotation` (Exalted -> Divine surplus rotation guard).
- **Bring-Your-Own Membership (How Users Link Their Own Access):**
  1. Join EODGamerz on YouTube (`https://www.youtube.com/channel/UCkKKjLmFIPeUNn5YvyPaO1w/join`).
  2. In Discord: **User Settings -> Connections -> YouTube**, link the YouTube account used for membership to receive the Discord member role.
  3. On `https://eoddb.com/poe2/members` (or `/poe2/library`), click **Connect Discord** to unlock member tools on your own session.
  4. Optionally export your own snapshot/weights locally into `evidence/eoddb-arbitrage-rates.json` and `evidence/eoddb-arbitrage-model.json` (`evidence/` is gitignored and never committed).
