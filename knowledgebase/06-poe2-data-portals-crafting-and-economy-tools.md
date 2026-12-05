# 06. PoE2 Data Portals, Crafting Simulators, Economy APIs & Regex/Trade Tooling

> **Scope & Verification**: Live technical teardown of 8 primary Path of Exile 2 (PoE2) data, crafting, economy, regex, and trade platforms verified against Patch `0.5.5+` (*Forbidden Rites* / *Runes of Aldur*) and mapped directly to **DreamPoeBot2 (`DPB2` `0.4.5.103+`)** SDK types (`LokiPoe`, `Item`, `StatTypeGGG`, `CurrencyExchangeUi`, `StashUi`, `ModAffix`).

---

## 1. PoE2DB (`https://poe2db.tw/us/`)

**Role**: Authoritative datamined encyclopedia of PoE2 `.datc64` game tables, modifiers, base items, monster stats, skill gems, socketable augments, omens, desecrated modifiers, and engine constants.

### 1.1 Modifier Taxonomy (`/us/Modifiers`)
PoE2DB partitions item modifiers by equipment class and attribute combinations, which directly correspond to base tags in `DatBaseItemTypeWrapper`:
- **One-Handed Weapons (9 classes)**: `Claws`, `Daggers`, `Wands`, `One Hand Swords`, `One Hand Axes`, `One Hand Maces`, `Sceptres` (Spirit/Aura implicit bases — cannot roll local attack damage mods), `Spears`, `Flails`.
- **Two-Handed Weapons (9 classes)**: `Bows`, `Staves`, `Two Hand Swords`, `Two Hand Axes`, `Two Hand Maces`, `Quarterstaves`, `Crossbows`, `Traps`, `Talismans` (Primal shapeshifting weapons).
- **Off-Hand (10 categories)**: `Quivers`, `Shields (str)`, `Shields (dex)`, `Shields (int)`, `Shields (str_dex)`, `Shields (str_int)`, `Shields (dex_int)`, `Bucklers`, `Foci`.
- **Armour (`Gloves`, `Boots`, `Body Armours`, `Helmets`)**: Split into **6–7 attribute archetypes** per slot (`str`, `dex`, `int`, `str_dex`, `str_int`, `dex_int`, `str_dex_int` for Body Armours). Mod pools (e.g., Deflection on `dex`, Energy Shield Recharge/Faster Start on `int`, Armour applies to Elemental Damage on `str`) are strictly gated by the base's attribute tags.
- **Jewellery & Utility**: `Amulets`, `Rings`, `Belts`, `Life Flasks`, `Mana Flasks`, `Charms` (12 immunity/guard charm bases replacing utility flasks).
- **Jewels**: `Ruby` (Red/Strength/Melee/Fire), `Emerald` (Green/Dexterity/Projectile/Cold/Lightning), `Sapphire` (Blue/Intelligence/Spell/Minion/Energy Shield), `Diamond`, plus **`Time-Lost`** radius variants (`Time-Lost Ruby`, `Time-Lost Emerald`, `Time-Lost Sapphire`, `Time-Lost Diamond`) that modify small and notable passives inside a jewel socket radius.
- **Trial of the Sekhemas Relics (7 types)**: `Urn`, `Amphora`, `Vase`, `Seal`, `Coffer`, `Tapestry`, `Incense` (managed in DPB2 via `StashUi.RelicTab` / `GuildStashUi.RelicTab`).
- **Precursor Tablets (8 types)**: `Breach`, `Expedition`, `Delirium`, `Ritual`, `Irradiated` (*Precursor*), `Overseer`, `Abyss`, `Temple`.
- **Waystones (3 tier brackets)**: `Waystones(Low)` (T1–T5), `Waystones(Mid)` (T6–T10), `Waystones(Top)` (T11–T16).

### 1.2 Engine & Combat Math Constants (`/us/GameConstants`)
Extracted from `GameConstants.datc64` (145 rows), `CharacterDefault` (96 rows), `MonsterDefault` (33 rows), `ExperienceLevels` (100 rows), and `TierLevel` (20 rows):

