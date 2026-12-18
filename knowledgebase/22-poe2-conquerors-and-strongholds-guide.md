# PoE2 1.0: Conquerors of Wraeclast & Strongholds Guide

Reference guide for the **Conquerors of Wraeclast** (`1.0`) flagship Atlas expansion, compiled from [`poe2db.tw/us/Conquerors_of_Wraeclast_league`](https://poe2db.tw/us/Conquerors_of_Wraeclast_league), [`maxroll.gg/poe2/resources/conquerors-of-wraeclast-overview`](https://maxroll.gg/poe2/resources/conquerors-of-wraeclast-overview), [`pathofexile2.com/community/patch-notes`](https://pathofexile2.com/community/patch-notes), `DPB2_Live/DreamPoeBot.dll` & `DreamPoeBot.xml` (`0.4.6.10`), and local `evidence/exiledata/poe2/1.0.0.2.3/` data.

> Note: `https://poe2db.tw/us/Stronghold` resolves to `MapStronghold` (*Sealed Vault* / *Stronghold* Endgame Map area, Area Level 65, Boss: ***The Shackled Horror***). The Stronghold/Faction tactical army & Atlas Conquest system lives under `Conquerors_of_Wraeclast_league` (`105` total Troops, `69` Buildings).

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

Choose **1 of 3 factions** (switchable later for a fee, resetting visual style, unit pool, and Atlas war allegiance). Across the expansion there are **`105` Troop types** and **`69` Buildings** (**23 upgradeable buildings per faction** across **Production/Resource**, **Military Housing/Training**, and **Command Infrastructure**):

| Faction | Town Map Area | Key Economy & Buildings | Notable / Top Units |
| :--- | :--- | :--- | :--- |
| **Ezomyte** (`River Keep`) | `Conquerors_TownMapEzomyte` | *Barracks I–III*, *Iron Hall I–II*, *Archery Range I–III*, *Mage Academy I–II*, *Cathedral* | **Seraph of Blind Devotion** (Power 40, 9,000 Life, resurrects adjacent allies), *Royal Knights*, *Pyromancer* |
| **Maraketh** (`Desert Rampart`) | `Conquerors_TownMapMaraketh` | *Trading Post I–V* (**+70% troop production**), *Red Guard Barracks*, *Javelin Range*, *Chimera Rookery* | **Chained Chimera** (Power 31, 4,912 Life), *Faridun Javelineer*, *Tormentor* |
| **Karui** (`Island Stronghold`) | `Conquerors_TownMapKarui` | *Jade Quarry I–III* (mines **Jade**), *Jade Carver* (-40% upgrade Jade cost), *Fishing Village*, *Volcano I–II* | **Ngamahu Devastator** (Power 26, 152 Damage), *Jade Spearwoman*, *Ancestral Guide* |

- **Enemy Faction (`Sanguar`)**: 12 blood/undead units led by Lord Silas (*The Blood Lord's Promise*) and Conquerors Pinnacle Boss ***Sevira, Sovereign of Silas***.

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

## 6. Local Data & DPB2 `0.4.6.10` SDK Contracts (`BattlefieldUi`, `MissionsUi`, `ItemContainerUi`)

> **SDK Gap Resolution (`0.4.6.1` -> `0.4.6.10`)**: Earlier DPB2 builds (`0.4.6.1`) exposed Conquerors enums without UI wrappers. **`DPB2 0.4.6.10`** (`DPB2_Live\DreamPoeBot.dll` + `DreamPoeBot.xml`) ships first-class `BattlefieldUi`, `MissionsUi`, and `ItemContainerUi` wrappers, plus `AtlasNode.IsAccessRequirementMet`, `AtlasNode.MinWaystoneExplicitModsRequired`, `StashTabAffinitiesEnum.Relics`, and `IsReturnToTownButtonShowing` / `ReturnToTown()`. Because `extracted\DPB2_0.4.5.104` does **not** contain these types, all C# consumers in `ForbiddenRitesSuite` and `DPBMcpEval` **must** invoke them via dual-SDK reflection (retaining the visual `IngameUi` drag fallback for `0.4.5.104`).

### 6.1 Exact `DPB2 0.4.6.10` Wrappers & Mandatory Runtime Safety Invariants

| SDK Type / Member | Key Members | Mandatory `DreamPoeBot.xml` Safety Invariants |
| :--- | :--- | :--- |
| **`LokiPoe.InGameState.BattlefieldUi`** | `IsOpened`, `TryGetSnapshot(out Snapshot)`, `Deploy(ArmySlot, Cell)`, `Move(Cell, Cell)`, `Pickup(ArmySlot/Cell)`, `Place(Cell)`, `Remove(Cell)`, `ReturnToArmy(ArmySlot)`, `Swap(Cell, Cell)`, `StartBattle()`, `StartBattle(Snapshot)`, `ActionResult` (`Rejected`, `Pending`, `Confirmed`) | 1. **Yield Before Movement/Combat**: Check `BattlefieldUi.IsOpened` before normal movement/combat tasks. During deployment, `LokiPoe.IsInGame` can be `true` while `IsGamePaused` and `IsWaitingStateActive` are `false` — available terrain does **not** imply a ready navmesh or permission to move.<br>2. **Re-Capture Snapshot**: Re-capture `TryGetSnapshot(out Snapshot)` after **every** `Deploy`, `Move`, `Swap`, or camera change.<br>3. **Never Blindly Retry `Pending`**: `ActionResult.Pending` means input was sent but the final state was not observed — never retry blindly.<br>4. **Swap Guard**: On `Swap(Cell, Cell)`, only drop again if the displaced stack is still held. |
| **`LokiPoe.InGameState.MissionsUi`** | `IsOpened`, `IsDialogueOpen`, `ActCount`, `CurrentAct`, `Gold`, `Supplies`, `ArmyPower`, `ArmySlots`, `Army`, `AttackNodes`, `RecruitmentNodes`, `OpenArmyManagement()`, `SwitchToAct(int)`, `ArmyManagement`, `AttackPanel.Attack()`, `RecruitmentPanel.Hire()` | 1. **Snapshot Refresh**: Re-read snapshots after any action (`Hire`, `Attack`, `SwitchToAct`) or map change.<br>2. **One-Dispatch Cooldown**: `RecruitmentPanel.Hire()` and `AttackPanel.Attack()` are **one-dispatch only** — a timeout is **not** permission to repeat the purchase or attack. Guard `IsDialogueOpen` before dispatching. |
| **`LokiPoe.InGameState.ItemContainerUi`** | `IsOpened`, `Items`, `InventoryControl`, `FastMove(int localId)` | 1. **War Provisions Allowance Cap**: Taking one offered item from `ItemContainerUi` (searchable corpses / War Provisions) may close the container or consume its remaining allowance (War Provisions can limit selection to 1 item).<br>2. **Observe & Cap**: `FastMove(localId)` sends one `Ctrl+Click`; `None` means input was sent, not server acceptance. Reacquire `Items` and observe both source and destination inventories afterwards; **never retry blindly**, and close cleanly if blocked. |
| **`LokiPoe.InGameState` & `AtlasNode`** | `AtlasNode.IsAccessRequirementMet`, `AtlasNode.MinWaystoneExplicitModsRequired`, `StashTabAffinitiesEnum.Relics`, `IsReturnToTownButtonShowing`, `ReturnToTown()` | • `IsAccessRequirementMet == false` blocks node selection.<br>• `ReturnToTown()` returns `true` when click was sent; check area change separately. |

### 6.2 Local Data Dumps & Supervisor Telemetry
- **Data Dumps (`evidence/exiledata/poe2/1.0.0.2.3/`)**: `areas-and-maps-reference.json`, `base-items-archetypes.json`, and `daemons-and-debuffs-reference.json` contain `Conquerors_TownMap*`, `Conquerors_Castle_*`, ~45 `Conquerors_*` encounter areas, and `ConquerorsReforge*` / `BloodVial` metadata.
- **Live Telemetry & Stall Suppression**: `DPBMcpEval` (`/health`) appends `"BattlefieldUi"`, `"MissionsUi"`, and `"ItemContainerUi"` to `OpenUIs`. `Dpb2Supervisor` (`SupervisorEvaluator.cs`) and `scripts/Watch-Dpb2Session.ps1` suppress `PositionStuck`, `CombatStall`, `PingPongPathing`, and `TownIdleStall` whenever any Conquerors UI is open.
