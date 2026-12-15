# PoE2 1.0: Conquerors of Wraeclast & Strongholds Guide

Reference guide for the **Conquerors of Wraeclast** (`1.0`) league mechanic, compiled from `poe2db.tw/us/Conquerors_of_Wraeclast_league`, Overgear, PathOfExile.gg, Fextralife, Maxroll, and local `evidence/exiledata/poe2/1.0.0.2.3/` data.

> Note: `https://poe2db.tw/Stronghold` resolves to `/us/Stronghold` (`MapStronghold`), an Endgame Map area (Area Level 65, Boss: *The Shackled Horror*). The Stronghold/Faction league system lives under `Conquerors_of_Wraeclast_league`.

---

## 1. Unlocking & Campaign vs. Endgame

- **Campaign (Acts 1–6)**:
  - Rescue **Varric (Varek)** near **Clearfell** (Act 1).
  - Loot guarded **Supply Caches** in campaign zones for **Supplies** (`70+` POIs and `20+` tactical missions: village defences, fort assaults, breaking gates).
  - Spend **Gold + Supplies** on a **finite** pool of campaign/mercenary troops.
- **Endgame Stronghold (Bastion)**:
  - Completing the campaign unlocks your permanent **Stronghold** on the eastern Atlas.
  - Endgame buildings passively generate an **infinite** troop pool over time, hired/upgraded with **Gold** (and **Jade** for Karui).

---

## 2. Factions & Stronghold Setup

Choose **1 of 3 factions** (switchable later for a fee, resetting visual style, unit pool, and Atlas war allegiance). Each faction has **23 upgradeable buildings** across **Production/Resource**, **Military Housing/Training**, and **Command Infrastructure**:

| Faction | Town Map Area | Key Economy & Buildings | Notable / Top Units |
| :--- | :--- | :--- | :--- |
| **Ezomyte** (`River Keep`) | `Conquerors_TownMapEzomyte` | *Barracks I–III*, *Iron Hall I–II*, *Archery Range I–III*, *Mage Academy I–II*, *Cathedral* | **Seraph of Blind Devotion** (Power 40, 9,000 Life, resurrects adjacent allies), *Royal Knights*, *Pyromancer* |
| **Maraketh** (`Desert Rampart`) | `Conquerors_TownMapMaraketh` | *Trading Post I–V* (**+70% troop production**), *Red Guard Barracks*, *Javelin Range*, *Chimera Rookery* | **Chained Chimera** (Power 31, 4,912 Life), *Faridun Javelineer*, *Tormentor* |
| **Karui** (`Island Stronghold`) | `Conquerors_TownMapKarui` | *Jade Quarry I–III* (mines **Jade**), *Jade Carver* (-40% upgrade Jade cost), *Fishing Village*, *Volcano I–II* | **Ngamahu Devastator** (Power 26, 152 Damage), *Jade Spearwoman*, *Ancestral Guide* |

- **Enemy Faction (`Sanguar`)**: 12 blood/undead units led by Lord Silas (*The Blood Lord's Promise*).

---

## 3. Running & Completing Castle Sieges

1. **Prep & Placement Grid**: Spend Gold & Supplies to place melee/shield infantry in front, ranged/mages behind, and **Catapults / War Elephants** aimed at structural weak points/gates.
2. **Breach Phase**: Fight alongside your army, clear flanking waves, and **defend your Catapults** until they smash the castle gates (siege fails if siege engines are destroyed first).
3. **Interior, Boss & Treasury**: Clear courtyard defenders, defeat the inner **Castle Lord / Boss** for the **Key**, and loot the **Treasury** to claim the castle.
4. **Weakening Castles**: Apply **Mark of Silas** (`Metadata/Items/Currency/ConquerorsBloodmoon`, DropLevel 65) to trigger a **Bloodmoon** that drains garrison power over time.

---

## 4. Automated Atlas Mapping (3 Commanders)

- Unlock up to **3 Commanders** (e.g. *Athela, High Justiciar*) via fortress progression.
- Assign each Commander reserve troops, **Waystones**, and optional **Tablets** to autonomously clear Atlas maps, complete Towers, and hunt Tablet rewards in real time.
- **Atlas Faction War (100+ Castles)**: Holding castles grants faction-wide bonuses (increased Item Rarity, Atlas launch points) and unlocks nearby **Hunting Grounds** maps.

---

## 5. Blood-Infused Reforging Currencies & Rewards

- **Forgemarks** (Reforging / Forgemaster's Bench — target-replace unwanted affixes with **locked Fractured modifiers**; Upgrading Forgemarks upgrade mod tiers):
  - **Weapon/Quiver**: `Crimson Iron` (`ConquerorsReforgeWeapon`), `Sanguine Iron`, `Sovereign Iron`, `Crimson Copper` (tier upgrade)
  - **Armour/Belt**: `Scarlet Hide` (`ConquerorsReforgeArmour`), `Incurable Hide`, `Undying Hide`, `Crimson Leather` (tier upgrade)
  - **Amulet/Ring**: `Vermilion Gold`, `Auric Gold`, `Eternal Gold`, `Crimson Silver` (tier upgrade)
  - **Jewel**: `Raw Bloodstone`
- **Boss Bloodvials** (DropLevel 75, suffix Bloodmarks):
  - `Bloodvial of Komaki` (`KaruiBossBloodVial` — Weapon)
  - `Bloodvial of Eldra` (`EzomyteBossBloodVial` — Armour)
  - `Bloodvial of Rithva` (`MarakethBossBloodVial` — Amulet/Ring)
  - `Bloodvial of Sevira` (`VampireBossBloodVial1` — Amulet/Belt)
- **League Challenges (`H` key, 8 total)**: Hideout Totem (1) and **Lordsworn Armour Set** pieces (2, 4, 6, 8).

---

## 6. Local Data & DPB2 `0.4.6.1` SDK Status

- **Data Dumps (`evidence/exiledata/poe2/1.0.0.2.3/`)**: `areas-and-maps-reference.json`, `base-items-archetypes.json`, and `daemons-and-debuffs-reference.json` contain `Conquerors_TownMap*`, `Conquerors_Castle_*`, ~45 `Conquerors_*` encounter areas, and `ConquerorsReforge*` / `BloodVial` metadata.
- **DPB2 `0.4.6.1`**: Exposes stat/item/quest enum strings (`ConquerorsBloodmoon`, `MapConquerorsSupply*`, `ConquerorsReforge*`, `MapIsConquerorsCastleRevealArea`) but has **no `*Ui` wrapper classes** for Strongholds/Factions/Commanders.
