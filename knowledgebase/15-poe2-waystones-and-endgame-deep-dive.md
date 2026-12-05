# Path of Exile 2 (PoE2) — Waystones & Endgame Deep Dive (Patch 0.5.x)

> **Sources**: Maxroll (`endgame-activities`, `atlas-of-worlds-and-mapping`, `pinnacle-bosses`), Mobalytics (`endgame-progression-asmodeus`, `endgame-overview`), Fextralife Wiki (`Endgame_Guide`), and `DreamPoeBot.dll` (`0.4.5.104+`) SDK contracts.

---

## 1. Unlocking Endgame & The Atlas of Worlds

- **Unlock Condition**: Complete Acts 1–4 and the 3 Interludes (~Level 65), then enter the **Vaal Ziggurat** and speak to **Doryani** and **Farrow**.
- **First Map**: Open the Waygate (Map Device) in the Ziggurat, rush straight to the boss, and complete it. This unlocks the **Map Device in your personal Hideout**.
- **Atlas Node States**:
  - **Blue**: Currently accessible.
  - **Grey**: Unexplored / future progression.
  - **Green**: Completed.
- **Map Completion & Death**:
  - Maps clear upon defeating the **Map Boss** (you no longer need to kill every rare monster).
  - Dying consumes an entry portal; losing all portals forfeits extra objectives on that node and requires retrying with a new Waystone.

---

## 2. Waystones Deep Dive

Waystones are single-use, craftable items used in the Map Device to open Atlas nodes.

### Tiers & Area Levels
| Tier Range | Color | Notes |
|---|---|---|
| **Tier I – V** | White | Early endgame; 30% fewer monsters in T1, scaling up to normal frequency at T15. |
| **Tier VI – X** | Yellow | **T6** & **T10** (Enigma Chambers) are key quest breakpoints. |
| **Tier XI – XV** | Red | **T11 (Area Level 75)** is the golden gearing breakpoint; **T14–T15** required for final quests. |
| **Tier XVI** | Red (Corrupted) | Obtained **only** as a Vaal Orb corruption outcome on Tier XV Waystones. |

### Crafting, Modifiers & Scaling
- **6-Modifier Cap**: Rare Waystones can hold up to **6 explicit modifiers** (must be identified before use).
- **Difficulty = Reward**: Every explicit modifier increases monster difficulty, pack size, **Monster Effectiveness** (monster life/damage in exchange for XP & item quantity), and **Monster Rarity** / Waystone drop chance.
- **T11 (iLvl 75) Gearing Breakpoint**: Farming T11 maps drops iLvl 75+ gear—sufficient for T1 flat damage (rings/gloves), T1–T2 life, T2 resistances/defenses, +3 amulet rolls, T2 weapon physical damage, Level 18 gems, and Level 75 4-trial Djinn Baryas.
- **Sustaining Waystones**:
  - **Hilda's First Beast Contract**: Unlocks a passive giving a **25% chance to upgrade Normal Map Bosses to Powerful Map Bosses**, which drop Waystones **+1 tier higher**.
  - **Doryani Vendor**: Sells Waystones **1 tier below** your highest completed Waystone. Always buy backup T6, T11, and T14 Waystones as you pass those tiers.

---

## 3. Precursor Tablets & Map Device Slots

In Patch 0.3.1+, Tablets moved from Towers to the **Map Device** itself.

- **8 Tablet Types**: `Irradiated`, `Breach`, `Delirium`, `Expedition`, `Ritual`, `Overseer`, `Abyss`, and `Temple`.
- **Map Device Slots**: **3 base slots** (unlocked by Waystone modifier count: e.g., 6 modifiers = all 3 slots unlocked) + **4th slot** unlocked in **City-biome** towers.
- **Stacking & Uses**: Same-type Tablets stack to amplify league content; empty slots contribute random content. Each map run consumes 1 use; at 0 uses, the Tablet is destroyed.
- **Crafting & 4-Mod Cap**: Tablets can be crafted (up to **4 modifiers**; unlocking 2+ modifiers requires defeating the **Arbiter of Ash**) and corrupted with Vaal Orbs or Orbs of Chance.

---

## 4. Precursor Fortress & Main Atlas Passive Tree (301 Points)

- **Main Atlas Tree**: **301 passive points** (no respecialization currently; all 301 can be allocated).
- **Precursor Towers**: Reveal large sections of the Atlas and drop Tablets. Completing your first Tower reveals the **Precursor Fortress**.
- **Fortress Progression**:
  1. Path shortest route to **Ancient Gateway** → **Burning Monolith**.
  2. Path to **East Gateway** (kill *Precursor Refiner*) and **West Gateway** (kill *Precursor Separator*).
  3. Path to **Enigma Chambers** (requires **T10** Waystones) for **Crisis Fragments** → defeat **Arbiter of Ash** (resistant to Fire, vulnerable to Cold).
  4. Path to **Matriarch** (*Origin Cradle*) and **Patriarch** (*Origin Spark*) Halls (identified by smooth **Orange Beams** on the Atlas) → turn in at Engine Room in **Origin Tower** for **Origin Core** → defeat **Arbiter of Divinity** (resistant to Lightning, vulnerable to Fire).
  5. **Cardinal Devices**: After defeating the Arbiter of Divinity, click a Cardinal Device to **auto-complete an entire Fortress section (~40 maps = ~40 Atlas points)** and unlock wall Towers.

