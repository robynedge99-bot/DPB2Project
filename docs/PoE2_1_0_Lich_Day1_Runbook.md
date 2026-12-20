# Path of Exile 2 (1.0.0) Day-1 Witch (`Lich`) Autonomous Bot Runbook & Verification Checklist

**Target Build (Locked):** Witch (`Lich`) — `Essence Drain` + `Contagion` + `Soul Extraction` / **`Soulrend` (`Rending Staff`)** + `Dark Effigy` (1 totem) [`Full Life` + `Eternal Life` + `Atziri's Disdain` + `Darkness Enthroned` + `9–10k+` ES]  
**Target Challenge League:** `Conquerors of Wraeclast` (`HC Conquerors of Wraeclast`, `Standard`, `Hardcore`)  
**Active Build Profile:** `BuildProfiles/Witch_ED_Contagion_Lich_1_0.json` (`ActiveBuildProfileName: "Witch_ED_Contagion_Lich_1_0"`)  
**Workspace Root:** `c:\Users\robyn\Documents\POE Antigravity\POE2`  
**DPB2 Live Root:** `DPB2_Live\` (`.NET 10` `x64` Release plugins against `DPB2_Live\DreamPoeBot.dll`)

---

## 1. Critical PoE2 1.0.0 Guardrails (Non-Negotiable)

| Guardrail | Rule & Impact | Enforcement Location |
| :--- | :--- | :--- |
| **`Eldritch Empowerment` Bug Ban** | **Do NOT** allocate `Eldritch Empowerment` on Lich while running `Decaying Hex` / `Doedre's Undoing` (drains Energy Shield per tick / per toad on ground). Use **`Rupture the Soul`** as the 3rd Lich ascendancy until fixed. | `Witch_ED_Contagion_Lich_1_0.json`, `Task.AutoAllocatePassives.cs` |
| **`Execute III` DoT Tooltip Bug** | `Execute III` only scales **hit** damage (`Dark Effigy`), **not** Damage over Time (`Essence Drain` / `Contagion` / `Decay`), despite a misleading tooltip increase. | `Witch_ED_Contagion_Lich_1_0.json`, `Task.EngraveUncutGem.cs` |
| **`Rending Staff` Quality Guard** | Do **NOT** quality a `Rending Staff` if targeting `Acute Affliction` on `Soulrend` (`< 1s` debuff duration). If already qual'd over `1s`, use `Swift Affliction II`. | `poe2-1-0-release-guardrails.md`, `Witch_ED_Contagion_Lich_1_0.json` |
| **`Dark Effigy` 1-Totem Rule** | In 1.0 totems consume player mana per skill cast. Run **1 totem** (`Urgent Totems` + `Efficiency II` + `Execute III` + `Withering Touch` + `Vorana's Siege`) instead of `Overabundance`. | `Witch_ED_Contagion_Lich_1_0.json`, `Task.EngraveUncutGem.cs` |
| **`Withering Disintegration` Hard Ban** | New Keystone north-east of Witch/Sorceress start grants *"You deal no Damage over Time"*. Allocating it zeroes `Essence Drain`, `Contagion`, and `Decay`, starving `Soul Extraction`. **NEVER** allocate it. | `Task.AutoAllocatePassives.cs` (`IsExcludedPassiveNode` by name + `"deal no Damage over Time"`) |
| **`Atziri's Disdain` + `Eternal Life` Gate** | `Atziri's Disdain` (`Gold Circlet`) causes `10–25%` of damage to bypass Energy Shield. On `Chaos Inoculation` (`1 HP`), equipping it without `Eternal Life` causes instant `1 HP` deaths. **NEVER** equip or buy for use unless `Eternal Life` is allocated. | `Task.AutoIdentifyAndEquip.cs`, `Poe2LootTriageEngine.cs`, `Task.NpcDialog.cs`, `Poe2MarketAndMerchantEngine.cs`, `UpgradeEvaluator.cs` |
| **`Convalescence` Tab Routing** | Removed from the Witch Spirit gemcutting page in 1.0.0. Must be cut via the **Sorceress / All Gems** tab on any Uncut Spirit Gem (`Char Lv 41+`). | `Task.EngraveUncutGem.cs` (`SpiritGemcuttingUi`) |
| **`Dark Effigy` Boss-Beeline Guard** | Do **not** spam `Dark Effigy` on `Rarity.Normal` packs while `ZoneExplorerTask` / boss-rush sprint is beelining to a distant Unique boss. | `ForbiddenRitesRoutine.cs` (`BossBeelineSuppressNormalEffigy`) |
| **`Forgemaster's Bench` Rename** | `Reforging Bench` was renamed to **`Forgemaster's Bench`** in 1.0.0. All bench object/NPC exclusion/UI probes must match both `"Forgemaster"` and `"Reforging"`. | `Poe2CampaignSpeedrunRouter.cs`, `Task.TownVendorAndStash.cs`, `Poe2CraftingAndTownLogistics.cs` |
| **`6` Charm Slots + `Rune of Liberation`** | Max Charm slots increased from `3` to **`6`**; Belt implicits roll `+1–2` Charm slots; `Rune of Acrobatics` renamed to **`Rune of Liberation`** (`+1` Charm Slot in Weapon). | `Task.AutoIdentifyAndEquip.cs`, `ItemFilters/*.filter` |
| **`Doryani's Head of the Snake` No-Revive** | Pinnacle Boss encounters allow **zero revives** (*"Players may not Revive during Pinnacle Boss Encounters"*). Never rely on `Task.Resurrection.cs` checkpoint loops during Pinnacle fights. | `Task.Resurrection.cs`, `MapPortalSafetyGuard.cs` |
| **Trial of the Sekhemas `Ward` Rule** | Damage dealt to `Ward` now causes **Honour loss** in Trial of the Sekhemas. Never treat `Ward` as Honour-safe mitigation. | `Task.SekhemasTrial.cs` |
| **`DreamPoeBot 31668` Survival Thresholds** | 1) Trigger `Convalescence` / defensive escape at **`ES <= 55%`** (Blink/Dodge at `ES <= 40%` or `<= 55%` with `>= 4` close hostiles).<br>2) Never skip ground hazards due to `healthy` when `LokiPoe.Me.Auras` contains `twilightsorceror_fire_beam_damage`, `searing_bond_in_beam`, `seawitch_lightning_beam`, or `ES < 80%`.<br>3) Clamp `proximal_intangibility_visuals` engagement to **`10f–14f`**. | `ForbiddenRitesRoutine.cs`, `Task.FlaskAndDefense.cs`, `LichDecayRoutineConfig.json` |
| **Trade2 Auto-Buy Safety Default** | `ForbiddenRitesMarketApp` live upgrade polling auto-**stages** `securable` upgrades within Exalt/Divine budget & swap-safety caps; unattended auto-buy (`ChkAutoBuyUpgrades` / `EnableAutonomousTrade2HttpBuyer`) **defaults to `false`**. | `ForbiddenRitesMarketApp`, `DPB2_Live/Settings/Default/ForbiddenRitesBot.json` |
| **Zero Fabricated 1.0.0 IDs / No Background Launch** | Never invent Acts 5–6 `AreaId`s, zone hashes, `.tdt` paths, `QuestStates` keys, or `Soul Extraction` internal IDs. Never launch `DreamPoeBot.exe` or `Dpb2Supervisor.App.exe` from a background shell (`SoftMagic.dll` `InjectionFailed (10)`). | `poe2_1_0_campaign_hooks.json`, `LichDecayRoutineConfig.json` |