| Category | Constant Key | Value | Mechanical Meaning & DPB2 Impact |
| :--- | :--- | :--- | :--- |
| **Character Scaling** | `life_per_level` / `mana_per_level` | `12` / `4` | +12 Base Life and +4 Base Mana per character level; `strength_per_level = 0`, `dexterity_per_level = 0`, `intelligence_per_level = 0` |
| **Character Scaling** | `accuracy_rating_per_level` / `evasion_rating_per_level` | `3` / `300` | Base accuracy and evasion gained per level |
| **Damage & Crit** | `base_critical_hit_damage_bonus` | `100` | Base Critical Hit Damage Bonus is **+100%** (200% total damage before multipliers) |
| **Defensive Caps** | `base_maximum_all_resistances_%` | `75` | Default elemental & chaos resistance cap (`90%` hard engine ceiling via `MaxMaximumResistances`) |
| **Defensive Caps** | `maximum_physical_damage_reduction_%` / `base_maximum_chance_to_evade_%` | `90` / `95` | Armour PDR cap is `90%`; Evasion cap is `95%`; `can_evade_spells = 1` (evasion works against projectile/area hits unless un-evadable) |
| **Deflection** | `BasePercentDamageDeflected` / `MaximumDeflectRatingPercent` | `40` / `100` | Deflected hits prevent **40%** of incoming hit damage by default |
| **Ailment Durations & DPS** | `BleedingHitDamagePercentPerMinute` | `900` (`15%/s`) | Base Bleed is `15%` of physical hit/sec for `5.0s` (`BaseBleedDuration = 5000ms`); moving targets take `200%` (`BleedingMovingDamagePercentOverride` -> `30%/s`) |
| **Ailment Durations & DPS** | `IgniteHitDamagePercentPerMinute` | `1200` (`20%/s`) | Base Ignite is `20%` of fire hit/sec for `4.0s` (`BaseIgniteDuration = 4000ms`) |
| **Ailment Durations & DPS** | `PoisonHitDamagePercentPerMinute` | `1200` (`20%/s`) | Base Poison is `20%` of physical+chaos hit/sec for `2.0s` (`BasePoisonDuration = 2000ms`, `base_number_of_poisons_allowed = 1`) |
| **Shock & Chill** | `BaseShockMagnitude` / `ChillMaxEffect` | `20` / `50` | Base Shock increases damage taken by `20%` (`MaxShockEffect = 100`, `8000ms`); Chill caps at `50%` slow (`8000ms`) |
| **Thresholds** | `PlayerAilmentThresholdLifeFactor` / `PlayerLightStunThresholdLifeFactor` | `0.5` / `0.5` | Player Elemental Ailment and Light Stun thresholds default to **50% of Maximum Life** |
| **Culling Strike** | `Normal`/`Magic`/`Rare`/`UniqueCullingStrikeThreshold` | `35%` / `20%` / `10%` / `5%` | PoE2 Culling Strike thresholds scale dynamically by `Monster.Rarity`! Combat routines (`IRoutine`) must check `35/20/10/5%` rather than PoE1's flat `10%` |
| **Presence & Swaps** | `base_presence_radius` / `base_weapon_swap_duration_ms` | `40` (`4m`) / `250ms` | Default aura/presence radius is `40` decimeters (`4m`); weapon set swap takes `250ms`; crossbow ammo switch takes `300ms` |
| **Gold Vendor Formula** | `SellPriceMultiplier` / `IdentifiedRareMultiplier` / `UnidentifiedRareMultiplier` | `0.11` / `2` / `6` | Unidentified Rares (`6x`) have a higher base multiplier before affix gold values are added, whereas Identified Rares (`2x` base + sum of affix values) scale with high-tier mods |

### 1.3 PoE2 Crafting Subsystems on PoE2DB
1. **Augments (`/us/Augment` — 313 Socketables)**:
   - Includes **Runes** (`Lesser`, `Normal`, `Greater`, `Perfect` tiers across `Desert`, `Glacial`, `Storm`, `Iron`, `Body`, `Mind`, `Rebirth`, `Inspiration`, `Stone`, `Resolve`, `Vision`), **Lineage / Named Runes** (`Farrul's Rune of the Chase`, `Countess Seske's Rune of Archery`, `Saqawal's Rune of the Sky`, etc.), **Soul Cores** (Atmohua, Cholotl, Zantipi, Azcapa, Topotante, Quipolatl, Tzamoto, Xopec, Zalatl, Jiquani, Tacati, Citaqualotl, Puhuarte, Opiloti, Guatelitzi), **Idols**, and **Talismans**.
   - **Slot-Conditional & `Bonded` Modifiers**: Every augment defines separate stat lines for `Martial Weapon`, `Wand or Staff`, `Armour`, or specific slots (`Boots`, `Body Armour`, `Gloves`, `Helmet`, `Caster Weapon`), plus **green `Bonded:` bonus stats** unlocked by Shaman/Rune-bonding passives.
2. **Omens (`/us/Omens` — 50 Meta-Crafting Consumables)**:
   - Right-clicked in player inventory (`InventoryUi.InventoryControl_Main`) to arm a buff/state flag consumed on the next currency action:
     - **Targeted Prefix/Suffix Manipulation**: `Omen of Sinistral/Dextral Exaltation` (Exalt adds only Prefix/Suffix), `Omen of Sinistral/Dextral Erasure` (Chaos removes only Prefix/Suffix), `Omen of Sinistral/Dextral Annulment` (Annul removes only Prefix/Suffix), `Omen of Sinistral/Dextral Alchemy` (Alch rolls max Prefixes/Suffixes), `Omen of Sinistral/Dextral Coronation` (Regal adds Prefix/Suffix), `Omen of Sinistral/Dextral Crystallisation` (Perfect/Corrupted Essence removes only Prefix/Suffix), `Omen of Sinistral/Dextral Necromancy` (Desecration adds only Prefix/Suffix).
     - **Tier & Tag Determinism**: `Omen of Whittling` (next Chaos Orb removes the **lowest required-level** modifier), `Omen of Homogenising Exaltation` / `Coronation` (next Exalt/Regal adds a mod sharing a tag with existing mods), `Omen of Catalysing Exaltation` (consumes Catalyst quality on Rings/Amulets/Belts to weight matching mod tags), `Omen of Greater Exaltation` / `Greater Annulment` (adds/removes 2 mods at once).
     - **Abyss / Boss Desecration Omens**: `Omen of the Sovereign` (guarantees an `Ulaman` mod), `Omen of the Liege` (guarantees an `Amanamu` mod), `Omen of the Blackblooded` (guarantees a `Kurgal` mod), `Omen of Abyssal Echoes` (rerolls Well of Souls options once), `Omen of Light` (Annulment removes only a Desecrated mod), `Omen of Putrefaction` (transforms item into 6-desecrated-mod rare).
     - **Unique & Sanctification**: `Omen of the Ancients` (Chance Orb upgrades ANY base of the same item class into a Unique of that class), `Omen of Sanctification` (sanctifies a rare item, locking it and multiplying mod magnitudes by `0.80x`–`1.20x`).
