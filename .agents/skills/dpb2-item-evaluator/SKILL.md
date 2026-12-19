---
name: dpb2-item-evaluator
description: >-
  Design and implement Path of Exile 2 (PoE2) loot filters, Weighted Sum (V1/V2)
  item scoring engines, Path of Building 2 (PoB2) stat-weight profiles, and
  constrained character upgrade evaluators (Attribute, Spirit, and Resistance
  cap solvers) in DreamPoeBot2 (DPB2). Use whenever filtering ground items,
  scoring identified rares, or deciding whether an item upgrades a build, should
  be stashed for trade, salvaged, disenchanted, or sold for gold.
---

# DPB2 Item Filtering, Weighted Scoring & Upgrade Evaluator Skill (`dpb2-item-evaluator`)

Use this skill whenever building item pickup filters, stash/vendor/salvage classifiers, or automated character gear-upgrade solvers in DreamPoeBot2 (`DPB2`).

## 1. The 4-Stage PoE2 Item Evaluation & Equip Pipeline

1. **Stage 1: Pre-Pickup Ground Filter (`WorldItem` -> `Item`)**
   - Unidentified items on the ground do **not** expose rolled explicit affixes on the client.
   - **Unidentified Uniques (`Rarity.Unique`)**: Read `worldItem.Item.RenderArt` (`RenderItem.ResourcePath`) and match against the `454` `RenderArtKey` entries in `evidence/poe2-unique-renderart-catalog.json` to distinguish high-value uniques (`Headhunter` = `2DItems/Belts/Uniques/Headhunter`, `Astramentis` = `2DItems/Amulets/Uniques/Astramentis`, `Original Sin` = `2DItems/Rings/Uniques/OriginalSin`) from `1 Ex` junk uniques sharing the same base type (`worldItem.WorldItemLabel.HideLabel()`).
   - **Unidentified Rares/Bases**: Filter using `worldItem.Item.Rarity`, `ItemLevel`, `SocketCount`, `Quality`, `BaseItemType` (`DatBaseItemTypeWrapper.DropLevel`, `MetadataId`), and native `.filter` label visibility (`WorldItem.WorldItemLabelClass`).
   - **PoE2 *Runes of Aldur* `.filter` Validation**: Never include `"Distilled "` in `BaseType` rules (Delirium emotions were renamed to `"Liquid "` in *Runes of Aldur*, causing `Line 80: No base types found matching "Distilled "`). Prefer `Class "Wand" "Sceptre" "Focus"` and `Class "Life Flask" "Mana Flask"` over brittle base-name lists.
   - Route `SocketCount >= 1` or `Quality > 0` junk bases to `SalvageBenchUi` for Artificer's Orbs / quality currency.
2. **Stage 2: Post-Identification Weighted Sum Scoring (`Item.Stats` & `Item.Affixes`)**
   - Read identified item stats directly from memory (`item.Stats` indexed by `StatTypeGGG`, `item.Affixes` as `IEnumerable<ModAffix>`, and local properties `ArmorValue`, `BaseEvasion`, `BaseEnergyShield`, `AttacksPerSecond`, `Min/MaxPhysicalDamage`) — **never** hover tooltips unless reading NPC/Merchant gold prices (`ViewItemsInInventory`).
   - **Mandatory `stat_value_handlers` Normalization**: `Item.Stats` returns raw engine integers (`per_minute_to_per_second` = `60x` tooltip value; `divide_by_one_hundred` = `100x` tooltip value). `Poe2LootTriageEngine.NormalizeStatValue` loads `evidence/poe2-stat-scales.json` (`552` normalized stat keys derived from ExileData `stat_descriptions.min.json` + `stat_value_handlers.min.json`) and falls back to `/ 60.0` and `/ 100.0` heuristics before multiplying by stat weights.
   - **Weapon Subclass Separation**: Score `Sceptres` using `Spirit`, `Allies in Presence`, and `+Minion Skill Levels` (Sceptres cannot roll local attack damage), and score `Wands`/`Foci`/`Staves` using `+Spell/Elemental/Chaos Skill Levels`, `Spell Damage`, and `Cast Speed`. Handle `*SpellDamage*PctFinal` (e.g., `StaffModAllSpellDamagePosPctFinal`) **before** `+AllSpell` gem-level matching (`!kName.Contains("Damage")`) in both `Poe2BuildProfileEngine.ScoreSingleNormalizedStat` and `Poe2AutoCraftingEngine.EvaluateProfitStopMetaValueEx` so more-spell Staves aren't miscounted as gem levels.
   - **2H MainHand Off-Hand Guard**: Exclude `PrimaryOffHand` from ID, equip, and Market weakest-slot alerts whenever `PrimaryMainHand` holds a 2H weapon (`IsOffHandBlockedByTwoHandedMainHand` — blocks Sceptre/Focus/Shield for Staff/Quarterstaff/Crossbow/Two Hand; allows Bow+Quiver). Use `PlaceCursorInto(false, false)` for empty-slot equips and preserve `Staff` over forced `Wand` replacement when allowed by the active stage.
   - Compute **Weighted Sum Score**:
     $$\text{Score}(I) = \sum_{s \in \text{Stats}} w_s \cdot \text{Value}(I, s) + \text{BaseDefenseOrDpsScore}(I)$$
   - Use **Weighted Sum V1** (hard minimum floor on mandatory stats like Movement Speed on Boots + weighted sum) or **Weighted Sum V2** (compensatory soft total threshold).