---

## 2. Verified Campaign Quests, Removed Interludes & Endgame Rules

### 2.1 Removed Content in 1.0.0 (`step_4.json`, `step_12.json`, `step_63.json`)
- **Interludes Removed:** `P1_*` (`The Curse of Holten` / `Wolvenhold`), `P2_*` (`The Stolen Barya` / `Qimah` Seven Pillar boons), and `P3_*` (`Doryani's Contingency` / `Mount Kriar`) are **removed** from active progression (`EnableLegacyInterludeRoutes = false`).
- **Disabled Quests:** `Recruit the Ezomytes`, `Recruit the Maraketh`, `Recruit the Vaal`, `Clearing the Way`, `Howling Winds`, `Siege of Oriath`.
- **1.0.0 Continuity:** Characters progress from **Act 4 (`Kingsmarch`, `G4_town`)** directly into **Acts 5 & 6** (`24` distinct areas, `18` new Unique Bosses, `20+` Champion Rares, `120+` new base item types). Any Interlude rewards relocated into Acts 5–6 must be verified live on Dec 11 and entered into `poe2_1_0_campaign_hooks.json`.

### 2.2 Verified Act 1–4 Quests & Permanent Rewards

| Act | AreaId / Zone | Boss / Objective | Verified Reward / Mechanic |
| :--- | :--- | :--- | :--- |
| **Act 1** | `G1_town` (`Clearfell Encampment`) | **`Finding the Forge`** *(1.0.0 change)* | Quest now begins from **Renly** after healing **The Hooded One** in Clearfell (instead of freeing The Hooded One at Tree of Souls in `G1_4`). |
| **Act 1** | `G1_2` (`Clearfell`) | **Beira of the Rotten Pack** | **`+10% Cold Resistance`** (`Head of the Winter Wolf`). |
| **Act 1** | `G1_4` (`The Grelwood`) | **Moving Bramble** / Tree of Souls | `Uncut Skill Gem Lv 2`; follow glowing roots to Tree of Souls, river upstream to `The Red Vale` (`G1_5`). |
| **Act 1** | `G1_11` (`The Hunting Grounds`) | **The Crowbell** | **`+2 Weapon Set Passive Skill Points`**. |
| **Act 1** | `G1_12` (`Freythorn`) | **The King in the Mists** | **`+30 Maximum Spirit`** + `Uncut Spirit Gem Lv 4`. |
| **Act 1** | `G1_13_1` (`Ogham Farmlands`) | **Una's Lute** | **`+2 Weapon Set Passive Skill Points`** (deliver to Una). |
| **Act 1** | `G1_13_2` (`Ogham Village`) | **Renly's Workshop** & **The Executioner** | `Smithing Tools` unlocks **Salvage Bench**; `Blacksmith's Chest` (`Artificer's Orb` + `Blank Rune`). |
| **Act 1** | `G1_15` (`Ogham Manor`) | **Candlemass** & **Count Geonor** | **`+20 Maximum Life`** (`Candlemass' Essence`); Geonor unlocks Act 2. |
| **Act 2** | `G2_4_1` (`Keth`) | **Kabala, Constrictor Queen** | **`+2 Weapon Set Passive Skill Points`** + `Kabala Clan Relic`. |
| **Act 2** | `G2_6` (`Valley of the Titans`) | **Relic Altar (Medallion)** | Insert `Sun Clan` + `Kabala Clan` Relics for **`+1 Charm Slot`** + `30% increased Charm Charges gained` (or Duration). |
| **Act 2** | `G2_8` (`Deshar`) | **Fallen Dekhara (`Final Letter`)** & **Watchful Twins** | **`+2 Weapon Set Passive Skill Points`** (Shambrin); Twins drop **Lv 28 `Djinn Barya`**. |
| **Act 2** | `G2_9_2` (`The Spires of Deshar`) | **Sisters of Garukhan Shrine** | **`+10% Lightning Resistance`**. |
| **Act 2** | `G2_13` (`Trial of the Sekhemas`) | **1st Ascendancy (`Lich`)** & **Rattlecage** | **2 Ascendancy Points** (`Soulless Form`). *1.0.0 note:* **Rattlecage, the Earthbreaker** now drops an `Uncut Spirit Gem` when first defeated; **Ward damage causes Honour loss**. |
| **Act 3** | `G3_3` (`Jungle Ruins`) | **Mighty Silverfist** | **`+2 Weapon Set Passive Skill Points`**. |
| **Act 3** | `G3_4` (`The Venom Crypts`) | **Corpse-snake Venom** (Servi) | Permanent un-swappable choice: **`25% increased Stun Threshold`** *(recommended)*, `30% Elemental Ailment Threshold`, or `25% Mana Regeneration Rate`. |
| **Act 3** | `G3_5` / `G3_1` (`Trial of Chaos`) | **2nd Ascendancy (`Lich`)** | **2 Ascendancy Points** (**`Eternal Life`** — unlocks `Atziri's Disdain` & safe CI prep). |
| **Act 3** | `G3_6_1` (`Jiquani's Machinarium`) | **Blackjaw, the Remnant** | **`+10% Fire Resistance`** (`The Flame Core`). |
| **Act 3** | `G3_7` (`The Azak Bog`) | **Ignagduk, the Bog Witch** | **`+30 Maximum Spirit`** + `Uncut Spirit Gem Lv 10`. |
| **Act 3** | `G3_9` (`The Molten Vault`) | **Mektul, the Forgemaster** | Deliver `Hammer of Kamasa` to Oswald to unlock **`Forgemaster's Bench`** (formerly `Reforging Bench`). |
| **Act 3** | `G3_16` (`Aggorat`) | **Sacrificial Altar** | **`+2 Weapon Set Passive Skill Points`** (`Sacrificial Heart` + `Sacrificial Dagger`). |
| **Act 4** | `G4_town` (`Kingsmarch`) | Hub & **Ange** / **Makoru** | Unlocks Hideout, `CurrencyExchangeUi`, Asynchronous Trade, and boat travel to Karui islands & **Acts 5–6** (`poe2_1_0_campaign_hooks.json`). |
| **Act 4** | `G4_5_1` (`Abandoned Prison`) | **Goddess of Justice** | Swappable buff: `+30% Life Flask Recovery` OR `+30% Mana Flask Recovery`. |
| **Act 4** | `G4_1_1` (`Isle of Kin`) | **The Blind Beast** | **`+2 Weapon Set Passive Skill Points`** + `Greater Blank Rune`. |
| **Act 4** | `G4_4_1`–`G4_4_3` (`Eye of Hinekora` / `Halls of the Dead`) | **Silent Hall**, **3 Tattoo Trials**, **Trial of the Ancestors** | **`+5% Maximum Mana`** (`Pay Your Respects`); 3 permanent Tattoos (`+5% Lightning/Cold/Fire Res` or `+5` Stats); **`+2 Weapon Set Passive Skill Points`** (`Tattoo of Hinekora`). |
| **Act 4** | `G4_2_2` (`Journey's End`) & `G4_13` (`Plunder's Point`) | **Tujen** & **Farrow** | **`+2 Weapon Set Passive Skill Points`** (Tujen); `Plunder's Point` unlocks **Verisium Anvil (Runeforging)**. |
| **Acts 5–6** | *Verify on Dec 11* (`G4_town` -> Oriath) | `24` areas, `18` Unique Bosses | Populate `poe2_1_0_campaign_hooks.json` via `DPBMcpEval` / `GuiQuestStateUi` (see Section 6). |
| **Endgame** | Core Atlas & Pinnacle Encounters | `75`-pt Core Atlas / Pinnacle Bosses | **Core Atlas Tree = `75` points**; League Pinnacle Bosses grant **`3` Atlas Passive Points** (Expedition unchanged). **Failable Maps (1-portal/no retry on death):** `The Jade Isles`, `Sacred Reservoir`, `Derelict Mansion`, `Sealed Vault`, `The Patriarch Halls`, `The Matriarch Halls`. **`Doryani's Head of the Snake`**: zero revives in Pinnacle Boss encounters. |