3. **Desecrated Modifiers (`/us/Desecrated_Modifiers`)**:
   - Applied via Preserved Bones (`Gnawed`, `Preserved`, `Ancient` Jawbone, Rib, Collarbone, Cranium, Vertebrae) and unveiled at the **Well of Souls**:
     - `32` Jewel Desecrated Modifiers (`Lightless` prefixes / `of the Abyss` suffixes).
     - `198` Equipment Desecrated Modifiers (`Amanamu's`, `Kurgal's`, `Ulaman's`, `ilvl 65`).
     - `19` Waystone Desecrated Modifiers (`11` Prefixes, `8` Suffixes).
4. **Liquid Emotions (`/us/Liquid_Emotions` — 27 Delirium Items)**:
   - `Diluted`, `Normal`, `Concentrated`, `Potent`, and `Ancient` tiers across `Ire`, `Guilt`, `Greed`, `Paranoia`, `Envy`, `Disgust`, `Despair`, `Fear`, `Suffering`, `Isolation`, `Melancholy`, `Ferocity`, and `Contempt`.
   - Used for: (1) **Amulet Instilling** (`875` Passive Tree Notables mapped to 3-emotion recipes), (2) **Waystone Delirium Layering**, and (3) **Jewel Deterministic Crafting** (removes 1 random mod on a 4-mod Basic or Time-Lost Jewel and adds a specific Delirium jewel modifier).

---

## 2. RePoE PoE2 (`https://repoe-fork.github.io/poe2/`)

**Role**: Machine-readable static JSON export of PoE2 `.datc64` and stat translation files (currently tracking **PoE2 `0.5.5.7`**).

> [!IMPORTANT]
> **URL Resolution Quirk**: The HTML directory index at `https://repoe-fork.github.io/poe2/` renders links with a relative `.data/` prefix (e.g., `.data/mods.min.json`), which returns HTTP `404`. Always fetch datasets directly from the root path `https://repoe-fork.github.io/poe2/<filename>.min.json` (or `.json`), which returns HTTP `200`.

### 2.1 Complete Dataset Catalog (21 Root JSON Files + 5 Subdirectories)

| Endpoint (`https://repoe-fork.github.io/poe2/...`) | Size (`.min.json`) | Record Count | Schema & DPB2 Integration Purpose |
| :--- | :--- | :--- | :--- |
| `mods.min.json` | `8.77 MB` | `16,911` mods | Keyed by Mod ID (`Strength1`, etc.). Fields: `adds_tags`, `domain`, `generation_type` (`prefix`, `suffix`, `unique`, `corrupted`, `enchantment`, `desecrated`), `generation_weights`, `grants_effects`, `groups`, `implicit_tags`, `is_essence_only`, `name`, `required_level`, `spawn_weights`, `stats` (`[{id, min, max}]`), `type`. |
| `mods_by_base.min.json` | `3.65 MB` | Per-tag tree | Pre-indexed mod pools and weights grouped by base item class and tag hierarchy. *(Note: Contains an empty string `""` key; parse with `System.Text.Json` or `Newtonsoft.Json.Linq.JObject`, not PowerShell 5.1 `ConvertFrom-Json`.)* |
| `base_items.min.json` | `3.11 MB` | `5,496` bases | Keyed by **`Metadata/Items/...`** — **1:1 match with DPB2 `Item.Metadata` / `DatBaseItemTypeWrapper.MetadataId`**. Fields: `domain`, `drop_level`, `implicits`, `inventory_height`, `inventory_width`, `item_class`, `name`, `properties` (`armour`, `evasion`, `energy_shield`, `movement_speed`, `block`, `attack_time`, `critical_strike_chance`, `physical_damage_min/max`, `range`), `release_state`, `requirements` (`level`, `strength`, `dexterity`, `intelligence`), `tags`, `visual_identity`. Also split by class under `/poe2/base_items/<Class>.min.json`. |
| `stats_by_file.min.json` | `9.53 MB` | Multi-file | Maps every stat translation file (`stat_descriptions.csd`, `skill_stat_descriptions.csd`, etc.) to internal stat IDs (`DPB2` `LokiPoe.StringStatTypeGGG` / `StatTypeGGG`). Individual files are in `/poe2/stat_translations/`. |
| `stat_value_handlers.min.json` | `289.9 KB` | `74` handlers | **Critical for DPB2 `Item.Stats` math**: Defines exact C++ stat value transformers (`per_minute_to_per_second`, `divide_by_one_hundred`, `divide_by_ten_1dp`, `milliseconds_to_seconds`, `negate`, `mod_value_to_item_class`, `60%_of_value`) used to convert raw integer memory stats in `Item.Stats` into human-readable tooltip floats. |
| `skills.min.json` | `14.37 MB` | `8,350` skills | Active/support skill definitions, per-level stat progressions, cast times, cooldowns, and gem conversions. |
| `skill_gems.min.json` | `955.8 KB` | `1,191` gems | Gem cutting requirements, recommended supports, gem tags, and attribute scaling weights. |
| `augments.min.json` | `206.6 KB` | `313` items | Complete socketable Rune, Soul Core, Idol, and Talisman slot-conditional stat tables. |
| `uniques.min.json` | `115.2 KB` | `449` uniques | Unique item names, base classes, visual identities, and item classes. |
| `world_areas.min.json` | `1.08 MB` | `448` areas | Area IDs (`DatWorldAreaWrapper.Id`), act, area level, boss metadata, waypoint flags, and connected area graph edges. |
| `buffs.min.json` | `852.1 KB` | `3,218` buffs | Internal buff IDs (`Actor.Auras` / `Buff.Name` in DPB2), categories, and stat definitions. |
| `keywords.min.json` | `238.1 KB` | `1,030` terms | Official in-game hover glossary definitions (e.g., *Deflect*, *Electrocute*, *Pin*, *Heavy Stun*, *Spirit*, *Bonded*). |
| `tags.min.json` & `item_classes.min.json` | `16.4 KB` / `9.8 KB` | `1,339` / `118` | Canonical tag list and item class category mappings (`elder_tag`, `shaper_tag`, `category`, `category_id`). |
| `default_monster_stats.min.json` | `36.3 KB` | `100` levels | Monster base life, physical damage, evasion, accuracy, armour, and experience by area level `1`–`100`. |
| `characters.min.json` & `ascendancies.min.json` | `9.8 KB` / `4.3 KB` | `12` / `37` | Base class starting attributes (`Warrior`, `Mercenary`, `Hunter`, `Monk`, `Witch`, `Sorceress`, `Druid`, `Marauder`, `Duelist`, `Templar`, `Shadow`, `Scion`) and Ascendancy IDs. |
| `cost_types.min.json`, `active_skill_types.min.json`, `gem_tags.min.json` | `2–4 KB` | `18` / `290` / `67` | Resource cost format strings (`Mana`, `Life`, `ES`, `Rage`, `Glory`, `Spirit`) and skill type enums. |
| `passive_skill_trees/*.min.json` | `5 trees` | Full graphs | `Default.min.json` (Character Passive Tree), `Atlas.min.json`, `BrequelTree.min.json`, `EndgameMap.min.json`, `Royale.min.json`. |

