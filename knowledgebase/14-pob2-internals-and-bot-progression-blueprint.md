# `PathOfBuilding-PoE2` Internals & Autonomous Bot Progression Blueprint

> **Reference Module**: Technical breakdown of [`PathOfBuildingCommunity/PathOfBuilding-PoE2`](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2) (cloned read-only at `inputs/PathOfBuilding-PoE2`), its build-code/XML/`.build` formats, headless stat-weight generation, and a concrete **Build-Driven Progression Blueprint** for `ForbiddenRitesSuite` and `ForbiddenRitesMarketApp` (design specification only; no bot/app code modified).

---

## 1. `PathOfBuilding-PoE2` Architecture & Data Pipeline

### 1.1 Repository & Data Layout (`inputs/PathOfBuilding-PoE2/src/`)
- **`GameVersions.lua`**: Tracks PoE2 skill tree versions `treeVersionList = { "0_1", "0_2", "0_3", "0_4", "0_5" }` (`latestTreeVersion = "0_5"`).
- **`TreeData/0_5/tree.json`**: Contains **8 playable base classes**, **23 ascendancies**, and **33 Keystones** (e.g., `Chaos Inoculation`, `Mind Over Matter`, `Eldritch Battery`, `Dance with Death`, `Giant's Blood`, `Iron Reflexes`, `Zealot's Oath`, `Resonance`, `Conduit`).
- **`Data/`**: Complete PoE2 game tables exported from client data:
  - `Bases/`, `Uniques/`, `Skills/`, `Gems.lua`, `Minions.lua`, `Spectres.lua`
  - `ModItem.lua`, `ModJewel.lua`, `ModRunes.lua`, `ModFlask.lua`, `ModCharm.lua`, `ModVeiled.lua`, `ModCorrupted.lua`
  - `Essence.lua`, `LiquidEmotions.lua`, `VerisiumCrafts.lua`, `TradeSiteStats.lua`, `Bosses.lua`
- **`Modules/Calc*.lua`**: Full deterministic combat & defense engine (`CalcSetup.lua`, `CalcPerform.lua`, `CalcOffence.lua`, `CalcDefence.lua`, `CalcActiveSkill.lua`, `CalcTriggers.lua`, `ModParser.lua`).

### 1.2 Build Sharing Formats (PoB2 Code, XML & In-Game `.build` JSON)

| Format | Pipeline / Schema | Key Files in `PathOfBuilding-PoE2` |
| :--- | :--- | :--- |
| **PoB2 Share Code** | `URL-safe Base64` (`-` -> `+`, `_` -> `/`) $\rightarrow$ `Inflate` (zlib) $\rightarrow$ `<PathOfBuilding2>` XML. | `src/Classes/ImportTab.lua` (`L136`, `L263`), `src/Modules/Build.lua` (`SaveDB` `L2746`) |
| **Build Hosting Sites** | `maxroll.gg/poe2/pob/<id>`, `pobb.in/<id>`, `poe.ninja/poe2/pob/<id>`, `poe2db.tw/pob/<id>`, `pastebin.com/<id>`. | `src/Modules/BuildSiteTools.lua` (`websiteList`) |
| **PoE2 In-Game `.build` JSON** | Stored in `Documents/My Games/Path of Exile 2/BuildPlanner/*.build`. Contains `name`, `ascendancy`, `author`, `description`, `passives[]` (`id`, `weapon_set`, `additional_text`), `skills[]` (`id`, `support_skills[]`), `inventory_slots[]` (`inventory_id`, `slot_x`, `additional_text`). | `src/Modules/BuildExportPoE2.lua` (`BuildTable` `L286`) |

### 1.3 Headless Simulation (`HeadlessWrapper.lua`)
`src/HeadlessWrapper.lua` stubs `SimpleGraphic` so PoB2 can run under standard **LuaJIT** without a GUI:
- `newBuild()` — Initializes a blank build.
- `loadBuildFromXML(xmlText, name)` — Loads any decoded PoB2 XML and runs `OnFrame` calculation.
- `loadBuildFromJSON(characterJSON)` — Imports character JSON from GGG's API.
- Once loaded, `build.calcsTab.mainOutput` exposes exact computed metrics (`FullDPS`, `TotalDPS`, `TotalEHP`, `Life`, `EnergyShield`, `Spirit`, `Str`, `Dex`, `Int`, `FireResist`, `ColdResist`, `LightningResist`, `ChaosResist`).