---

## 3. Verified Skill & Support Gem Progression (`1.0.0`)

> **Important Bot Semantics (`Task.EngraveUncutGem.cs`):** `SkillMinLevels` keys against **Character Level** (`LokiPoe.Me.Level`), **not** uncut gem level (e.g., `Essence Drain` Uncut Lv `3` = Char Lv `6`; `Despair` / `Profane Ritual` Uncut Lv `7` = Char Lv `22`), preventing `TownVendorAndStashTask` <-> `EngraveUncutGemTask` stash-withdrawal loops before the character meets level requirements.

### 3.1 Active & Spirit Skills

| Skill | Category / Tab | Min Char Lv (Uncut Lv) | 1.0.0 Verified Behavior & Role |
| :--- | :--- | :--- | :--- |
| **`Contagion`** | Occult Active | `1` (`Uncut Lv 1`) | Spreads `Essence Drain` + `1` Poison per killed target; **now inflicts `1–47` `Decay` per second** (`Lv 1–20`) and has `20%` more AoE. |
| **`Unearth`** | Occult Active | `1` (`Uncut Lv 1`) | Corpse clear + `Withering Touch` (`25% less Damage` penalty removed in 1.0.0). |
| **`Essence Drain`** | Occult Active | `6` (`Uncut Lv 3+`) | Primary Chaos DoT; **inflicts `Decay` in 1.0.0**; `16.5–454.8` Chaos DPS (`Lv 3–20`), **`2,368.1` Chaos DPS** at `Lv 30` (up from `1,955.8`). |
| **`Dark Effigy`** | Occult Active | `6` (`Uncut Lv 5+`) | **Mana cost reduced by `70%`** in 1.0.0 + targeting fix for faraway enemies. Suppressed on Normal packs during boss-beeline. |
| **`Withering Presence`** | Spirit Buff | `10` | Applies `Withered` (`5%` increased DoT taken $\times 10$ = `50%` increased DoT taken). |
| **`Soul Extraction`** | New 1.0 Occult Active | `22` *(config-driven)* | Tears souls of enemies in front of you, dealing Chaos Damage and **removing `Decay` for massively increased burst damage**. Cast on `Rarity >= Rare` when `Decay` + `ED` are active (`Stopwatch >= 3500ms`). |
| **`Despair`** | Occult Curse | `22` (`Uncut Lv 7+`) | Chaos resistance shred for Rares/Bosses. |
| **`Profane Ritual`** | Occult Active | `22` (`Uncut Lv 7+`) | **Inflicts `39–326.1` `Decay` per second** (`Lv 7–20`) + generates Power Charges (`Price of Power` `40% more` Spell Damage). |
| **`Blasphemy`** | Spirit Reservation | `26` | Reserves Spirit (`>= 60` free Spirit required) to aura-cast `Temporal Chains`. |
| **`Temporal Chains`** | Occult Curse | `31` | Socketed into `Blasphemy` for defensive action-speed slow + longer DoT/debuff windows. |
| **`Convalescence`** | **Sorceress / All Gems** Spirit Tab | `41` | Emergency ES recharge burst. **Removed from Witch Spirit page in 1.0.0 — MUST be cut from Sorceress / All Gems tab.** Triggered at `ES <= 55%`. |
| **`Sigil of Power`** | Weapon-Set 2 (`Chiming Staff`) | `1+` (Item Skill) | Dropped in Weapon Set 2 (`Weapon 1 Swap`) before boss burn phases. |