---

## 3. poe.ninja (`https://poe.ninja/poe2/economy` & `/poe2/builds`)

**Role**: Live PoE2 Currency Exchange economy tracker and top ladder character build aggregator.

### 3.1 Public PoE2 Currency Exchange API (Live-Verified)
Unlike PoE1 (which relies on public stash tab scraping for most categories), `poe.ninja/poe2/economy` pulls directly from GGG's **Currency Exchange API** in hourly snapshots.

- **Base Endpoint**:
  ```http
  GET https://poe.ninja/poe2/api/economy/exchange/current/overview?league={LeagueName}&type={CategoryType}
  ```
  *(Example League: `Forbidden%20Rites`, `HC%20Forbidden%20Rites`, `Standard`)*

- **13 Verified Active `type` Categories**:
  1. `Currency` (`50` items — Divine, Exalted, Chaos, Mirror, Annulment, Chance, Fracture, Vaal, Artificer's, Jeweller's, etc.)
  2. `Fragments` (`26` items — Breachstones, Simulacrum, Audience with the King, Cowardly/Deadly/Victorious Fate, Crisis fragments)
  3. `Runes` (`130` items — Lesser/Normal/Greater/Perfect Runes & Lineage Runes)
  4. `SoulCores` (`52` items — Trial of Chaos Soul Cores & Talismans)
  5. `Idols` (`35` items — Socketable Idols)
  6. `UncutGems` (`42` items — Uncut Skill, Spirit, and Support Gems by level `1`–`20`)
  7. `LineageSupportGems` (`77` items — Drop-only Lineage Support Gems)
  8. `Essences` (`59` items — Lesser, Normal, Greater, Perfect, and Corrupted Essences: *Hysteria*, *Delirium*, *Horror*, *Insanity*, *Abyss*)
  9. `Ritual` (`39` items — **All tradeable Omens** including `Omen of Whittling`, `Sinistral/Dextral Erasure`, `Homogenising Exaltation`, `Sanctification`, `Ancients`)
  10. `Delirium` (`26` items — All Liquid Emotions)
  11. `Breach` (`28` items — Flesh, Neural, Carapace, Uul-Netol's, Xoph's, Tul's, Esh's, Chayula's Catalysts & Splinters)
  12. `Expedition` (`18` items — Exotic Coinage, Broken Circle / Black Scythe / Order / Sun Artifacts)
  13. `Abyss` (`15` items — Gnawed, Preserved, and Ancient Jawbones, Ribs, Collarbones, Craniums, Vertebrae)

- **Response Schema**:
  ```json
  {
    "core": {
      "items": [
        { "id": "divine", "name": "Divine Orb", "category": "Currency", "detailsId": "divine-orb" },
        { "id": "exalted", "name": "Exalted Orb", "category": "Currency", "detailsId": "exalted-orb" },
        { "id": "chaos", "name": "Chaos Orb", "category": "Currency", "detailsId": "chaos-orb" }
      ],
      "rates": { "exalted": 659.5, "chaos": 9.591 },
      "primary": "divine",
      "secondary": "chaos"
    },
    "lines": [
      {
        "id": "mirror",
        "primaryValue": 1612.0,
        "volumePrimaryValue": 1612.0,
        "maxVolumeCurrency": "divine",
        "maxVolumeRate": 0.0006203,
        "sparkline": { "totalChange": 9.18, "data": [1.02, 5.4, 9.18] }
      }
    ],
    "items": [
      { "id": "mirror", "name": "Mirror of Kalandra", "image": "/gen/image/...", "category": "Currency", "detailsId": "mirror-of-kalandra" }
    ]
  }
  ```
- **DPB2 Integration**: A C# `CurrencyExchangePricingService` can fetch all 13 endpoints on bot startup (or every 30 minutes) to compute exact **Divine / Exalted / Chaos** values for every currency, Omen, Essence, Rune, Soul Core, Catalyst, Liquid Emotion, and Uncut Gem before placing orders via `LokiPoe.InGameState.CurrencyExchangeUi`.

### 3.2 Builds Aggregator (`https://poe.ninja/poe2/builds`)
- Indexes over `124,000+` top ladder characters per league with full equipped item mods, `SkillGemPanelUi` active/support links, Passive Tree heatmaps, Anointed Amulet notables, and Ascendancy distribution.
- Useful for generating **meta stat-weight profiles** (`ItemEvaluatorProfile`) by observing which unique items, base types, and keystones dominate high-level softcore and hardcore ladders.

---

## 4. Craft of Exile PoE2 (`https://www.craftofexile.com/?game=poe2` & `https://beta.craftofexile.com/?game=poe2`)

**Role**: Probability calculator, interactive item crafting emulator, and Monte Carlo state-machine simulator for PoE2 (`v0.5.5.5`).

### 4.1 How PoE2 Modifier Weightings Are Recovered (`/weightings?game=poe2`)
In PoE2, **Grinding Gear Games removed modifier spawn weights from the client `.datc64` files** (leaving `spawn_weights` empty in raw datamines). Craft of Exile solves this using two community methodologies:
1. **Recombinator Probability Inversion (Krakenbul & Prohibited Library Discord)**:
   - The in-game PoE2 Recombinator UI displays the exact percentage chance for selected modifiers to transfer onto the recombined item.
   - Because Recombinator transfer math is a deterministic function of relative modifier weights within the target item's pool, **Krakenbul** and researchers in the **Prohibited Library Discord (`#poe2-recombinator-chat`)** inverted the Recombinator formula across thousands of mod pairs to recover the exact server-side modifier weights for all recombinable equipment classes (`Armour`, `Weapons`, `Jewellery`, `Offhand`).
2. **Trade Distribution & Breakpoint Normalization**:
   - For non-recombinable item classes (`Charms`, `Jewels`, `Tablets`, `Waystones`, `Relics`, `Flasks`), Craft of Exile samples low-cost trade listings (`<= 5 Exalted Orbs` to avoid survivor bias toward high-tier meta mods), counts tier frequencies across item level breakpoints, and normalizes against the Recombinator weight curve.

### 4.2 Beta PoE2 Crafting Engine (`https://beta.craftofexile.com/?game=poe2`)
- **Calculator (`package_worker_calculator_processor_poe2.js`)**: Computes exact (`True calculation`) or Monte Carlo probabilities and currency/omen costs across 15 Base Groups (`Body Armour`, `Boots`, `Charm`, `Flask`, `Gloves`, `Helmet`, `Jewel`, `Jewellery`, `Offhand`, `One-Handed Weapon`, `Relic`, `Strongboxes`, `Tablet`, `Two-Handed Weapon`, `Waystone`), including **Runeforged** and **Runemastered** special bases.
- **Emulator**: Interactive sandbox supporting every PoE2 crafting action:
  - Standard currencies (`Transmutation`, `Augmentation`, `Regal`, `Exalted`, `Chaos`, `Annulment`, `Alchemy`, `Chance`, `Divine`, `Vaal`, `Fracturing Orb`).
  - **All PoE2 Essences** (`Lesser`, `Normal`, `Greater`, `Perfect`, `Corrupted`).
  - **All PoE2 Omens** (`Whittling`, `Homogenising`, `Catalysing`, `Sinistral/Dextral`, `Sanctification`, `Putrefaction`, `Light`).
  - **Desecration & Well of Souls Reveal** (including `Amanamu`, `Kurgal`, `Ulaman` boss omens).
  - **Recombinator** (with Donor item import and weight-based success calculation), **Sanctifying**, **Splitting**, and **Intangibility / Strands**.
- **Simulator (`package_worker_simulator_processor_poe2.js`)**: Multi-step branching flowchart (`If mod group X >= Tier Y -> Apply Omen Z + Currency W, Else -> Restart/Annul`) executed across 10,000–1,000,000 iterations in Web Workers.

---

## 5. Exiled Wealth PoE2 Stash Scanner (`https://github.com/jcossin03/exiledwealth-scanner`)

**Role**: Open-source (`AGPL-3.0`) **C# `.NET 10` (`net10.0-windows10.0.19041.0`)** desktop tray utility (`EwCapture` + `EwCapture.Core`) that prices a player's PoE2 Stash Tabs purely via passive screen capture without memory reading or input injection.

### 5.1 Why It Exists & Architectural Design
Because GGG's public OAuth Stash Tab API has had limited availability and aggressive rate limits for PoE2, `exiledwealth.com` engineered a zero-memory vision pipeline:
1. **Resolution Normalization (`Frame.NormalisedTo1440`)**:
   - Captures the PoE2 client window (`PathOfExileSteam.exe` / `PathOfExile.exe`) via GDI `CopyFromScreen` and rescales the left UI panel to a canonical `2560x1440` (`1440p`) coordinate frame (`StashLeft..StashRight`, `StashTop..StashBottom`).
2. **UI-Independent Special Tab Detection (`TabMatcher.cs`)**:
   - Instead of matching UI borders (which change between Keyboard/Mouse, Controller, and Ultrawide modes), `TabMatcher` fetches calibrated slot coordinate layouts (`GET https://exiledwealth.com/api/scanner/layouts`) and downloads the official GGG CDN `56x56` item icons for each slot.
   - It computes **Masked Normalized Cross-Correlation (`NCC`)** over the non-transparent pixels (`alpha > 128`) of each slot:
     $$\text{NCC} = \frac{\sum_{i} (S_i - \mu_S)(T_i - \mu_T)}{\sqrt{\sum_{i} (S_i - \mu_S)^2 \sum_{i} (T_i - \mu_T)^2}}$$
   - Because empty slots in PoE2 special tabs (Currency, Essences, Delirium, Ritual, Breach, Socketables) still render a dimmed silhouette of the item icon, **zero-mean NCC matches both full and empty slots** (`MinScore = 0.30`, `MinLead = 0.10`), simultaneously identifying which tab type is open and solving for any `(OffsetX, OffsetY)` viewport shift!
3. **Stack Size Template Matching (`CountReader.cs` & `Resources/digits.json`)**:
   - Reads the stack count text box above each slot (`BoxWidth = 54`, `BoxHeight = 20`) using pre-baked glyph templates in `digits.json` (`0`–`9`), complemented by Windows `Windows.Media.Ocr` in `TabNameReader.cs`.
4. **Comparison with DPB2**:
   - Inside DPB2, bots do **not** need screen OCR to read stash tabs (`LokiPoe.InGameState.StashUi` reads `Inventory.Items` and `StashUi.RelicTab` directly from memory). However, `exiledwealth-scanner`'s `GET https://exiledwealth.com/api/scanner/layouts` endpoint and `NormalisedTo1440` coordinate calibration are an excellent reference for external overlay tools or verifying special-tab slot geometries.

---

## 6. Path of Regex 2 (`https://poe2.re/`) & Renly's Tools (`https://renlys.tools/`)

**Role**: Specialized regex generators engineered for PoE2's **strict `250-character` limit** on in-game Stash, Vendor, Waystone, Tablet, and Relic highlight search boxes.

### 6.1 Path of Regex 2 (`https://poe2.re/`)
- **6 Dedicated Generators (Routes)**:
  1. **`/vendor` (Vendor Regex)**: Generates compact regexes for campaign/town NPC shopping:
     - **Movement Speed**: `10%`, `15%`, `20%`, `25%`, `30%` (`30%` requires `ilvl 70+`).
     - **Spirit**: Any Spirit roll on Amulets/Body Armours/Sceptres.
     - **Skill Gem Levels**: `+Level of all Skills` (`Amulets`), `+Minion Skills` (`Sceptres`, `Helmets`, `Amulets`), `+Melee Skills` (`Gloves`, `Amulets`, `Martial Weapons`), `+Projectile Skills` (`Amulets`, `Bows`, `Crossbows`, `Quivers`), and `+Spell / Fire / Cold / Lightning / Chaos / Physical Spell Skills` (`Wands`, `Staves`, `Foci`, `Amulets`).
     - **Damage, Attributes & Defences**: Added Physical/Fire/Cold/Lightning/Chaos, Attack/Cast Speed, Crit Chance/Bonus, Life, Mana, Resistances, Rarity, Quality, Sockets, and `Item Level` / `Character Level` constraints.
  2. **`/waystone` (Waystone Regex)**: Positive ("I want these mods") and negative ("Avoid brick mods", e.g., *Cannot Regenerate*, *Elemental Weakness*, *Temporal Chains*, *Less Recovery Rate*, *Monster Crit*, *Burning/Shocked/Chilled Ground*) regex builder with Waystone Drop Chance / Pack Size / Magic & Rare Monster thresholds.
  3. **`/tablet` (Precursor Tablet Regex)**: Filters Precursor Tablets across all 8 league mechanics (`Breach`, `Expedition`, `Delirium`, `Ritual`, `Irradiated`, `Overseer`, `Abyss`, `Temple`).
  4. **`/relic` (Trial of the Sekhemas Relic Regex)**: Filters `Urn`, `Amphora`, `Vase`, `Seal`, `Coffer`, `Tapestry`, and `Incense` relics (e.g., *Honour Resistance*, *Maximum Honour*, *Merchant Choices*, *Additional Rooms Revealed*, *Relic Drop Quantity*).
  5. **`/item` (General Item Regex)** & **`/favorites`**: Multi-language support across `10` locales (`en`, `ru`, `ko`, `zh-TW`, `zh-CN`, `de`, `fr`, `ja`, `es`, `pt`).

### 6.2 Renly's Tools (`https://renlys.tools/`)
- **414-Modifier Tier-Aware Stash Highlight Compressor**:
  - Designed specifically for bulk dump-tab sorting and high-speed crafting sessions (`Global` mode across all 414 PoE2 mod families or `Per-Slot` mode for Weapons, Off-Hands, Armours, Jewellery, Jewels, Flasks & Charms).
  - Lets the user pick a **minimum tier threshold** per mod family (e.g., `Tier 1–3 Maximum Life` out of 13 tiers, `Tier 1–2 Spirit` out of 8 tiers, `Tier 1–2 Movement Speed` out of 6 tiers) and synthesizes a shortest-unique-substring + numeric range regex guaranteed to stay under `250` characters without colliding with unwanted mod strings.

---

## 7. PathOfTrading (`https://github.com/Aurecueil/PathOfTrading`) & Public R2 Currency API (`https://data.aurecueil.uk`)

**Role**: Open-source **Tauri v2 (Rust) + SvelteKit (TypeScript)** native desktop trade workspace for PoE2 & PoE1, backed by a public Cloudflare R2 Currency Exchange data pipeline.

### 7.1 Desktop Application Architecture (`Aurecueil/PathOfTrading`)
1. **Infinite-Canvas Trade Board (`src/routes/projects/[id]`)**:
   - Replaces dozens of browser tabs with project canvases containing draggable **Search Panels** (`SearchPanel.svelte`), **Result Panels**, **Comparison Panels** (side-by-side stat diffing), **Pinned Items**, and **Notes**.
2. **Weighted Sum V2 Stat Group Presets (`src/lib/trade/stat_group_presets.json`)**:
   - Ships curated `weighted_v2` stat filter groups (`Total Elemental Resistance`, `All Attributes`, `Flat Elemental Damage to Attacks`, `Spell Crit + Cast Speed`, `EHP Defence Pools`) compatible with GGG's `/api/trade2` query schema.
3. **Multi-Window Token-Bucket Rate Limiter (`src-tauri/src/trade/limiter.rs`)**:
   - Parses GGG's `X-Rate-Limit-Account`, `X-Rate-Limit-Account-State`, `X-Rate-Limit-Ip`, and `X-Rate-Limit-Ip-State` headers dynamically across all 5 sliding windows (`Account 8:5s`, `IP 12:4s`, `16:12s`, `50:300s`, `1000:21600s`).
   - Detects **"Phantom Hits"** (when GGG's edge servers increment the rate-limit state counter by more than 1 for a single request) and automatically pre-throttles outgoing search/fetch calls (`buffer = 1` or `2` tokens below ceiling) so the account never triggers a `Retry-After` lockout.
4. **Live Search WebSocket & In-Game Actions (`src-tauri/src/trade/live.rs`, `tp.rs`, `whisper.rs`)**:
   - Maintains authenticated WebSocket connections to `wss://www.pathofexile.com/api/trade2/live/poe2/{league}/{queryId}` using `POESESSID` stored in the OS keychain (`keyring`), automatically fetches new item listings in batches of 10, and supports 1-click Whisper or Direct Hideout Teleport (`/api/trade2/whisper`).

### 7.2 Public Cloudflare R2 Currency Exchange API (`https://data.aurecueil.uk`)
Documented in `docs/about.md` and `src/lib/trade/pricing.ts` (`src-tauri/src/bin/fetch_prices.rs`), PathOfTrading operates an automated backend that pulls GGG's official public Currency Exchange API every hour and publishes compact, zero-auth JSON matrices to **`https://data.aurecueil.uk`**:

- **Index Endpoint**: `GET https://data.aurecueil.uk/index.json`
  - Lists last-updated Unix timestamps and active leagues across `poe2`, `pc`, `sony`, and `xbox` (e.g., for `poe2`: `Forbidden Rites`, `HC Forbidden Rites`, `Runes of Aldur`, `HC Runes of Aldur`, `Standard`, `Hardcore`).
- **PoE2 Live Exchange Matrix**: `GET https://data.aurecueil.uk/poe2/current.json` (and historical `poe2/archive.json`)
  - **Schema (`CompactCurrencyData`)**:
    ```json
    {
      "v": 2,
      "updated": 1794070800,
      "items": ["divine", "exalted", "chaos", "..."],
      "names": ["Divine Orb", "Exalted Orb", "Chaos Orb", "..."],
      "icons": ["/image/Art/2DItems/Currency/...", "..."],
      "leagues": {
        "Forbidden Rites": {
          "ts": [1794067200, 1794070800],
          "rows": [
            [0, 1, -1, 1, 1, 659, 660, 1, 4520, 2980100]
          ]
        }
      }
    }
    ```
  - **10-Element Row Tuple (`[have, want, via, tsIdx, buyH, buyW, sellH, sellW, volH, volW]`)**:
    - `have`, `want`, `via`: Integer indices into the `items` array (`via == -1` means direct pair; `via >= 0` means triangular route through an intermediate currency).
    - `tsIdx`: Index into the league's `ts` timestamp array.
    - `buyH` / `buyW`: Best bid ratio (`buyW / buyH` = how much `want` you pay per `have`).
    - `sellH` / `sellW`: Best ask ratio (`sellH / sellW` = how much `want` you receive when selling `have`).
    - `volH` / `volW`: Hourly traded volume for both sides of the pair!

---

## 8. Cross-Reference: How to Combine These 8 Sources in a DPB2 Studio Workflow

| DPB2 Bot / Plugin Subsystem | Primary External Data Source | Integration Pattern |
| :--- | :--- | :--- |
| **`ItemEvaluator` / Loot Filter & Tier Scoring** | **RePoE PoE2** (`mods.min.json`, `base_items.min.json`, `stat_value_handlers.min.json`) + **Craft of Exile** (`/weightings?game=poe2`) | Map `Item.Metadata` -> `base_items.min.json` and `Item.Stats` (`StatTypeGGG`) -> `stat_value_handlers.min.json` to normalize raw memory ints and compute percentile roll quality against max ilvl tiers. |
| **Combat Routine (`IRoutine`) Thresholds & Ailments** | **PoE2DB** (`/us/GameConstants`) | Enforce rarity-scaled Culling Strike thresholds (`35%` Normal, `20%` Magic, `10%` Rare, `5%` Unique), `40dm` (`4m`) presence radius checks, and `250ms` weapon-swap / `300ms` crossbow-ammo cooldown allowances. |
| **`CurrencyExchangeUi` Arbitrage & Auto-Liquidation** | **`poe.ninja` Exchange API** + **`data.aurecueil.uk/poe2/current.json`** | Use `poe.ninja` for quick single-value Divine/Exalted/Chaos reference prices across all 13 categories, and `data.aurecueil.uk/poe2/current.json` for bid-ask spread (`buyW/buyH` vs `sellH/sellW`) and hourly liquidity (`volH`/`volW`) before submitting `CurrencyExchangeUi` orders. |
| **Omen / Essence / Liquid Emotion Crafting Task (`ITask`)** | **PoE2DB** (`/us/Omens`, `/us/Liquid_Emotions`, `/us/Desecrated_Modifiers`) + **Craft of Exile Emulator/Simulator** | Validate crafting state machines in Craft of Exile's Simulator first, then implement the exact Omen activation + currency application loop in DPB2 (`InventoryControl.UseItem` -> `CurrencyTab`). |
| **In-Game Stash / Vendor / Waystone Search Input** | **`poe2.re`** & **`renlys.tools`** | Generate `< 250` char regex strings for manual dump-tab highlighting or hybrid UI search tasks, while using zero-hover `Item.Stats` / `Item.Affixes` evaluation inside automated C# `IBot`/`IPlugin` loops. |
| **GGG `/api/trade2` Rate-Limit Safety** | **`PathOfTrading`** (`src-tauri/src/trade/limiter.rs`) | Port the 5-window sliding token bucket + phantom-hit detector into any C# trade sniper or price-checker plugin so automated `/api/trade2` queries never trigger HTTP `429` lockouts. |

---

## 9. ExileData Keyless Static CDN (`data.exiledata.dev`) & Automated Sync (`Sync-ExileData.ps1`)

- **Endpoints (No API Key Required):**
  - Patch index: `https://data.exiledata.dev/index.json`
  - Patch manifest (SHA-256 checksums): `https://data.exiledata.dev/poe2/{patch}/manifest.json`
  - Individual `.min.json` tables & translations: `https://data.exiledata.dev/poe2/latest/{file}` (resolves via redirect with `x-exiledata-patch` header)
  - PoB passive tree zip: `https://data.exiledata.dev/poe2/{patch}/poe2-{patch}-pob-tree-0_5.zip`
  - *Note:* `api.exiledata.dev/v1` requires a manually issued `x-api-key` and currently only serves `/v1/{game}/bases` (`0.2.0` preview); prefer `data.exiledata.dev` for all studio workflows.
- **Automated Sync (`scripts/Sync-ExileData.ps1`):**
  - Downloads and SHA-256-verifies core `poe2/latest` tables into `evidence/exiledata/poe2/<patch>/`.
  - Generates `evidence/poe2-stat-scales.json` (`552` normalized stat keys from `stat_descriptions.min.json` + `stat_value_handlers.min.json`, consumed at runtime by `Poe2LootTriageEngine.NormalizeStatValue`).
  - Generates `crafting-reference.json` (`essences`, `augments`, `liquid_emotions`, `mods_by_base`) and `areas-and-maps-reference.json` (`world_areas`, `endgame_maps`).
  - Enriches `evidence/poe2-unique-renderart-catalog.json` (`454` entries) with GGPK `visual_identity.dds_file` and `gold_price` while preserving existing `poe2scout.com` prices.
  - Supports `-IncludePobTree` (opt-in 92 MB `pob_tree` archive) and `-RefreshScoutPrices`.
- **Implementation Gotchas:**
  - `data.exiledata.dev` blocks Python's default `urllib` User-Agent (`403 Forbidden`); send `User-Agent: Mozilla/5.0` or use PowerShell `Invoke-WebRequest`.
  - In PowerShell 5.1, `$PSScriptRoot` is empty inside `param(...)` defaults; default path parameters to `""` and resolve with `$PSScriptRoot` inside the script body.
  - Read workspace JSON files in Python with `encoding="utf-8-sig"` to tolerate UTF-8 BOMs.