3. **Stage 3: Constrained Build Upgrade Solver (`Candidate` vs. `Equipped`)**
   - Before equipping a candidate item $I_{\text{new}}$ over equipped item $I_{\text{old}}$, validate all **3 Hard Build Constraints**:
     1. **Attribute Floor (`Str`, `Dex`, `Int`)**: Read current player attributes from `LokiPoe.Me.Components.PlayerComponent` (`Strength`, `Dexterity`, `Intelligence` — `LocalPlayer` does not expose these directly). Post-swap attributes must remain $\ge$ the highest requirement across all equipped items and `SkillGemPanelUi` gems.
     2. **PoE2 Spirit Budget (`LokiPoe.Me.Spirit`)**: `SpiritData` is a value-type `struct` (access `LokiPoe.Me.Spirit.Total` and `.Reserved` after checking `LokiPoe.Me != null`, avoiding `LokiPoe.Me?.Spirit` nullable wrapping). Enforce $\text{Spirit.Total} - \text{Spirit}(I_{\text{old}}) + \text{Spirit}(I_{\text{new}}) \ge \text{Spirit.Reserved}$ so permanent buffs/minions never deactivate.
     3. **Piecewise Resistance Cap Valuation (`75%` Cap)**: Weight elemental resistances highly up to the `75%` cap, apply a low overcap weight above `75%`, and apply a heavy deficit penalty if a swap drops any resistance below `75%`.
        - **Dynamic Area-Level Resistance Penalty (`/us/Waystones#LevelResistPenalty`)**: PoE2 applies an area-level elemental resistance penalty (`Level 1–15: 0%`, `16–32: -10%`, `33–44: -20%`, `45–53: -30%`, `54–59: -40%`, `60–64: -50%`, `65+: -60%`). When evaluating gear swaps in a Town (`AreaLevel 1`) or Hideout, always compute post-swap resistances against the **highest combat `AreaLevel` penalty** the character is running so the swap does not uncap resistances upon leaving town.
     4. **Keystone-Specific Modifiers (`/us/Keystone` — `33` Base + `8` Timeless Keystones)**:
        - `Giant's Blood`: Triples (`3x`) `Str`/`Dex`/`Int` requirements on all Martial Weapons (`RequiredStr/Dex/Int * 3`).
        - `Chaos Inoculation`: Maximum Life is `1` (set Life weight to `0`, prioritize Energy Shield).
        - `Lord of the Wilds`: `50% less Spirit` and `50% less Reservation Efficiency` on non-minion skills.
        - `Ancestral Bond`: Each Totem reserves `75 Spirit`.
        - `Heroic Tragedy` Timeless Keystones (`Vorana`, `Medved`, `Olroth`): Removes inherent attribute bonuses from Str/Dex/Int and converts them into `1% ES per 2 Str`, `1% Armour per 2 Dex`, or `1% Evasion per 2 Int`.