### 3.2 Support Gems & 1.0.0 Changes
- **Core Supports:** `Decay` *(new 1.0.0 support)*, `Decaying Hex` *(reworked: applies non-damaging Debuff inflicting **`Decay` over Time**)*, `Swift Affliction`, `Efficacy`, `Chain` / `Chain II` / `Chain III` *(Contagion/ED clear)*, `Focused Curse` / `Heightened Curse` / `Cursed Ground`, `Considered Casting`, `Rapid Casting` / `Faster Casting`, `Overabundance` / `Urgent Totems` *(Dark Effigy)*, `Withering Touch` *(Unearth)*, `Clarity`, `Bounty` *(reworked: `+5` Life/Mana/Charm charges on kill + `+10` `4s` after)*.
- **REMOVED — Do NOT Target:** **`Bounty II`** (*"Can no longer be obtained"* in 1.0.0 — excluded from `Task.EngraveUncutGem.cs` and omitted from all `ItemFilters/*.filter` files).

---

## 4. Build Stages, Target Gear, `SlotMinGates` & Passive Plan

### 4.1 Ascendancy Order (`Lich`)
1. **`Soulless Form`** *(Trial 1)* — Mana regeneration scales from Life.
2. **`Eternal Life`** *(Trial 2)* — Life cannot change while you have Energy Shield; **unlocks `Atziri's Disdain` & safe CI prep**.
3. **`Necromantic Conduit` / `Unholy Might`** *(Trial 3)* — Chaos scaling for `ED`, `Contagion`, `Decay`, `Dark Effigy`, `Soul Extraction`.
4. **`Price of Power`** *(Trial 4 — with `Profane Ritual` Power Charges)* or **`Heavy Buffer` / `Rupture the Soul`**.

