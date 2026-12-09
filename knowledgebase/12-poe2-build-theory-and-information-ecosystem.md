# Path of Exile 2 Build Theory & Information Ecosystem

> **Reference Module**: First-principles guide to what makes a great **Path of Exile 2 (`PoE2`, Patch 0.5 / 0.5.5 *Forbidden Rites*)** build, PoE2-specific offensive and defensive mechanics, a **Bot-Friendliness Rubric**, and the complete directory of authoritative PoE2 build, database, and crafting tools.

---

## 1. What Makes a Great Path of Exile 2 Build?

Unlike PoE1—where most builds scale a single 6-linked skill with aura-stacking and automated flasks—PoE2 (`0.5.5`) is built around **resource-budgeted Spirit**, **multi-skill synergy**, **Weapon Set I/II specialization**, and **active avoidance/mitigation layers**. A top-tier PoE2 build satisfies five pillars simultaneously:

### 1.1 The Five Pillars of Build Quality

| Pillar | What It Means in PoE2 (`0.5.5`) | Concrete Endgame Benchmarks (T15–T16 / Pinnacle) |
| :--- | :--- | :--- |
| **1. Effective Hit Pool (EHP) & Recovery** | Survives one-shots and ground degens under `-60%` Area-Level Resistance Penalty (`AreaLevel 65+`). | **CI Shell**: `6,000–15,000+ ES` (`20k+` min-max) + `Convalescence` / ES Recharge.<br>**Life/Hybrid Shell**: `2,500–4,500+ Life` + `3,000+ ES` or high Evasion + **Deflection** (`40k–150k+ EHP`).<br>**Resists**: `75%` Fire/Cold/Lightning capped (Chaos `60%+` or `CI` immune). |
| **2. Reliable Damage Projection & Uptime** | Deals damage *while moving/dodging* without locking the character in lethal animation frames. | **Mapping**: `250k–1M+` PoB2 `FullDPS` with screen-wide clear (`Herald of Ice`, `Contagion`, `Twister`, `Minions`).<br>**Pinnacle Bossing**: `1M–10M+` burst or sustained `FullDPS` with Exposure/Curse/Mark uptime. |
| **3. Spirit & Mana Sustainability** | Balances **Spirit** (`+100` from Campaign + Sceptre/Chest/Amulet/Shield) across persistent buffs/minions, and solves **Mana** without flask dependency. | Zero mana-flask reliance via `Lavianga's Spirits`, `Mana on Kill` jewels, `Efficiency I/II`, or `Life/Mana Leech`. |
| **4. Mechanical Synergy & Weapon Swap** | Uses **Weapon Set I** for clear/mobility (e.g., `Whirling Slash` attack speed or `+Arrows` bow) and **Weapon Set II** for single-target bossing (`Snipe`, `Twister`, `Sceptre` aura/minions). | Separate passive tree allocations (`weapon_set` 1 vs 2) for clear speed vs boss crit/damage. |
| **5. Smooth Progression Curve** | Levels through Acts 1–4 + Interludes without bricking on gear RNG, and transitions cleanly into maps without a full-tree brick. | Functional on rare gear + 1–2 common Uniques (`Enfolding Dawn`, `Bones of Ullr`, `The Taming`, `Hyrri's Ire`) before scaling into Lineage Supports & Time-Lost Jewels. |

---

## 2. PoE2-Specific Scaling & Defensive Mechanics

### 2.1 Offensive Scaling Levers
- **`+Level of All [Spell / Minion / Projectile / Melee] Skills`**: The single highest-leverage stat in PoE2. Weapons (`Sceptres`, `Wands`, `Bows`), `Helmets`, `Amulets`, and `Foci` carry `+1` to `+5` gem levels, scaling base damage and minion HP/damage exponentially.
- **Lineage Supports (Endgame Multipliers)**: High-impact endgame supports such as **`Rakiata's Flow`** (inverts enemy elemental resistances—meaning you *drop* Exposure/Curses so high-res bosses take massive amplified damage), **`Garukhan's Resolve`** (huge crit multiplier), **`Dialla's Desire`** (gem quality), **`Olroth's Conviction`** (frenzy charge snapshotting), and **`Uul-Netol's Embrace`** / **`Kurgal's Leash`** / **`Vorana's Siege`**.
- **Exposure, Marks & Curses**: Early/mid-game builds rely on `Frost Bomb` (Elemental Exposure), `Elemental Weakness`, `Sniper's Mark` / `Freezing Mark` (Frenzy charges / Armour Break), and `Pain Offering` (Minion buff).
- **Gem Quality Stacking**: Especially on **Gemling Legionnaire** (`Advanced Thaumaturgy` + `Paragon` instill + `Kurgal` amulet suffix + `Dialla's Desire`), pushing gem quality past `20%` scales projectiles, speed, or maximum Rage (`Berserk`).