4. **Stage 4: In-Game Identification & Non-Looping Slot Swap Execution (`DPB2 0.4.5.104+`)**
   - **Attribute-Gated Identification & `6x` Unidentified Gold Multiplier**: In PoE2 (`GameConstants`), `UnidentifiedRareMultiplier = 6` vs. `IdentifiedRareMultiplier = 2` (plus rolled affix gold values), and armour mod pools are strictly gated by attribute archetype (`str`, `dex`, `int`, and hybrids). Only spend `Scroll of Wisdom` on armour bases matching the build's defence/attribute archetype; leave off-attribute rares **unidentified** to vendor for `6x` base gold or disenchant for Regal Shards.
   - **Requirement Check**: Validate `item.FitsEquipRequirements` (never `item.CanUse`, which only checks flask charges).
   - **Physical Equip & Swap**: Open `InventoryUi`, call `mainControl.UseItem(item.LocalId)` or `mainControl.Pickup(item.LocalId)` -> `targetSlotControl.PlaceCursorInto()`. If an old item is now on the cursor (`CursorItemOverlay.IsOpened`), place it back into `InventoryControl_Main`, add its `LocalId` to `_attemptedItemIds` (`HashSet<int>`) so it cannot swap back and forth, and immediately close `InventoryUi`.
   - **Town / Hideout Disenchant Automation (`DisenchantUi`)**: When `LokiPoe.InGameState.DisenchantUi.IsOpened` is true, transfer non-upgrade trash items via `mainControl.FastMove(trashItem.LocalId)` into `DisenchantUi.TradeControl.InventoryControl_YourOffer` and call `DisenchantUi.TradeControl.Accept(true)` to convert junk Uniques into **Chance Shards** and junk Rares into **Regal Shards**.
   - **Flask Ground Filter & Lifecycle**: Only loot `Unique` flasks, `Normal` flasks with `RequiredLevel > equipped.RequiredLevel`, or unidentified `Magic` flasks with `RequiredLevel >= equipped.RequiredLevel`. Identify `Magic` flasks, equip upgrades via `InventoryControl_FlasksLife` / `InventoryControl_FlasksMana`, and drop unneeded non-Unique flasks in the field (or vendor in town).
   - **Wisdom Scroll & Gem Triage**: Keep at most **1 stack** (up to `40`) of `Scroll of Wisdom` in inventory and stash overflow stacks. Never engrave duplicate cut gems for skills already socketed in `SkillGemPanelUi` or in inventory; stash unusable `Uncut` gems, non-build cut gems, obsolete starter gems, already-socketed active gems, and duplicate/failed-to-socket cut gems.
   - **Unique Preservation**: Never vendor `Rarity.Unique` items; always stash Uniques that are not equipped as an upgrade.

## 2. Reference Documentation & C# Templates

1. **[`knowledgebase/05-poe2-item-filters-and-weighted-evaluation.md`]()** — Full architectural guide covering FilterBlade, PoE2DB mod weights, Exiled Exchange 2 (`Kvan7/Exiled-Exchange-2`), Sidekick (`Sidekick-Poe/Sidekick`), and Path of Building 2 (`PathOfBuildingCommunity/PathOfBuilding-PoE2` `TradeQueryGenerator.lua`).
2. **[`knowledgebase/06-poe2-data-portals-crafting-and-economy-tools.md`]()** — Complete schemas and endpoints for **ExileData Static CDN** (`https://data.exiledata.dev/poe2/latest/<file>.min.json` — keyless, patch-pinned GGPK extracts including `uniques.min.json`, `unique_details.min.json`, `stat_value_handlers.min.json`, `mods.min.json`, `mods_by_base.min.json`, `augments.min.json`, `liquid_emotions.min.json`), **PoE2DB**, **RePoE PoE2** (`https://repoe-fork.github.io/poe2/<file>.min.json`), **Craft of Exile PoE2** (Recombinator weight inversion), and **`<250`-Char Regex Compressors** (`poe2.re` & `renlys.tools`).
3. **[`references/weighted-upgrade-solver-template.md`](./references/weighted-upgrade-solver-template.md)** — Ready-to-compile C# implementation of `BuildWeightProfile`, `ItemEvaluationResult`, and `Poe2ItemEvaluator` using `DreamPoeBot.Loki.Game.Objects.Item` and `StatTypeGGG`.
4. **`evidence/poe2scout-openapi-v1.json`** — Full OpenAPI v1 spec for `https://api.poe2scout.com` mapping `item.Metadata` (`BaseItemTypeId`) to live `Runes of Aldur` and `Forbidden Rites` exchange prices.
5. **`evidence/poe2-unique-renderart-catalog.json`** — Complete `454`-Unique lookup table mapping `RenderArtKey` (`2DItems/...` from GGPK `uniques.min.json` + `poe2scout.com`) to Unique Name, `BaseType`, `GoldPrice`, `IsChanceable`, and `CurrentPriceEx`.
6. **Stateless PoE2 Trade2 GZIP-Base64 URLs**: Encode any Trade2 query JSON (`{"status":{"option":"available"},"stats":[...]}`) with GZIP + Base64 (`H4sI...`) and append to `https://www.pathofexile.com/trade2/search/poe2/{League}/{GzipBase64}`.