### 4.2 Staged Progression & `SlotMinGates` (`BuildProfiles/Witch_ED_Contagion_Lich_1_0.json`)

| Stage | Level | `CI` Active? | Target Uniques | Enforced `SlotMinGates` | Linked `.filter` |
| :--- | :---: | :---: | :--- | :--- | :--- |
| **`Campaign_Acts1_6_ED`** | `1–60` | `false` | `Enfolding Dawn` (`Pilgrim Vestments`), `Lifesprig` (`Attuned Wand`), `Wanderlust` (`Wrapped Sandals`), `Luminous Pace` (`Straw Sandals`) | `Boots.MovementSpeed >= 15`<br>`Wand.AllSpell >= 1` | `ItemFilters/Witch_ED_Lich_1_0_Campaign.filter` |
| **`Transition_EarlyMaps_Lich`** | `61–72` | `false` | `Atziri's Disdain` (`Gold Circlet`, **ONLY after `Eternal Life`**), `Enfolding Dawn`, `Windscream` (`Feathered Sandals`) | `Boots.MovementSpeed >= 25`<br>`BodyArmour.EnergyShield >= 450` | `ItemFilters/Witch_ED_Lich_1_0_Transition.filter` |
| **`Endgame_CI_Decay_Lich`** | `73–100` *(PoB2 Lv 92 = 10.5k ES, 160 Spirit)* | `true` *(requires `Eternal Life` + `ES >= 7,500` + `75%` Ele Res at `-60%` penalty)* | `Atziri's Disdain`, `Windscream`, `Enfolding Dawn` | `Boots.MovementSpeed >= 30`, `Boots.EnergyShield >= 180`<br>`BodyArmour.EnergyShield >= 800`<br>`Gloves.EnergyShield >= 150`<br>`Focus.EnergyShield >= 250` | `ItemFilters/Witch_ED_Lich_1_0_Endgame_CI.filter` |