---

## 5. Masters of the Atlas (Jado, Hilda, Doryani)

You can have **1 Master active** with up to **3 abilities** (switchable for free):
- **Hilda**: Beast Contracts; upgrades Normal Bosses to Powerful Bosses (+1 Waystone tier) and forces Azmeri Spirits onto Unique bosses.
- **Doryani**: Corrupted Nexus quests; grants `+1 Revival` (*Stitch the Flesh*), faster Atlas traversal (*Hidden Patterns*), extra Atlas reveals (*Remnants of Greatness*), or Waystone modifier scaling.
- **Jado**: Anomaly Maps (*The Sealed Vault*, *Jade Isles*, *Derelict Mansion*, *Sacred Reservoir*); boosts Unique drops, Unique Strongboxes, Exceptional Items, and **Lineage Support Gems**.

---

## 6. Core League Mechanics (Fixed Atlas Directions)

| Mechanic | Atlas Direction | Core Loop & Pinnacle Boss | Key Rewards |
|---|---|---|---|
| **Expedition** | South-East (Kingsmarch) | Place explosives; chain Remnants; sail Logbooks → *Medved, Vorana, Uthred, Olroth* (*Triskelion Flame*). | Raw currency, High-level Uncut Gems, Map chests (Waystones). *(No Atlas tree yet)*. |
| **Breach** | South (Monastery) | Touch hands; kill demons to fill bar; Breach Hives → *Tul & Esh* → **Xesht, We Who Are One**. | **Catalysts** (12 Jewel catalysts), **Breach Rings** (up to 40–50% quality), **Hiveblood / Wombgifts** (Genesis Tree). |
| **Ritual** | West (Caer Tarth) | Kill monsters in circle; spend Tribute; *King in the Mists* → 5-map *Rite of the Nameless* → **The Bodach** (+ optional *Queen in the Mists*). | **Omens** (metacrafting), Uniques, Corrupted Idols. |
| **Delirium** | West / SW (Withered Willow) | Mirror fog; *Grand Mirror* → *Trial of Madness* (10%–200% fog, pack scaling capped at 100%) → 7-wave **Simulacrum** → **Tang'Mazu**. | **Distilled / Liquid Emotions** (Amulet anoints & Jewel crafting). |
| **Abyss** | East (Well of Souls) | Close green fissures → Pit → *Abyssal Depths* (3 Lightless bosses) → **Vessel of Kulemak**. (Patch 0.5.5: *Large Abyssal Ravines* guarantee Abyssal boss). | **Gnawed / Preserved Bones** (Desecration crafting at Well of Souls). |
| **Incursion** | North (Lira Vaal) | Activate 6 Vaal Beacons → build/upgrade Temple rooms (up to T4) → *Architect* → **Atziri, The Red Queen**. | **Corruption Chamber** (double-corrupt), **Sacrificial Chamber**, **Flesh Surgeon**, Vaal Infusers. |
| **Runes of Aldur** | Core (Every Map) | Carve runes onto Runic Remnants; slay revived monsters. | **Verisium** (Ward Runeforging, Unique weapon reforging), **Augment Runes**, **Kalguuran Skills**. |

---

## 7. Additional Map Mechanics & Endgame Trials

- **Strongboxes**: Craftable ambush chests.
- **Rogue Exiles**: Player-skill enemies wearing visible Uniques (great early jewelry source).
- **Essences**: Frozen monsters; Essences upgrade items with guaranteed modifiers.
- **Shrines (Precursor Artifacts)**: 45s base duration buffs after clearing guards.
- **Corrupted & Cleansed Areas**: Slaying monsters spawns Beyond-style portals; clearing the **Corrupted Nexus** cleanses the area (drops **Fracturing Orbs**; Patch 0.5.5 allows retrying failed Nexus maps).
- **Azmerian Wisps**: Possess rares/uniques, granting **Talismans**.
- **Trial of the Sekhemas** (Act 2 / Endgame): Honour-based roguelike; 4 floors → **Zarokh, The Eternal**. Rewards **Relics** (aim for 75% Honour Resistance) and **Jewels** (including *Time-Lost Jewels*).
- **Trial of Chaos** (Act 3 / Endgame): 10-round gauntlet with stacking curses; 3 Fates → **The Trialmaster**. Rewards **Vaal Orbs**, **Soul Cores**, and corrupted Inscribed Ultimatums.

---

## 8. DPB2 SDK (`0.4.5.104+`) Endgame Integration

- **Atlas & Map Device**:
  - `LokiPoe.InGameState.AtlasUi` (`MoveToNode(node, 20)`), `AtlasNode.CanBeUsed`
  - `LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi` (`Waystone_InventoryControl`, `Traverse()`)
  - `LokiPoe.InGameState.AtlasSkillsUi` & `AtlasNodeIconElement`
- **Stash & Stock Caps**:
  - `LokiPoe.InGameState.StashUi.FragmentTab.Tablets` (`TabletEnum`)
  - Enforce stock caps: **40** per Tablet type (`Irradiated`, `Breach`, `Delirium`, `Expedition`, `Ritual`, `Overseer`, `Abyss`, `Temple`), **3** for low-tier Waystones (`T1–T16`), auto-vendoring surplus.
- **4th Tablet Slot**: Detect City-biome 4th slot; treat tablets within 15% of top weight as equal and prioritize fewest remaining runs.