### 2.2 Defensive Shells in the `0.5.5` Meta
1. **Chaos Inoculation (`CI`) + Pure Energy Shield (`6k–24k ES`)**:
   - Dominates both Softcore and Hardcore (`Disciple of Varashta`, `Martial Artist`, `Lich`, `Infernalist`, `Oracle`).
   - Grants complete immunity to Chaos damage and Bleeding, freeing all suffix slots from Chaos Resistance.
   - **Rule of Thumb**: Do not allocate `CI` until you reach **~5,000–6,000 ES** (typically around Level 80–83) on pure ES bases (`Sacramental Robe`, `Vile Robe`).
2. **Evasion + Deflection**:
   - Core defense for `Deadeye`, `Pathfinder`, `Spirit Walker`, and `Gemling`. **Deflection** scales from Evasion Rating to grant substantial *less damage taken from hits*, paired with **Freeze** (`Ice Shot` / `Herald of Ice`) or **Pin** (`Tactician`) as proactive crowd control.
3. **Mind Over Matter (`MoM`) + Eldritch Battery (`EB`) + Pain Attunement**:
   - Popular on `Stormweaver`, `Oracle`, and `Gemling` caster builds (`Spark`, `Arc`, `Comet`), turning massive Mana pools into both EHP and spell scaling.
4. **Iron Reflexes / Armour + Block**:
   - Used by `Flameblast Gemling`, `Titan`, and `Warbringer` (`Shield Wall`), converting Evasion to Armour and pairing with high Block or `Sacred Rituals` physical mitigation.
5. **Runic Ward & Verisium Runeforging**:
   - Crafting/Runeforging items on the **Verisium Anvil** adds **Runic Ward** (enabling skills like `Powered by Verisium`) or implicit bonuses like `+5% Movement Speed` on `Bones of Ullr`.

---

## 3. Bot-Friendliness Rubric (`ForbiddenRitesSuite`)

Not every S-tier human build makes a good bot build. When evaluating a build for `ForbiddenRitesBot` / `ForbiddenRitesRoutine`, score it across five automation criteria:

| Criterion | Bot-Friendly (Ideal) | Bot-Hostile (Avoid or Requires Custom Routine) |
| :--- | :--- | :--- |
| **Targeting & Aiming** | Auto-targeting / AI-driven (`Minions`, `Spectres`, `Totems`, `Spark`, `Arc`, `ED/Contagion`). | Pixel-precise mouse placement (`Snipe` on frozen targets, `Whirling Slash` inside wind clouds without dodge-rolling). |
| **Button Complexity** | 1–2 active buttons + passive Spirit buffs (`Ruetoo Tactician`, `Minion Army`, `ED Lich`). | 4–6 button timed rotations (`Kelari` + `Ruzhan` + `Pain Offering` + `Frost Bomb` + `Mark` sequencing). |
| **Arena Dependency** | Consistent DPS in open or closed maps. | Relies on wall-bouncing (`Twister` struggles in huge open arenas like Arbiter). |
| **Survivability Under Latency** | High passive EHP (`CI` 8k–14k ES, minion meat-shields, `Block`, `Wolf Pack` 10% DR). | Glass-cannon evasion that relies on manual `Dodge Roll` timing (`Space`). |
| **Resource Friction** | Zero mana flask / zero weapon-swap dependency. | Strict Weapon Set I/II swap timing or manual mana-flask piano. |

---

## 4. Authoritative PoE2 Build & Data Information Ecosystem