- **1.0.0 Caster Gear & Crit Purge Rules:**
  - Wand/Focus/Staff `+Spell` levels (`Wand +3/+4`, `Focus +1`, `Staff +4/+5`) are **Prefixes** competing with `more` Spell/Chaos Damage prefixes.
  - Passive Tree & Jewel `Critical Hit Chance` sources were largely purged—scale Chaos DoT, `Decay`, `Energy Shield`, Cast Speed, and Withered effect (`Withering Presence`), never crit.
  - Socket **`Rune of Liberation`** (`+1` Charm Slot in Weapon) or **`Body Rune`** (`+30/45/60/75` Max ES in Wands/Staves) and prioritize **`Golden Charm`** + immunity Charms across up to **`6` Charm Slots**.
- **Passive Targets (`Witch_ED_Contagion_Lich_1_0.json`):**
  `Soulless Form`, `Eternal Life`, `Heavy Buffer`, `Chaos Inoculation` (`56349`), `Whispers of Doom`, `Dark Entries`, `Void`, `Melding`, `Patient Barrier`, `Dampening Shield`, `Enhanced Barrier`, `Pure Energy`, `Essence Infusion`, `Practiced Signs`, `Potent Incantation`, `Lingering Horror`, `Spiral into Insanity`, `Spiral into Mania`, `Wither Away`, `Dependable Ward` + the `12` new Witch/Sorceress `Decay` passive nodes (verified by name/stat text on Dec 11).
  - **HARD EXCLUDE:** `Withering Disintegration` (*"You deal no Damage over Time"*).

---

## 5. Filters, MarketApp & Live Deployment Checklist

1. **Sync PoE2 Item Filters to Windows Folder:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File ".\scripts\Sync-ItemFilters.ps1"
   ```
   Verifies byte-for-byte SHA-256 sync of `Witch_ED_Lich_1_0_Campaign.filter`, `Witch_ED_Lich_1_0_Transition.filter`, and `Witch_ED_Lich_1_0_Endgame_CI.filter` into `%USERPROFILE%\Documents\My Games\Path of Exile 2\` while preserving existing user filters.
2. **Release Build & Deploy (`DPB2_Live\Plugins\`):**
   - `ForbiddenRitesSuite/Directory.Build.props` only deploys to `DPB2_Live\Plugins\` on **`Release`** builds and copies `BuildProfiles\*.json` into `DPB2_Live\Plugins\ForbiddenRitesBot\BuildProfiles\`.
   - Build & sync via:
     ```powershell
     .\.agents\skills\dpb2-extension-dev\scripts\Compile-Dpb2Extension.ps1 -SolutionRoot "ForbiddenRitesSuite" -Configuration Release
     ```
3. **Default Settings Verification (`DPB2_Live\Settings\Default\ForbiddenRitesBot.json`):**
   - `"ActiveBuildProfileName": "Witch_ED_Contagion_Lich_1_0"`
   - `"ActiveTrade2League": "Conquerors of Wraeclast"`
   - `"EnergyShieldSkillPercent": 55`
   - `"EnableAutonomousTrade2HttpBuyer": false`
   - `"TradeSellerMode": 1` (`DryRunLogOnly` unless explicitly enabled for live Whisper-Trade)
4. **`ForbiddenRitesMarketApp` Pre-Flight:**
   - Select League **`Conquerors of Wraeclast`** in `CmbLeague`.
   - Set **Max Exalt Budget** / **Max Divine Budget** and verify **Unattended Auto-Buy (`ChkAutoBuyUpgrades` / `ChkAutoBuy`) remains UNCHECKED (`false`)** until manually opted in.
   - Live polling stages `securable` upgrades passing `SlotMinGates`, `Eternal Life` (`Atziri's Disdain` guard), `75%` combat-zone ele res, Str/Dex/Int, Spirit, and Gold reserve floor.

---

## 6. Dec 11 Day-1 Live Verification Playbook (Zero-Guessing Protocol)

