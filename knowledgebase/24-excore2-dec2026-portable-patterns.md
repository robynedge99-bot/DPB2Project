# Core for PoE2 (`ExileCore2`) Dec 2026 — Portable Patterns, Datasets & Gotchas

> **Source**: `#plugin-releases` (`Core for PoE2` Discord, scanned `2026-12-24` across all 23 active Dec 12–24, 2026 threads).  
> **Scope Rule**: **NEVER co-run `ExileCore2` (`Loader.exe`) with `DreamPoeBot.exe`.** Only port clean algorithms, datasets, and domain gotchas into DPB2 C# extensions (`ForbiddenRitesSuite` / `ForbiddenRitesMarketApp`).

---

## 1. Highest-Value Portable Patterns & Datasets

### A. `WellWise` — Well of Souls Tier Matching & PoE2 1.0 Item Classes
- **Repo**: [`devklex/WellWise`](https://github.com/devklex/WellWise) (updated `2026-12-17` for PoE2 `1.0.0c` / Dec 14 game data)
- **Key Know-How for `Poe2AutoCraftingEngine` & Item Evaluation**:
  1. **PoE2 `1.0` Shield Class Split**: **`Tower Shield`, `Crest Shield`, and `Targe`** replaced the legacy single `Shield` item class in game data (verify item-class checks, crafting mod pools, and loot filters handle all three).
  2. **Separate Desecration Domains**:
     - Regular jewels, jewel desecrated choices, and **Heart of the Well** jewel choices use a **separate raw data domain** from normal equipment.
     - **Altered Collarbone** unlocks Breach/Otherworldly accessory choices.
  3. **Exact Tier Boundary & Hybrid Formatting Rules**:
     - Exact boundary rolls can belong to adjacent overlapping tiers (e.g., `T2/T3 100% (87-100% / 100-119%)`).
     - Hybrid stats require **per-component formatting** (flat components stay flat, never `%`).
     - Compare rolled tier against `Item max` for the item's `ilvl` (`T1 needs ilvl 82`).
     - **Never guess a tier** if item class or `ilvl` cannot be read cleanly (`Tier unknown` > fake tier).
  4. **Local Dataset**: Ships `data/well_of_souls_tiers.json` (includes `1.0.0c` updates such as Ulaman Ready Stance sword suffixes).

### B. `Tablet Helper` — Internal-Mod Precursor Tablet Filtering
- **Repo**: [`TheFryX/TabletHelper`](https://github.com/TheFryX/TabletHelper) (`v1.5`, `2026-12-13`)
- **Key Know-How**:
  - Match Precursor Tablets (`Irradiated`, `Breach`, `Delirium`, `Abyss`, `Ritual`, `Overseer`, `Temple`) by **internal mod names** rather than localized tooltip text.
  - Evaluate rule groups per tablet type with **Match / Require / Exclude** bonus lists + **minimum uses-left** thresholds across inventory, stash, Tablet stash, guild stash, and merchant windows.

### C. `MapProfit PoE2` (`v1.4.0`) — Clean Net Profit & Rate Accounting
- **Repo**: [`TheFryX/MapProfit-Poe2`](https://github.com/TheFryX/MapProfit-Poe2) (`2026-12-15`–`17`)
- **Key Know-How for Telemetry / Session Tracking**:
  - Track **Gold/h alongside Exalted/h and Chaos/h** (isolating optional Chaos quotes from core inventory valuation).
  - Exclude equipped gear, flasks, and socketed gems; subtract consumed/dropped items; preserve profit when stashing in town.
  - **Pause timers during loading, town, and `PausedGame`**; resume the same map instance across portals.
  - **Deduplicate non-stackable items on map re-entry** so re-entering via portal never double-counts pickups.
  - Maintain rolling `5 / 10 / 20`-map averages + CSV export.

### D. `EndgameHelper` — Atlas & Crafting Guardrails
- **Repo**: [`zedicuszulzoran/Endgamehelper`](https://github.com/zedicuszulzoran/Endgamehelper) (updated `2026-12-24`)
- **Key Know-How**:
  - **No-Tablet Red Map Guard**: Avoid launching high-tier maps with an empty Tablet slot unless explicitly overridden.
  - **Ambiguous 36-Point Atlas Trees**: **Ritual** and **Temple** Atlas passive trees both have **36 points** and no visible title on screen — identify by tree/node IDs, never point count or title text alone.
  - **Stop-Loss Crafting Loop**: Constrain crafting by currency allowlist, max total spend, and minimum acceptable odds.

### E. Economy, Pathing & Party References
| Plugin | Repo | Portable Idea |
| :--- | :--- | :--- |
| **`CurrencyRatioExchange`** | [`ansidian/CurrencyRatioExchange`](https://github.com/ansidian/CurrencyRatioExchange) | "Buy exact amount" & competing-trade ratio math for Faustus Currency Exchange. |
| **`OptiPath`** | [`va1anyr/optipath`](https://github.com/va1anyr/optipath) | Shortest-path Atlas graph routing persisted per `<League>__<CharacterName>.json`. |
| **`Equipment Check`** | [`RenoBuster/EquipmentCheck`](https://github.com/RenoBuster/EquipmentCheck) | Embedded PoB calc with averaged/medianed unique mod rolls for upgrade-slot priority. |
| **`ClickIt v4.1.1+`** | [`Barragek0/ClickIt`](https://github.com/Barragek0/ClickIt/releases) | Per-map failed-pickup blacklist (full inventory) + `% quality` salvage filtering. |
| **`Follower v3.0`** | [`TheFryX/Follower-ExileCore2`](https://github.com/TheFryX/Follower-ExileCore2) | Background A* pathing, leader movement prediction, continuous-LMB downed-ally revive (MultiABF party bots). |
| **`AutoExpedition`** | [`bnc-anonymous/AutoExpedition`](https://github.com/bnc-anonymous/AutoExpedition) | **3 real PoE2 `1.0` discoveries (Dec 13–19, 2026)**: (1) **`Blast.cs`**: Explosion radius uses **integer sqrt** (`isqrt(100*(100+aoe%))`, e.g. `+8%` → `103` → `1.03x` → radius `30`, not float `1.039` → `31`, which leaves edge markers unlit!). (2) **`CursorHeight.cs`**: After casting skills like `Arc`, PoE2 `1.0` reads the cursor **above ground** (`~132.8` units), shifting the placement indicator `~110 px` below the mouse until a left click resets it. (3) **Tablet `'of Undertaking'`**: Now rolls **`1` only** (was `1–2` pre-1.0); never treat `1` as needing a Divine reroll. Also notes UI click blockers should be checked via **`ElementFlags.DetectsHover`**, not painted textures/text. |
| **`ExileInput2`** | [`bnc-anonymous/ExileInput2`](https://github.com/bnc-anonymous/ExileInput2) | Skip its `ExileCore2` hook/hardware-passthrough layer (DPB2 handles input via `SoftMagic.dll`). Useful **input-safety lessons**: (1) **Always confirm `Ctrl`/`Shift`/`Alt` is down before clicking** (a dropped `Ctrl` on a Chaos Orb puts it on the cursor and blocks subsequent clicks). (2) Single-owner expiring input claims (`5s` TTL) prevent permanent lockouts on exceptions. (3) Lag-tolerant "user moved the mouse" detection. |
| **`RitualHelper` 1.0 fork** | [`beanZ9/RitualHelper`](https://github.com/beanZ9/RitualHelper) | Ritual favour evaluation & deferral ranking. |

---

## 3. Additional Verified Findings Across Remaining Channel Repos (Audited `2026-12-24`)

- **`NotTrash` (`Wolfis2/NotTrash`)**:
  - Confirms `Tower Shield`, `Crest Shield`, and `Targe` are the 1.0 shield classes (fixed across 5 engines in `ForbiddenRitesBot` on `2026-12-24`).
  - **Ring/Belt Swap Guard**: Skip naive ring comparisons when `Kalandra's Touch` is equipped/candidate, and skip ring/belt comparisons when `Ingenuity` is involved.
  - **PoE2 `1.0.1` Translation Warning**: Prefer raw stat IDs (`Item.Stats`) over localized mod text — attack skill levels & armour-applied-to-elemental-damage broke text translation in `1.0.1`.
- **`EquipmentCheck/docs/GAME-API.md` (`RenoBuster/EquipmentCheck`)**:
  - `UniqueName` can hold **rare** item names — always gate on `Rarity == Unique`.
  - Trade2: never filter **rings** by attribute requirements (they have none); `sort` cannot be embedded in GZIP+base64url Trade2 links (`"Failed to load search state"`); un-denominated max price = Exalted Orbs; Trade2 DPS/Armour/EV/ES include **runes + 20% quality**.
  - Naive PoB misses unique effects (`39/138` false "weak" worn uniques → `6/138` once handled); exclude `Mageblood`/`Headhunter` from normal auto-replacement.
- **`PassiveSkillTreePlanter-PoE2` (`twibird/PassiveSkillTreePlanter-PoE2`)**:
  - Permanent campaign rewards (e.g., `Fire Tattoo of Ngamahu` / `QuestFlagReward*`) appear in allocated passives — never treat them as invalid/refundable tree nodes.
  - From PoE2 `1.0`, PoB2 ships **`tree.lua` only** (no `tree.json`).
- **`OptiPath` (`va1anyr/optipath`)**:
  - **False-Reset Guard**: require most completed maps to read incomplete for **30 seconds** before clearing saved Atlas memory; key cache by `<League>__<CharacterName>.json` (not class).
- **`AtlasBiomeHighlighter` (`TheFryX/AtlasBiomeHighlighter`)**:
  - Tracks Conquerors Castles, Castle Guards, Burning/Reset states, and Recruitment Outposts (`Best Power per Gold`, filtering empty outposts).
- **`Task.ExpeditionRuneshape.cs` Audit**:
  - **Safe from integer-sqrt radius bug**: we delegate placement validation to DPB2's native `planner.EvaluatePosition(indicatorPos)`.
  - **Watch for `Arc`/skill cursor-height shift**: horizontal `12–16` unit nudges won't recover a `~110 px` vertical cursor-plane offset if a spell elevated the client cursor height before placement; a single left-click/toggle reset clears it.

---

## 2. Also Logged: PoE2 `1.0.1` + DPB2 `0.4.6.16`–`0.4.6.19` Quick Notes
- **DPB2 `0.4.6.19`** (`2026-12-24`): Native `LokiPoe.InGameState.MarketApi`, synchronous `StashUi`/`GuildStashUi` tab-load waits, `TakeWaypointResult.Pending`, 7-tab World Map (`SwitchToActMouse(6)` = Act 6, `SwitchToActMouse(7)` = Endgame), `SkillsUi.AllocationMode` + `WeaponSet1/2PassiveSkillIds`, `Skill.TryGetCooldownState`.
- **PoE2 `1.0.1`** (`2026-12-23/24`): Stormweaver merged `Shaper of Winter` into `Shaper of Storms`; `Sevira` now applies Corrupted Blood (+50% Life, unlimited revives, no pause); `Supplies` objective no longer finishes on first chest; `Contagion`/`Herald of Plague` spread Poison to 3–5 enemies; new Uniques (`Goldshaper`, `Gatecrasher`, `Zalatl's Ire`), Amulets (`Enriched Crimson/Bloodstone`), Essences (`Essence of the Sanguar`, `Bloodbound Essence`), Supports (`Toxic Residue`, `Scattered Fragments`), `Bat Idol`.