## 3. Stage-Aware PoB2 Build Profiles (`Poe2BuildProfileEngine`)

- **Verify Live Build First**: Never assume `Documents\My Games\Path of Exile 2\BuildPlanner\*.build` reflects the active bot character; check `DPB2_Live\Settings\Default\ForbiddenRitesBot.json`, `ForbiddenRitesRoutine.json`, or `DPB2_Live\Logs\` first.
- **Export from PoB2**: Generate `BuildProfiles\<Name>.json` from a PoB2 share code or XML using:
  ```powershell
  powershell -ExecutionPolicy Bypass -File "scripts/Export-Pob2BuildProfile.ps1" -PobCode "<code_or_xml>" -ProfileName "<ProfileName>"
  ```
- **Deploy & Activate**: Sync `BuildProfiles\*.json` into both `DPB2_Live\Plugins\ForbiddenRitesBot\BuildProfiles\` and `extracted\DPB2_0.4.5.104\Plugins\ForbiddenRitesBot\BuildProfiles\`, and set `ActiveBuildProfileName`, `AutoLoadBuildProfile`, and `EnableStageAwareProgression` in `ForbiddenRitesSettings` / `ForbiddenRitesBot.json`. `Poe2BuildProfileEngine.TryScoreItem` overrides `ComputeWitchWeightedScore` when a matching stage profile is loaded.
- **Live PoB Redux MCP (`poe2-pob-redux`)**: When PoB Redux is running with its MCP server enabled (`http://127.0.0.1:7315/mcp`), use the `poe2-pob-redux` skill to inspect live builds, simulate upgrades (`equip_item_raw`, `sanity_check`), generate `weighted_trade_link` queries, and export/tune `BuildProfiles\*.json` stages.

## 4. Periodic FilterBlade Profile Checks (`CAL1GVLA#6448`)

- **Tracked Reference:** `https://www.filterblade.xyz/?profile=CAL1GVLA%236448&saveState=697SIAHODTM5BH&isPreset=false&game=Poe2` (*CASTER LEVELING* by `CAL1GVLA#6448`).
- **Checking for Updates:** Scrape with `firecrawl_scrape` (`formats: ["markdown"]`, `waitFor: 5000`) to inspect the hydrated `Updated` timestamp, PoE2 filter version, `Strictness`, and `Changes` breakdown.
- **Line-by-Line Diffing & Bot Guardrails:** FilterBlade does not expose raw `.filter` text without an interactive SPA export. If an update is worth porting into `ItemFilters/Witch_ED_Lich_1_0_*.filter`, have the user export the `.filter` file into `ItemFilters/` (or inspect via browser) and verify before merging:
  1. `SetFontSize` stays capped at `28–38` to avoid DPB2 ground-click occlusion.
  2. Campaign builds (`Witch_ED_Lich_1_0_Campaign.filter`) retain Magic/Rare ES/caster bases, Uncut Gems, Flasks (`AreaLevel <= 60`), and Salvage items (`Sockets > 0` / `Quality > 0`) rather than adopting `Strict` hiding prematurely.