| Resource | URL | Primary Use Case | Automation / Integration Notes |
| :--- | :--- | :--- | :--- |
| **Path of Building 2 (`PoB2`)** | [github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2) | Gold-standard DPS, EHP, passive tree, and gear simulator. | Cloned locally at `inputs/PathOfBuilding-PoE2`. Includes `HeadlessWrapper.lua`, `TradeQueryGenerator.lua`, and `BuildExportPoE2.lua`. |
| **PoE2 In-Game BuildPlanner** | `Documents/My Games/Path of Exile 2/BuildPlanner/*.build` | Native in-game passive, skill, and gear overlay. | JSON format documented at `pathofexile.com/developer/docs/game`; exported directly by PoB2. |
| **poe.ninja (PoE2)** | [poe.ninja/poe2/builds](https://poe.ninja/poe2/builds) & [poe.ninja/poe2/economy](https://poe.ninja/poe2/economy) | Live ladder meta share, keystones, skills, and currency/item prices. | Economy exchange API is public; builds/profiles are web-browsable (no open public bulk builds API). |
| **Maxroll.gg (PoE2)** | [maxroll.gg/poe2/build-guides](https://maxroll.gg/poe2/build-guides) | Structured Campaign-to-Min-Max written guides & planners. | Supports PoB2 export links (`maxroll.gg/poe2/pob/...`). |
| **Mobalytics (PoE2)** | [mobalytics.gg/poe-2/builds](https://mobalytics.gg/poe-2/builds) & [tier-list](https://mobalytics.gg/poe-2/tier-list) | Creator tier lists (Fubgun, Ruetoo, Jungroan, CaptainLance9) & community builds. | Great for tracking bleeding-edge meta shifts and league-starter tierings. |
| **PoE2DB** | [poe2db.tw/us/](https://poe2db.tw/us/) | Complete datamined encyclopedia (mods, ilvl tiers, runes, omens, uniques, bosses). | Also hosts PoB2 pastes (`poe2db.tw/pob/...`). |
| **Craft of Exile (PoE2)** | [craftofexile.com/?game=poe2](https://www.craftofexile.com/?game=poe2) | Affix weight tables, fossil/essence/omen/desecration odds & crafting simulator. | Essential for calculating expected currency cost of crafting vs buying on Trade2. |
| **poe2scout.com** | [poe2scout.com](https://poe2scout.com/) | Unique & currency price tracking with `IconUrl` Base64 metadata. | Source of our `401`-entry `poe2-unique-renderart-catalog.json`. |
| **FilterBlade (PoE2)** | [filterblade.xyz/?game=Poe2](https://www.filterblade.xyz/?game=Poe2) | Economy-synced `.filter` generator for ground loot visibility. | Syncs with live economy tiers. |
| **pobb.in** | [pobb.in](https://pobb.in/) | Lightweight PoB2 build-code hosting & web preview. | Directly supported by PoB2 `BuildSiteTools.lua`. |
| **Exiled Exchange 2 / Sidekick** | GitHub (`Kvan7/Exiled-Exchange-2`, `Sidekick-Poe/Sidekick`) | Open-source PoE2 price-checkers & pseudo-stat parsers. | Reference implementations for Trade2 JSON queries and pseudo-stat aggregation. |
| **poe2.re** | [poe2.re](https://poe2.re/) | `<250`-character regex generator for stash & waystone rolling. | Used for automated waystone/vendor/stash filtering. |
| **PoE2 Official Community Hub** | [pathofexile2.com/community](https://pathofexile2.com/community) | Official PoE2 news, `1.0.0`+ patch notes (`/post/...`), and launch FAQs. | Primary source for full-release patch notes and league announcements. |
| **PoE2 Wiki** | [poe2wiki.net/wiki/Path_of_Exile_2_Wiki](https://www.poe2wiki.net/wiki/Path_of_Exile_2_Wiki) | Community-maintained PoE2 mechanics, quest rewards, gem, and item wiki. | Cross-reference for Acts 1–6 quest rewards, Charms, and 1.0 mechanics. |
| **r/PathOfExile2** | [reddit.com/r/PathOfExile2](https://www.reddit.com/r/PathOfExile2/) | Real-time community PSAs, launch bugs, hotfix reactions, and QoL tips. | Useful for spotting Day-1 bugs, Charm/anoint tech, and undocumented changes. |
| **r/pathofexile2builds** | [reddit.com/r/pathofexile2builds](https://www.reddit.com/r/pathofexile2builds/) | Community build theorycraft, skill interactions, and budget/endgame pivots. | Good for validating real-world rotation feel (e.g., `Soul Extraction` burst usage). |