### 1.4 Finite-Difference Stat Weights (`TradeQueryGenerator.lua`)
In `src/Classes/TradeQueryGenerator.lua`, PoB2 turns any build into **exact slot-specific stat weights**:
1. **`InitMods()` & `canModSpawnForItemCategory()`**: Filters mods to only those whose spawn weights (`mod.weightKey` / `mod.weightVal`) can roll on the target slot (e.g., `Ring`, `Body Armour`, `Wand`, `Sceptre`, `Focus`, `Boots`).
2. **`GenerateModWeights(modsToTest)` (`L642`)**:
   - Synthesizes a test item with a single candidate explicit mod at midpoint (or `defaultItemAffixQuality`) roll `tradeModValue`.
   - Runs `calcFunc({ repSlotName, repItem })` to get the perturbed output.
   - Scores marginal utility via `WeightedRatioOutputs(baseOutput, output, statWeights) * 1000 - baseStatValue` across `data.powerStatList` (`Data.lua` `L131`: `FullDPS`, `CombinedDPS`, `TotalEHP`, `EnergyShield`, `Life`, `Spirit`, `EffectiveMovementSpeedMod`, etc.).
   - Divides by `tradeModValue` to emit **per-unit stat weights** (`weight = meanStatDiff / tradeModValue`).
3. **`GeneratePassiveNodeWeights(nodesToTest)` (`L709`)**: Perturbs individual notables/anoints (`Allocates ...`) to rank **Liquid Emotion Amulet Instills** and **Megalomaniac / Time-Lost Jewels**.

---

## 2. Read-Only Audit: Current `ForbiddenRitesSuite` Capabilities vs. Gaps

| Subsystem | What Exists Today (Observed in `ForbiddenRitesBot`) | Remaining Gap for Full Build Intelligence |
| :--- | :--- | :--- |
| **Ground & Unique Triage** | `Poe2LootTriageEngine.cs`: `401`-entry `RenderArt` catalog, `31` exotic crafting bases, `ShouldPickUpGroundItem` base/ilvl/socket gates. | Ground base filtering is not dynamically parameterized by the active build's target bases (e.g., `Sacramental Robe` vs `Evasion` chest, `Rattling Sceptre` vs `Soaring Spear`). |
| **Post-ID Scoring** | `ComputeWitchWeightedScore(Item)` (`L674`) + `EvaluateUpgradeWithConstraints` (`L787`: checks `PlayerComponent` Attrs, `LokiPoe.Me.Spirit`, Area-Level Resistance Penalty). | Weights are **hardcoded for one Witch build** instead of loaded from a build/stage profile (e.g., PoB2 `TradeQueryGenerator` output). |
| **Market & Buyouts** | `Poe2MarketAndMerchantEngine.cs`: `GenerateAndExportBiSSecurableSlotQueries` (`L752`) exports GZIP-Base64 `/trade2/search/poe2` `securable` URLs with post-swap `req_filters` + Gold/Exalt caps. | Queries target generic Witch weights rather than build-stage-specific mandatory Uniques (`Bones of Ullr`, `The Taming`, `Enfolding Dawn`) or PoB2 slot weights. |
| **Crafting & Endgame** | `ScoreWellOfSoulsUnveilOption` (`L1397`), `ScoreRitualFavorItem` (`L1477`), `EvaluatePrecursorTabletScore` (`L1348`). | No unified **Craft vs. Buy vs. Reforge** decision loop (e.g., when to Essence/Omen/Rune/Runeforge an open-affix item vs buying `securable` on Trade2). |

---

## 3. Concrete Bot Progression Blueprint (Design Spec)

To make `ForbiddenRitesSuite` + `ForbiddenRitesMarketApp` an autonomous **Act 1 -> T16 Endgame** character builder for *any* PoE2 build:

### Step 1: Build Profile Ingestion (`PoB2` -> `BuildProfile.json`)
- Run a lightweight offline/sidecar script using `inputs/PathOfBuilding-PoE2/src/HeadlessWrapper.lua` + `TradeQueryGenerator.lua` against any PoB2 share code (`pobb.in`, `maxroll.gg/poe2/pob/`, `poe.ninja/poe2/pob/`) containing multiple loadouts (`Campaign`, `EarlyMapping`, `MidCI`, `Endgame`):
  - Export **per-stage `BuildProfile.json`**:
    1. **Target Passive Tree & Ascendancy Order** (exported also as `.build` JSON for in-game BuildPlanner visibility).
    2. **Target Skill Gems & Links** per stage (active + supports + Spirit reservations + Weapon Set I/II bindings).
    3. **Target Uniques & Base Types** per slot (`Name`, `RenderArtKey`, `MinIlvl`, `RequiredSockets`, `MaxBudgetEx`).
    4. **Per-Slot Stat Weight Dictionary** (`StatTypeGGG` / `ModAffix` -> `double weight`, plus hard gates like `MinMovementSpeed` on Boots and `ChaosResWeight = 0` once `Chaos Inoculation` is allocated).
    5. **Transition Preconditions** (e.g., `CI_Pivot_Ready`: `Level >= 80 && ProjectedES >= 5500` before equipping CI gear & allocating `Chaos Inoculation`).

### Step 2: Stage-Aware Loot, Craft & Trade Loop
At runtime, the bot selects the active stage from `BuildProfile.json` based on `LokiPoe.Me.Level`, `AreaLevel`, and `IsKeystoneAllocated("Chaos Inoculation")`:
1. **Loot (`Poe2LootTriageEngine`)**:
   - Picks up `Unique`s matching `BuildProfile` targets (via `RenderArt`) or high trade value (`poe2scout`).
   - Picks up `Normal`/`Magic`/`Rare` items matching the current stage's target base types + `ilvl` breakpoints (`75/79/82`), plus `SocketCount >= 1` / `Quality > 0` salvage fodder.
2. **Evaluate & Upgrade (`EvaluateUpgradeWithConstraints`)**:
   - Scores identified items using the **active stage's per-slot `StatTypeGGG` weights** (properly normalized via `stat_value_handlers`).
   - Enforces `FitsEquipRequirements`, `PlayerComponent` Attrs (with `Giant's Blood` `3x` check), `LokiPoe.Me.Spirit`, and Area-Level Resistance Cap (`-10%` to `-60%`).
   - **Auto-Socket Runes**: Before rejecting a slight resistance-deficit upgrade, check if an open rune socket + `Blazing/Chilling/Crackling Flux` or `Desert/Glacial/Storm Rune` in stash resolves the cap.
3. **Deterministic Crafting vs. Buying**:
   - **Craft** when an item has high local base defense/weapon DPS + **3–4 top-tier build stats** and **1–2 open affixes**: apply matching **Essence** / **Exalted Orb** / **Omen** / **Preserved Bone Desecration** (`WellOfSouls`) / **Liquid Emotion Instill** (using `TradeQueryGenerator:GeneratePassiveNodeWeights` for the optimal notable).
   - **Reforge (`3-to-1`)** surplus low-score rares of high-value target bases (`ilvl >= 82`).
   - **Buy (`Poe2MarketAndMerchantEngine`)** when a slot's `EquippedScore` lags behind the stage target by `>= 25%` OR a mandatory stage-unlocking Unique (`Bones of Ullr`, `Enfolding Dawn`, `The Taming`, `Prism Guardian`) is missing and affordable within bankroll caps (`<= 35%` Exalt reserve, `>= 30,000` Gold reserve) via `status: { option: "securable" }`.
4. **Sell (`MerchantUI` + `DisplayNoteUi`)**:
   - Any high-score item for *other* meta archetypes (e.g., `+Projectile` Bow / `Evasion+Deflection` chest when playing Minion Witch) is priced in `MerchantUI` using the 3-tier ladder (`Exalted` -> `Chaos` -> `Divine`) with step-down repricing (`60m -25%`, `120m -10%`, `240m -10%`), funding the character's own `securable` upgrades!