> **Launch Rule:** Always start the stack by double-clicking **`PoE2 + DPB2 Supervisor`** on your Desktop (`PoE2 + DPB2 Supervisor.lnk`). **NEVER** launch `DreamPoeBot.exe` or `Dpb2Supervisor.App.exe` from a background PowerShell session (`SoftMagic.dll` `InjectionFailed (10)`).

Once logged into Path of Exile 2 (`1.0.0`) with `McpEval` (`http://localhost:5100/mcp`) and `plg_ObjectExplorer` active, write each C# probe below to a scratch `.cs` file and pass `-CodeFile <scratch.cs>` to `scripts/Invoke-McpEval.ps1` (per Rule 15, avoid inline `-Code` containing double quotes or `+`), then populate the two JSON config files without guessing:

### Step 1 — Inspect Acts 5 & 6 World Areas, Quest States, Vendors & Transitions
Run inside each new Act 5 / Act 6 town and combat zone to capture exact `AreaId`, `GuiQuestStateUi` entries, `GetCurrentQuestStates()` internal keys/numeric IDs, NPCs, and area transitions.

Save to `$env:TEMP\mcp_probe_step1.cs`:
```csharp
var wa = LokiPoe.LocalData.WorldArea;
var uiQuests = LokiPoe.InGameState.GuiQuestStateUi.QuestStates?
    .Select(q => new { q.Title, q.Content })
    .ToList();
var internalQuestStates = LokiPoe.InGameState.GetCurrentQuestStates();
var objs = LokiPoe.ObjectManager.Objects
    .Where(o => o != null && o.IsValid && (o is Npc || o is AreaTransition || (o.Name ?? "").Contains("Forgemaster", StringComparison.OrdinalIgnoreCase)))
    .Select(o => new { Type = o.GetType().Name, o.Name, o.Metadata, o.IsTargetable, o.Distance })
    .OrderBy(o => o.Distance)
    .Take(40)
    .ToList();
return Newtonsoft.Json.JsonConvert.SerializeObject(
    new { wa.Id, wa.Name, wa.Act, AreaHash = LokiPoe.LocalData.AreaHash, uiQuests, internalQuestStates, objs },
    Newtonsoft.Json.Formatting.Indented);
```
Execute via:
```powershell
.\scripts\Invoke-McpEval.ps1 -CodeFile "$env:TEMP\mcp_probe_step1.cs"
```
- Also open **`plg_ObjectExplorer`** in DPB2 if inspecting nested UI/entity components interactively.
- Populate **`ForbiddenRitesSuite/ForbiddenRitesBot/poe2_1_0_campaign_hooks.json`** (and re-run Release build/deploy or copy to `DPB2_Live\Plugins\ForbiddenRitesBot\poe2_1_0_campaign_hooks.json`):
  - `Acts5And6TownAreaIds`: exact town `WorldArea.Id` strings (e.g., Act 5/6 hubs).
  - `Acts5And6Nodes`: ordered route entries (`AreaId`, `ParentWaypointAreaId`, `PrimaryLandmark`, `TransitionKeywords`, `QuestKeywords`).
  - `Acts5And6QuestOverrides`: verified quest `Id`/state keys (`Finding the Forge` Renly state + Acts 5–6 permanent reward quests).
  - `Acts5And6VendorNames`: verified Act 5–6 vendor/NPC names.
  - Set `"VerifiedOnDec11": true`.

