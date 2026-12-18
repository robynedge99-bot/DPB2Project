# Path of Exile 2 (PoE2 1.0) — Conquerors of Wraeclast Waystones & Endgame Deep Dive

> **Verified Local & External Sources**:
> - **Official PoE2 `1.0.0` / `1.0.0b` Patch Notes**: [`pathofexile2.com/community/patch-notes`](https://pathofexile2.com/community/patch-notes) (Content Update `1.0.0` + Hotfixes 4–9 + `1.0.0b` + Hotfixes 2–3, Dec 2026)
> - **Maxroll PoE2 `1.0` Guides**: [`atlas-of-worlds-and-mapping`](https://maxroll.gg/poe2/resources/atlas-of-worlds-and-mapping), [`endgame-activities`](https://maxroll.gg/poe2/resources/endgame-activities), [`conquerors-of-wraeclast-overview`](https://maxroll.gg/poe2/resources/conquerors-of-wraeclast-overview), [`atlas-tips-and-tricks`](https://maxroll.gg/poe2/getting-started/atlas-tips-and-tricks), [`citadel-farming`](https://maxroll.gg/poe2/resources/citadel-farming), [`tablet-farming-strategy`](https://maxroll.gg/poe2/currency/tablet-farming-strategy)
> - **PoE2Wiki & PoE2DB**: [`poe2wiki.net/wiki/The_Atlas`](https://www.poe2wiki.net/wiki/The_Atlas), [`poe2wiki.net/wiki/Atlas_Passive_Tree`](https://www.poe2wiki.net/wiki/Atlas_Passive_Tree), [`poe2wiki.net/wiki/Atlas_Master`](https://www.poe2wiki.net/wiki/Atlas_Master), [`poe2db.tw/us/Conquerors_of_Wraeclast_league`](https://poe2db.tw/us/Conquerors_of_Wraeclast_league)
> - **Local SDK & Data Artifacts**: `DPB2_Live\DreamPoeBot.dll` & `DPB2_Live\DreamPoeBot.xml` (`0.4.6.10`), `DPB2_Live\CHANGELOG.txt`, `extracted\DPB2_0.4.5.104\DreamPoeBot.dll`, `evidence\exiledata\poe2\1.0.0.2.3\areas-and-maps-reference.json`, and `ForbiddenRitesSuite\ForbiddenRitesBot\poe2_1_0_campaign_hooks.json`.

---

## 1. Endgame Entry (`Acts 1–6` -> `G_Endgame_Town`) & Atlas Overview

- **PoE2 `1.0` Campaign Prerequisite (No Interludes)**:
  - The pre-`1.0` 3-Interlude structure was retired in Content Update `1.0.0`. Endgame now unlocks upon completing **Acts 1–6**:
    - **Act 4**: Kingsmarch (`G4_town`) and the Karui Archipelago.
    - **Act 5**: Oriath (`G5_town` *The Hideaway* through `G5_16`: *Oriath Harbour*, *The Grand Arena*, *Square of the Saviour*, etc.).
    - **Act 6**: *All That Remains* -> *Tavakai's Dream* -> *Oriana's Dream* -> *Domain of the Beast* (`G6_6_1`) -> *Nexus of Nightmare* (`G6_6_2`, connected directly to `G_Endgame_Town` per `areas-and-maps-reference.json`).
- **Endgame Hub & Hideout Unlock**:
  - Completing Act 6 unlocks **`The Ziggurat Refuge (Past)`** (`G_Endgame_Town`), your personal Hideout (e.g., `Shoreline Hideout`), and the **Atlas Map Device** (`AtlasUi` / `AtlasMapDeviceUi`).
- **Atlas Node States & Map Completion**:
  - **Blue**: Accessible / runnable (`AtlasNode.CanBeUsed`).
  - **Grey**: Unexplored / fogged future progression.
  - **Green**: Completed (`AtlasNode.IsCompleted`).
  - Maps complete upon defeating the **Map Boss** (full rare clearing is not required unless pursuing extra loot/mechanics).

---

## 2. Core Mapping Loop: Waystones, Portals, Failable Maps, Tablets & Biomes

### 2.1 Waystone Tiers (`T1`–`T16`) & Area Levels
| Tier Range | Color | Area Level | Notes & Breakpoints |
| :--- | :--- | :---: | :--- |
| **Tier I – V** | White | `65 – 69` | Early Endgame (`T1` = Lv `65`, scaling `+1` per tier). |
| **Tier VI – X** | Yellow | `70 – 74` | **T6** & **T10** (Enigma Chambers / Fortress Gateways) are key progression breakpoints. |
| **Tier XI – XV** | Red | `75 – 79` | **T11 (Area Level 75)** is the core gearing breakpoint (iLvl 75+ gear, Lv 18 gems, 4-trial Baryas); **T15** = Lv `79`. |
| **Tier XVI** | Red (Corrupted) | `80` | Obtained via **Vaal Orb** corruption outcome on Tier XV Waystones (or special endgame outcomes). |

### 2.2 Portal / Revive Rules & `1.0.0` Failable-on-First-Death Maps
- **Dynamic Portal Scaling (`1.0.0`)**: Maps start with **6 attempts/portals**, and adding explicit Waystone modifiers reduces available revives (high-modifier Rare Waystones grant fewer revives).
- **Six `1.0.0` Failable-on-First-Death Maps**: The following Atlas maps **fail immediately on your first death** unless Doryani's `Stitch the Flesh` passive grants an extra revive:
  1. ***The Jade Isles*** (`MapUberBoss_JadeCitadel`)
  2. ***Sacred Reservoir***
  3. ***Derelict Mansion***
  4. ***Sealed Vault*** (`MapStronghold` — *The Shackled Horror*)
  5. ***The Patriarch Halls***
  6. ***The Matriarch Halls***
  *(Pinnacle Boss encounters such as **The Arbiter of Ash** and **The Arbiter of Divinity** also default to zero-revive failure rules.)*
- **Explicit Mod Gates (`MinWaystoneExplicitModsRequired`)**:
  - **Corrupted Nexus (`IsCorruptedNexus`)** and specific gated Atlas nodes require **`>= 4` explicit modifiers** on the slotted Waystone (`AtlasNode.MinWaystoneExplicitModsRequired` in DPB2 `0.4.6.10`). Running a 2-mod Magic or <4-mod Rare Waystone fails/blocks opening the node.
- **Waystone Sustain**:
  - **Doryani Vendor**: Sells backup Waystones 1 tier below your highest completed tier (`T6`, `T11`, `T14` checkpoints).
  - **Hilda**: Boss-focused passives (`Mighty Prey`, `Dangerous Game`) improve boss drops and Waystone tier climbing.

### 2.3 `1.0.0` Fragment Drop Rule & Precursor Tablets (4 Slots, 8+ Types)
- **`1.0.0` Fragment Drop Change**: Pinnacle Boss Fragments dropped by Map Bosses (e.g., **Crisis Fragments** for *The Burning Monolith*) **no longer scale** with Precursor Tablet *"increased Waystones found"* modifiers. Fragment quantity now scales strictly with the **Waystone's own item modifiers** and **Atlas Passive Tree** fragment/boss nodes.
- **Map Device Tablet Slots**: Up to **4** Tablet slots on `AtlasMapDeviceUi` (unlocked progressively via Tower/Boss milestones).
- **Tablet Types (`TabletEnum`)**:
  - `TabletsPrecursor` (*Irradiated*), `TabletsBreach`, `TabletsDelirium`, `TabletsExpedition`, `TabletsRitual`, `TabletsBoss` (*Overseer*), `TabletsAbyss`, `TabletsIncursion` (*Temple*), `TabletsUnique`.
  - Default `10` remaining uses per tablet; workspace stock cap `MaxPerTabletType = 40`.
  - **Retired in `1.0.0`**: **Runes of Aldur** were **retired/removed** in PoE2 `1.0.0` (`AldursLegacy` reforging must be skipped during `1.0` execution).

### 2.4 Precursor Fortress, Towers, Origin Tower, Citadels & 13 Biomes
- **Precursor Fortress & `1.0.0` Removal of Cardinal Devices**:
  - The starting Atlas region contains icon-marked nodes, **Precursor Towers** (reveal fog via **Precursor Relay** and project influence via **Spires of the Precursors**), Gateways, Western/Eastern Enigma Chambers, *The Patriarch Halls*, *The Matriarch Halls*, **The Origin Tower** (`MapUberBoss_Divinity` — ***The Arbiter of Divinity***), Citadels (*Iron Citadel*, *Copper Citadel*, *Stone Citadel*), and **The Burning Monolith** (***The Arbiter of Ash***).
  - **Cardinal Devices Removed (`1.0.0`)**: Pre-`1.0` Cardinal Devices that auto-completed ~40 Fortress maps were **removed** in `1.0.0`. Core Atlas Passive Points now come **exclusively from icon-marked Fortress maps and Quest objectives**, and defeating the non-quest **Arbiter of Divinity** in *The Origin Tower* **automatically completes every remaining Fortress map** (guaranteeing `75/75` Core Atlas completion).
- **13 Biomes (`BiomeEnum`) & City Ancient Mod Removal (`1.0.0`)**:
  - `Water`, `Mountain`, `Grass`, `Forest`, `Swamp`, `Desert`, `EzomyteCity`, `FaridunCity`, `VaalCity`, `BreachCity`, `Ocean`, `Island`, `OriathCity`.
  - In `1.0.0`, legacy **Ancient Modifiers were removed from City Biomes** (`EzomyteCity`, `FaridunCity`, `VaalCity`, `BreachCity`, `OriathCity`); Spires of the Precursors govern influence modifiers across normal Atlas traversal.

---

## 3. Redesigned Core Atlas Passive Tree (`75` Points — `1.0.0`)

- **75-Point Cap (Down from 301)**: The `1.0.0` Core Atlas Passive Tree is capped at **75 points**. More than 75 point opportunities exist across Fortress icons and quests so every map does not need to be cleared.
- **Notables & Switchable Multi-Choice Keystones**: Small +3%/+5% filler nodes were removed. Every node is either a high-impact **Notable** or a **Multi-Choice Keystone** (`AtlasSkillsUi.ChoosePassiveMastery`). Allocated nodes cannot be refunded with Gold, **except multi-choice Keystone options can be freely switched**.
- **Area-Level & Checkpoint Gating**: Upper-tree nodes enforce minimum map area-level requirements; outer branches unlock sequentially through Fortress Gateways, Enigma Chambers, Halls, *The Origin Tower*, and *The Burning Monolith*.

---

## 4. Atlas Masters (`Doryani`, `Hilda`, `Jado` — 4 Active in `1.0`)

Each of the 3 Atlas Masters has **12 passives** (`36` total). In **`1.0.0`**, you can keep up to **4 Master passives active simultaneously** (up from 3):

| Master | Domain / Focus | Max Active | Notable `1.0.0` Passives & Bot Rules |
| :--- | :--- | :---: | :--- |
| **Doryani** | *The Burning Monolith* / Precursors / Waystones / Corruption | **4** | • **`Dam the River`** & **`Archaic Corruption`** (Waystone/Corruption scaling)<br>• **`Stitch the Flesh`** (adds revives — essential safety buffer for failable maps)<br>• **`Head of the Snake`** (high reward, **0 revives** — **penalize/avoid during `DeathTierStepDownMapsRemaining > 0`**!) |
| **Hilda** | *The Hunting Grounds* / Map Bosses & Azmeri Beasts | **4** | • `Mighty Prey`, `Breeding Season`, `Ancient Inscriptions`, `Patient Battue`, `Claimed Territory`, `Dangerous Game` |
| **Jado** | *Monastery of Keepers* / Currency / Azmeri / Relics | **4** | • **`Secrets of the Azmeri`** *(replaced `Eastern Knowledge` in `1.0.0`)*<br>• **`Stolen Relics`** (Ornate Strongbox / currency/relic scaling) |

---

## 5. Six Core League Mechanics, Hubs & POIs

> **`1.0.0` League Pinnacle Atlas Points**: Defeating League Pinnacle Bosses grants **`3` Atlas Passive Points** per kill (down from 6), **except Expedition**, which still awards **`6` points per boss**.

| League | Canonical Endgame Hub (`EndGameRightWaypointType` / ID) | Bosses / Key Items / SDK UI | Core `1.0.0` & Bot Mechanics |
| :--- | :--- | :--- | :--- |
| **Ritual** | **`Caer Tarth`** (`MapUberBoss_Ritual` / `CaerTarth`) & *The Crux of Nothingness* (`RitualLeagueBoss`) | *King in the Mists*, *Queen in the Mists*, *The Bodach* / *An Audience with the King* / `RitualFavorsUi` | • **5-map *Rite of the Nameless* chain**: `AtlasUi.TryGetRiteOfTheNamelessTree`, `AtlasNode.CanBeSelectedForCruxOfNothingness` / `IsSelectedForCruxOfNothingness`.<br>• Loot Omens (`Item.Class == "Omen"`).<br>• **Hub Guard**: `The Origin Tower` (`MapUberBoss_Divinity`) is **Arbiter of Divinity**, NOT Ritual! |
| **Breach** | **`Monastery of the Keepers`** (`MonasteryOfKeepers`) | *Xesht, We That Are One*, *It That Was Tul and Esh* / `Breachstone` / `TheGenesisTreeUi` | • **Breach Hives**: Interact with `BrequelStabiliser` (`IsBreach && IsTargetable`), navigate around `BrequelBlocker` barriers, trigger `BreachSkillObject.Activate()` during *Defend Ailith* waves (`BreachActiveBar`), and hold for loot explosions. |
| **Delirium** | **`The Withered Willow`** (`MapUberBoss_Delirium` / `TheWitheredWillow`; `"The Withered Hollow"` defensive alias only) | ***The Raven Trickster*** (`1.0`), *Omniphobia*, *Kosis* / `Simulacrum` | • Timed Mirror sprint (`EncounterDisplayUi.DeliriumEncounterUi`, `DeliriumEndButton` + `F8` fallback).<br>• Distilled / Liquid Emotions for Amulet anoints & Jewels. |
| **Expedition** | **`Ruins of Kingsmarch`** (`RuinsofKingsmarch`) | *Medved*, *Vorana*, *Uhtred*, *Olroth* / `Expedition Logbook` | • `ExplosivePlacementUi`, Runeshaping, Quest Logbooks clicked directly on `AtlasIslandsNodes`.<br>• **6 Atlas Passive Points per boss** in `1.0.0`. |
| **Abyss** | **`The Well of Souls`** (`WellOfSoul`) | *Vessel of Kulemak* (`Kulemak's Invitation`), Lightless bosses | • Abyssal Depths, Gnawed/Preserved Bones for Well of Souls Desecration crafting, Abyssal Omens (`Omen of Light`). |
| **Temple / Incursion** | **`Vaal Ruins`** (`VaalRuins`) | *Queen Atziri*, *Xipocado* / `VaalAtlasKey` / `VaalTempleConsoleUi` | • Connect Temple Console paths to *Xipocado* & *Atziri, the Red Queen* (`EndGameRightWaypointType.VaalRuins` hub). |

---

## 6. Conquerors of Wraeclast (`1.0`) & DPB2 `0.4.6.10` SDK Contracts

- **Conquerors Expansion Summary** *(full details in [`22-poe2-conquerors-and-strongholds-guide.md`](22-poe2-conquerors-and-strongholds-guide.md))*:
  - **Factions & Scale**: **Ezomyte**, **Maraketh**, **Karui** — `105` Troop types, `69` Buildings (`23` per faction), enemy **Sanguar** led by Lord Silas & ***Sevira, Sovereign of Silas*** (`Sevira`), NPC **Varek / Varric** (recruiting/supplies).
  - **Atlas Conquest**: **3 Atlas Commanders**, **100+ Castles**, **Strongholds** (*The Shackled Horror* in `MapStronghold`), **Hunting Grounds**, **Supply Caches**, **Siege Catapults**, **Mark of Silas** (`ConquerorsBloodmoon`), **Forgemarks** (`ConquerorsReforge*`), and **Boss Bloodvials** (`*BossBloodVial`).
- **DPB2 `0.4.6.10` SDK Wrappers & Dual-SDK (`0.4.5.104`) Reflection Rules**:
  - `BattlefieldUi` (`IsOpened`, `TryGetSnapshot`, `Deploy`, `Move`, `Swap`, `StartBattle`, `ActionResult`): **Must yield** ahead of combat/exploration whenever `IsOpened` is true (`IsInGame` is true without a ready navmesh!), **re-capture `Snapshot` after every move/deploy/swap**, and **never blindly retry `ActionResult.Pending`**.
  - `MissionsUi` (`IsOpened`, `IsDialogueOpen`, `ActCount`, `CurrentAct`, `Gold`, `Supplies`, `ArmyPower`, `ArmySlots`, `AttackNodes`, `RecruitmentNodes`, `RecruitmentPanel.Hire()`, `AttackPanel.Attack()`): **One dispatch only**; re-read snapshots after actions.
  - `ItemContainerUi` (`IsOpened`, `Items`, `InventoryControl`, `FastMove(localId)`): War Provisions can limit selection to 1 item; reacquire `Items`, cap `FastMove` retries, observe inventory deltas, and close cleanly if blocked.
  - **Atlas `0.4.6.10` Gates**: `AtlasNode.IsAccessRequirementMet` (`false` = prerequisite unmet), `AtlasNode.MinWaystoneExplicitModsRequired` (enforce mod count), `AtlasUi.OpenNodeInventoryResult.LegendUnavailable` (immediately mark node failed & rotate), `LokiPoe.InGameState.IsReturnToTownButtonShowing` / `ReturnToTown()`, `StashTabAffinitiesEnum.Relics`, `ResurrectPanel.DeathSummary`, and `SkillsUi.ChoosePassiveError.AlreadySelected` (treat as already-satisfied, never `break` loop).
  - **Dual-SDK Compatibility**: `Skill.CanBeAssignedToSkillBar`, `SkillGemEntry.CanActivate`, and all `0.4.6.10`-only UI/Atlas members **must** be accessed via reflection (or `Enum.TryParse`/string compare) so `ForbiddenRitesSuite.sln` compiles cleanly against both `DPB2_Live` (`0.4.6.10`) and `extracted\DPB2_0.4.5.104`.

---

## 7. Trials, The Reliquary Vault, Anomalies, Unique Maps & Farming Strategies

- **Endgame Trials**:
  - **Trial of the Sekhemas**: 4 floors -> *Zarokh, the Temporal* (`TrialOfSeckhemasConnection`, `RelicAltarUi`, `RelicLockerUi`, `StashTabAffinitiesEnum.Relics`). Guard against Ward Honour loss in `1.0.0`.
  - **Trial of Chaos**: 10-trial gauntlet -> 3 Fates -> *The Trialmaster* (Inscribed Ultimatums read via `UltimatumKeyComponent`).
- **The Reliquary Vault (`1.0.0`, `MapVoidReliquary`)**:
  - Discoverable Atlas landmark unlocked via **`Cryptic Key`** or **`Twilight Reliquary Key`**; rewards one of **`2,259` foiled unique items**.
- **Anomalies & Unique Maps**:
  - *Sealed Vault* (Jado), *The Jade Isles*, *Sacred Reservoir*, *Derelict Mansion*, *Caldera*, *Hilda's Campsite*, *Untainted Paradise*, *Vaults of Kamasa*, *Castaway*, *Moment of Zen*.
- **Corruption Nexus & Cleansing**:
  - `IsCorruptedNexus` nodes require **`MinWaystoneExplicitModsRequired >= 4`** to unlock cleansing and Atlas progression.
- **Core `1.0` Farming Strategies**:
  1. **Fortress Rush (`75` Points)**: Path to Gateways, Towers (Precursor Relay vision), Enigma Chambers, Halls, and *Origin Tower* (*Arbiter of Divinity* auto-completes remaining Fortress maps).
  2. **Waystone Sustain & Tier Climb (`T1` -> `T15`/`T16`)**: Drain `T1`s, buy Doryani `T6`/`T11`/`T14` backups, cap low-tier stock at `<= 3` per tier, enforce lethal-mod & `>= 4`-mod Nexus rules.
  3. **4-Tablet Stacking**: Pair `Overseer` (`TabletsBoss`) with League Tablets (`Breach`, `Ritual`, `Delirium`, `Abyss`, `Expedition`, `Incursion`); weight Boss/Rarity/Quantity/PackSize/Omens higher than raw Waystone-quantity on juiced farming tablets due to the `1.0.0` Fragment rule.
  4. **Citadel Fragment Farming**: Target Iron/Copper/Stone Citadels with high-modifier Rare Waystones and Boss/Fragment Atlas passives.
  5. **Conquerors Stronghold & Castle Campaigning**: Automate `MissionsUi` recruitment/attacks, `BattlefieldUi` tactical grid deployment, `ItemContainerUi` provisions, and Forgemark/Bloodvial farming.
  6. **Anomaly & Reliquary Vault Clearing**: Gate the 6 failable-on-1st-death maps and *The Reliquary Vault* behind `DeathTierStepDownMapsRemaining == 0` / Doryani's `Stitch the Flesh`.

---

## 8. Newly Discovered PoE2 `1.0` & DPB2 `0.4.6.10` Workspace Gaps

1. **Conquerors UI Automation Gap**: `Task.ConquerorsStronghold.cs` relied only on raw `IngameUi` hover-card scraping (`0.4.6.1` assumption); must integrate `BattlefieldUi`, `MissionsUi`, and `ItemContainerUi` via dual-SDK reflection with `DreamPoeBot.xml` safety invariants, plus `DPBMcpEval` `/health`, `Dpb2Supervisor` stall suppression, and `Watch-Dpb2Session.ps1` updates.
2. **Core Atlas `75`-Point Cap & `AlreadySelected` Loop Break**: `Task.AutoAllocatePassives.cs` broke on `ChoosePassiveError.AlreadySelected` and never synced `AtlasProgressionService.UpdateCoreAtlasPointsAllocated(...)` (leaving remaining points stuck at `75`).
3. **`AtlasNode` `0.4.6.10` Gates & `LegendUnavailable`**: `AtlasProgressionService` and `MapDeviceTask` ignored `IsAccessRequirementMet`, `MinWaystoneExplicitModsRequired`, `OpenNodeInventoryResult.LegendUnavailable`, `CruxOfNothingness` selection, `VaalRuins` hub parity, and the 6 failable-on-1st-death maps.
4. **Dual-SDK (`0.4.5.104`) Compilation Regression**: `Task.AutoBindSkillBar.cs` (`Skill.CanBeAssignedToSkillBar`) and `Task.EngraveUncutGem.cs` (`SkillGemEntry.CanActivate`) broke compilation against `extracted\DPB2_0.4.5.104` and needed reflection wrappers.
5. **Retired `Runes of Aldur` & `1.0` League Defaults**: `Poe2CraftingAndTownLogistics` (`AldursLegacy` execution), `LocalTradeProxyServer.cs`, and `scripts/Sync-ExileData.ps1` still referenced `"Runes of Aldur"` instead of `"Conquerors of Wraeclast"`.
6. **1.0 Endgame Bosses & Live-Safe Verification**: `ForbiddenRitesRoutine.GetBossTacticalProfile` lacked *The Raven Trickster*, *The Shackled Horror*, *Sevira, Sovereign of Silas*, and Castle Commanders; `Verify-Dpb2Stack.ps1 -NoDeploy` needed isolated builds so running Release EXEs are never locked.