### Step 2 — Verify `Soul Extraction`, `Decay` Debuff/Auras & `Convalescence` Tab
1. Open an Uncut Skill Gem (`SkillGemcuttingUi`) and an Uncut Spirit Gem (`SpiritGemcuttingUi`) in-game, save the probe below to `$env:TEMP\mcp_probe_step2.cs`, and run it:
```csharp
var skillOpen = LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened;
var spiritOpen = LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.IsOpened;
var skillCats = skillOpen ? LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.Category?.Select(c => c.Name).ToList() : null;
var skillList = skillOpen ? LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.Skills?.Select(s => new { s.Name, s.CanEngraveOrUpgrade, s.IsVisible }).ToList() : null;
var spiritCats = spiritOpen ? LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.Category?.Select(c => c.Name).ToList() : null;
var spiritList = spiritOpen ? LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.Skills?.Select(s => new { s.Name, s.CanEngraveOrUpgrade, s.IsVisible }).ToList() : null;
var equippedSkills = LokiPoe.InGameState.SkillBarHud.Skills?
    .Where(s => s != null && s.Id != 0)
    .Select(s => new { s.Name, s.InternalName, s.Id, ActiveInternal = s.ActiveSkill?.InternalName })
    .ToList();
return Newtonsoft.Json.JsonConvert.SerializeObject(
    new { skillOpen, skillCats, skillList, spiritOpen, spiritCats, spiritList, equippedSkills },
    Newtonsoft.Json.Formatting.Indented);
```
Execute via:
```powershell
.\scripts\Invoke-McpEval.ps1 -CodeFile "$env:TEMP\mcp_probe_step2.cs"
```
2. Cast `Contagion` / `Essence Drain` / `Profane Ritual` on a Rare monster and dump active target auras (`m.Auras`) via `-CodeFile` to confirm the exact `Decay` debuff aura string(s).
3. Update **`ForbiddenRitesSuite/ForbiddenRitesRoutine/LichDecayRoutineConfig.json`**:
   - `SoulExtractionAliases`: add verified `InternalName` / `ActiveSkill.InternalName` alongside `"Soul Extraction"`.
   - `SoulExtractionMinCharLevel`: set to verified character level requirement.
   - `DecayAuraSubstrings`: add verified `Decay` debuff aura string(s).
   - `DecaySupportAliases`: confirm `"Decay"` (and any tiered variants if present).

### Step 3 — Verify `6` Charm Slots (`InventoryUi`), `Forgemaster's Bench` & `Withering Disintegration` Graph ID
Save to `$env:TEMP\mcp_probe_step3.cs`:
```csharp
var charmProps = typeof(LokiPoe.InGameState.InventoryUi)
    .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
    .Where(p => p.Name.Contains("Charm", StringComparison.OrdinalIgnoreCase))
    .Select(p => p.Name)
    .ToList();
var graphNodes = LokiPoe.InstanceInfo.PassiveSkillGraph?.Values?
    .Where(n => n != null && ((n.Name ?? "").Contains("Withering Disintegration", StringComparison.OrdinalIgnoreCase)
             || (n.Name ?? "").Contains("Decay", StringComparison.OrdinalIgnoreCase)))
    .Select(n => new { n.PassiveSkillGraphId, n.Id, n.Name })
    .ToList();
var datNodes = Dat.PassiveSkillsDat?.Records?
    .Where(r => r != null && ((r.Name ?? "").Contains("Withering Disintegration", StringComparison.OrdinalIgnoreCase)
             || (r.Name ?? "").Contains("Decay", StringComparison.OrdinalIgnoreCase)))
    .Select(r => new { r.PassiveSkillGraphId, r.PassiveId, r.Id, r.Name, Stats = r.Stats?.Select(st => st.Key?.Description).Where(d => !string.IsNullOrWhiteSpace(d)).ToList() })
    .ToList();
var benches = LokiPoe.ObjectManager.Objects
    .Where(o => o != null && ((o.Name ?? "").Contains("Forgemaster", StringComparison.OrdinalIgnoreCase) || (o.Name ?? "").Contains("Reforging", StringComparison.OrdinalIgnoreCase)))
    .Select(o => new { Type = o.GetType().Name, o.Name, o.Metadata })
    .ToList();
return Newtonsoft.Json.JsonConvert.SerializeObject(
    new { charmProps, benches, graphNodes, datNodes },
    Newtonsoft.Json.Formatting.Indented);
```
Execute via:
```powershell
.\scripts\Invoke-McpEval.ps1 -CodeFile "$env:TEMP\mcp_probe_step3.cs"
```
- Confirm `InventoryControl_Charm4..6` availability (or belt coordinates `2..7`) and verify `ReforgingBenchUi` opens cleanly on `Forgemaster's Bench`.
- Record `Withering Disintegration`'s exact numeric `PassiveSkillGraphId` in `BuildProfiles/Witch_ED_Contagion_Lich_1_0.json` (`ExcludedPassives` / `ExcludedPassiveGraphIds`) if desired (name + `"deal no Damage over Time"` exclusion is already always active).

### Step 4 — Hot-Reload & Verify After Updating Dec-11 Configs
```powershell
.\.agents\skills\dpb2-extension-dev\scripts\Compile-Dpb2Extension.ps1 -SolutionRoot "ForbiddenRitesSuite" -Configuration Release
.\scripts\Sync-ItemFilters.ps1
Invoke-RestMethod -Uri "http://localhost:5150/api/control/restart-dpb2" -Method Post
Start-Sleep -Seconds 5
Invoke-RestMethod -Uri "http://localhost:5150/api/status" -Method Get
```
