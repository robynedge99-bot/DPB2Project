# 07. PoE2DB (`https://poe2db.tw/us/`) Complete Encyclopedia Deep Dive

> **Scope & Verification**: Exhaustive section-by-section and subsection-by-subsection teardown of **`https://poe2db.tw/us/`** (`424+` top-level routes, `5` global navbar dropdowns, `17` league/endgame mechanics hubs, `52` item sub-sections, `24` pinnacle boss pages, `12` classes / `26+` ascendancies, `41` keystones, `93` Reforging Bench recipes, `104` permanent quest stat rewards, and `Version 1.0.0` *Conquerors of Wraeclast* full release preview). Machine-readable summary archived in `evidence/poe2db-complete-catalog.json`.

---

## 1. Global Architecture & Navigation Hierarchy

PoE2DB (`https://poe2db.tw/us/`, maintained by `/u/chuanhsing`) is localized across **11 languages** (`/us/`, `/tw/`, `/cn/`, `/kr/`, `/ru/`, `/jp/`, `/fr/`, `/de/`, `/th/`, `/pt/`, `/sp/`) and organized into **4 structural tiers**:

1. **Top Global Navbar (5 Dropdowns + Economy + Search)**:
   - **`Item` Dropdown**: `/us/Items`, `/us/Unique_item`, `/us/Reforging_Bench`
   - **`Gem` Dropdown**: `/us/Gem`, `/us/Skill_Gems`, `/us/Support_Gems`, `/us/Spirit_Gems`, `/us/Lineage_Supports`, `/us/Meta_Skill_Gem`
   - **`Modifiers` Dropdown**: `/us/Modifiers`, `/us/Keywords`, `/us/Desecrated_Modifiers`, `/us/Crafting`, `/us/Liquid_Emotions` (plus sub-hubs `/us/Quality`, `/us/Corrupted`, `/us/Expedition_Logbook`)
   - **`Quest` Dropdown**: `/us/Quest`, `/us/Ascendancy_class`, `/us/passive-skill-tree/`, `/us/Act`, `/us/Waystones`, `/us/EndGame`, `/us/atlas-skill-tree/`
   - **`Economy` Link**: `/us/Economy` (Live US Realm Currency Exchange tracker)
2. **Secondary Icon Bar (17 League & Endgame Mechanics Hubs)**:
   - `/us/Runes_of_Aldur_league`, `/us/Atziris_Temple`, `/us/Waystones`, `/us/Shrine`, `/us/Strongbox`, `/us/Essence`, `/us/Archnemesis`, `/us/Azmeri_Spirit`, `/us/Rogue_Exile`, `/us/Abyss`, `/us/Breach`, `/us/Ritual`, `/us/Delirium`, `/us/Expedition`, `/us/The_Burning_Monolith`, `/us/Trial_of_the_Sekhemas`, `/us/The_Trial_of_Chaos`.
3. **Homepage Cards (10 Thematic Directory Cards)**:
   - Patch & Version Hubs (`Version 1.0.0`, `Version 0.5.5e` *Forbidden Rites*, `Version 0.5.0–0.5.4b` *Runes of Aldur*), Pinnacle & League Bosses (`24` bosses), Quick Item & Gem Links, Campaign/Classes/Ascendancies/Passives, Engine Reference (`Keywords`, `GameConstants`, `Achievements`, `HelpfulTips`, `Commands`, `MinimapIcons`), Lore & NPCs (`NPCs`, `FlavourText`, `53` lore figures), and Microtransactions (`197` cosmetic themes + `MicrotransactionCombineFormula`).
4. **Footer Tools**:
   - `/us/news` (GGG Developer Tracker) and `/us/League#ConcurrentPlayers` (League timeline & Steam concurrent player graphs).

---

## 2. Section 1: `Item` Hub (`/us/Items`, `/us/Unique_item`, `/us/Reforging_Bench`)

### 2.1 Master Item Directory (`/us/Items` — 52 Sub-Sections)

| Category Group | Sub-Sections (`https://poe2db.tw/us/<Slug>`) | Record Counts & Key Mechanics |
| :--- | :--- | :--- |
| **Uniques & Cultivated** | `Unique_item`, `Cultivated` | **`493` total Unique entries** (`88` Weapon Uniques `#WeaponUnique`, `219` Armour Uniques `#ArmourUnique`, `138` Other Uniques `#OtherUnique`, and **`48` Cultivated Uniques** `#CultivatedUniques` such as *Greed's Embrace*, *Soul Tether*, *Idle Hands*). |
| **One-Handed Weapons (9)** | `Claws`, `Daggers`, `Wands`, `One_Hand_Swords`, `One_Hand_Axes`, `One_Hand_Maces`, `Sceptres`, `Spears`, `Flails` | Each page provides `#Item` base types, implicit skills (for `Wands`/`Sceptres`), and `#ModifiersCalc` prefix/suffix tables. Note: `Sceptres` grant Base Spirit (`100`) and Allies-in-Presence implicits and never roll local attack damage mods. |
| **Two-Handed Weapons (9)** | `Bows`, `Staves`, `Two_Hand_Swords`, `Two_Hand_Axes`, `Two_Hand_Maces`, `Quarterstaves`, `Crossbows`, `Traps`, `Talismans` | `Talismans` are Primal shapeshifting weapons (Bear/Wolf/Wyvern); `Traps` are throwing/laying trap weapons for the `Shadow` class. |
| **Off-Hand (4 + 6 Shield Sub-Pages)** | `Quivers`, `Shields` (`Shields_str`, `Shields_dex`, `Shields_int`, `Shields_str_dex`, `Shields_str_int`, `Shields_dex_int`), `Bucklers`, `Foci` | `Bucklers` grant the `Parry` skill and Evasion/Deflection; `Foci` are pure Intelligence caster off-hands that can roll `+Level of all Spell Skills`. |
| **Armour (4 + 25 Attribute Sub-Pages)** | `Gloves` (`6` attr sub-pages), `Boots` (`6`), `Body_Armours` (`7` including `str_dex_int`), `Helmets` (`6`) | Mod pools are strictly gated by attribute archetype (`str` = Armour/Elemental Armour, `dex` = Evasion/Deflection, `int` = Energy Shield/Faster Recharge). |
| **Jewellery (3)** | `Amulets`, `Rings`, `Belts` | `Belts` include `+1`–`+2` Charm Slot implicits; `Amulets` support Liquid Emotion Instilling (`875` Notables). |
| **Flasks & Charms (4)** | `Flasks`, `Life_Flasks`, `Mana_Flasks`, `Charms` | **`Charms`** (`13` base items, `12` Uniques, `82` Charm Refs) auto-trigger on ailment/damage conditions using Charm Charges (`Thawing`, `Staunching`, `Antidote`, `Dousing`, `Grounding`, `Stone`, `Silver`, `Ruby`, `Sapphire`, `Topaz`, `Amethyst`, `Golden`). |
| **Currency & Socketables (8)** | `Stackable_Currency` (`145`), `Augment` (`313`), `Omen` (`50`), `Incubators` (`1`), `Liquid_Emotions` (`27`), `Essence` (`95`), `Splinter` (`4`), `Catalysts` (`26`) | `Stackable_Currency` includes **3-tier currency families** (`Normal`, `Greater`, `Perfect` Orbs of Transmutation, Augmentation, Regal, Exalted, and Chaos) that enforce minimum modifier level floors on roll! |
| **Endgame, Trial & Keys (9)** | `Waystones` (`16`), `Map_Fragments` (`12`), `Inscribed_Ultimatum` (`2`), `Tablet` (`8` base / `9` unique), `Trial_Coins` (`5`), `Pinnacle_Keys` (`10`), `Jewels` (`9` base / `18` unique), `Vault_Keys` (`25`), `Relics` (`7` base / `11` unique) | **`Trial_Coins` (`5`)**: `Djinn Barya`, `Test of Strength Barya`, `Test of Will Barya`, `Test of Cunning Barya`, `Test of Time Barya`. **`Pinnacle_Keys` (`10`)**: `Ancient/Faded/Weathered Crisis Fragment`, `Primary/Secondary/Tertiary Calamity Fragment`, `Origin Cradle`, `Origin Spark`, `Origin Core`, `Call of the Shadows`. **`Vault_Keys` (`25`)**: Reliquary Keys including boss-specific foil keys (`Xesht's`, `The Trialmaster's`, `Olroth's`, `The Arbiter's`, `Zarokh's Reliquary Key: Against the Darkness / Sandstorm Visage / Blessed Bonds / Sekhema's Resolve`). |
| **Hideout & World (3)** | `Hideout` (`41` hideouts), `Hideout_Doodads` (`501` doodads in `100` categories), `Strongbox` (`278` boxes) | Includes `Metadata/Items/Hideout/HideoutReforgingBench`. |

### 2.2 Reforging Bench (`/us/Reforging_Bench` — 93 Deterministic & 3-to-1 Recipes)
PoE2 replaces PoE1's complex vendor recipe system with the **Reforging Bench**:
- **Special Combination Recipes (`#Forgerecipe`)**:
  - `1x Jade Amulet` + `1x Amber Amulet` + `1x Lapis Amulet` -> **`Pearlescent Amulet`**
  - `1x Ruby` + `1x Emerald` + `1x Sapphire` -> **`Diamond`** (Basic Jewel)
  - `1x Time-Lost Ruby` + `1x Time-Lost Emerald` + `1x Time-Lost Sapphire` -> **`Time-Lost Diamond`**
  - `60x Breach Ring` -> **`Grasping Mail`** (Rare, Unidentified)
  - `60x Ring` -> **`Loreweave`** (`Loreware`)
  - `1x Berek's Grip` + `1x Berek's Pass` + `1x Berek's Respite` -> **`The Taming`**
  - `1x Origin Spark` + `1x Origin Cradle` -> **`Origin Core`**
  - **`63` `Aldur's Legacy` Recipes**: `1x Aldur's Legacy` + `1x <Base Unique>` -> **`Legacy of <Unique>`** (`Legacy of Mjölner`, `Legacy of Svalinn`, `Legacy of Facebreaker`, `Legacy of Lifesprig`, `Legacy of Quill Rain`, `Legacy of Trampletoe`, etc.).
- **`3-to-1` Tier Upgrade Recipes (`#ForgeRecipe` — 93 rows)**:
  - **Runes (`32` recipes)**: `3x Lesser <Type> Rune` -> `1x <Type> Rune` -> `1x Greater <Type> Rune` across all `16` Rune families (`Desert`, `Glacial`, `Storm`, `Iron`, `Body`, `Mind`, `Rebirth`, `Inspiration`, `Stone`, `Vision`, `Robust`, `Adept`, `Resolve`, `Tempered`, `Ward`, `Charging`).
  - **Essences (`38` recipes)**: `3x Lesser Essence of <X>` -> `1x Essence of <X>` -> `1x Greater Essence of <X>` across all `19` Essence families (`Body`, `Mind`, `Enhancement`, `Abrasion`, `Flames`, `Ice`, `Electricity`, `Ruin`, `Battle`, `Sorcery`, `Haste`, `Infinite`, `Seeking`, `Insulation`, `Thawing`, `Grounding`, `Alacrity`, `Opulence`, `Command`).
  - **Liquid Emotions (`9` sequential recipes)**: `3x Diluted Liquid Ire` -> `Diluted Liquid Guilt` -> `Diluted Liquid Greed` -> `Liquid Paranoia` -> `Liquid Envy` -> `Liquid Disgust` -> `Liquid Despair` -> `Concentrated Liquid Fear` -> `Concentrated Liquid Suffering` -> `Concentrated Liquid Isolation`.
  - **Waystones (`14` sequential recipes)**: `3x Waystone (Tier N)` -> `1x Waystone (Tier N+1)` from `Tier 1 -> Tier 2` up to `Tier 14 -> Tier 15`.

---

## 3. Section 2: `Gem` Hub (`/us/Gem`, `/us/Skill_Gems`, `/us/Support_Gems`, `/us/Spirit_Gems`, `/us/Lineage_Supports`, `/us/Meta_Skill_Gem`)

| Sub-Section | Tabs & Record Counts | Key Data & DPB2 `SkillGemPanelUi` / `SkillGemcuttingUi` Mapping |
| :--- | :--- | :--- |
| **`/us/Gem`** | `#GemsSummary` (`983`), `#ItemSkillGemsSummary` (`211`), `#UnknownSupport` (`71`), `#UnknownActive` (`91`) | Master index of both cuttable gems (`983`) and **item-granted skills (`211`)** (skills innate to Staves, Wands, Sceptres, and Uniques that do not cost mana and scale with item level). |
| **`/us/Skill_Gems`** | `#SkillGems` (`419`), `#SkillGemsSummary` (`426`), `#SkillGemsGemcutting` (`56`), `#TierLevel` (`20`) | Active skills organized by Gemcutting UI school (`Warrior/Mace`, `Ranger/Bow`, `Huntress/Spear`, `Monk/Quarterstaff`, `Mercenary/Crossbow`, `Sorceress/Elemental`, `Witch/Occult`, `Druid/Primal`, `Shadow/Dagger & Trap`). `#TierLevel` maps Gem Levels `1`–`20` to required character levels. |
| **`/us/Support_Gems`** | `#SupportGems` (`558`), `#SupportGemsList` (`557`), `#GemTags` (`610`), `#SupportGemsAllGems` (`5`), `#SupportGemRef` (`14`) | Tiered `I` / `II` / `III` Support Gems (`Uncut Support Gem` levels `1`–`5`). In PoE2, each Support Gem family is limited to `1` copy across the character unless modified by `Gemling Legionnaire`. |
| **`/us/Spirit_Gems`** | `#SpiritGems` (`53`), `#SpiritGemsGemcutting` (`24`), `#TierLevel` (`20`) | Persistent buffs, Heralds (`Herald of Ash/Ice/Thunder/Plague/Blood`), Auras, Minion toggles, and Meta-Triggers requiring `Uncut Spirit Gem` (`Tier 4`–`20`) and Spirit reservation (`LokiPoe.Me.Spirit`). |
| **`/us/Lineage_Supports`** | `#GemTags` (`77`), `#LineageSupportsRef` (`9`) | **`77` Drop-Only Boss/Endgame Lineage Support Gems** (e.g., *Atziri's Communion*, *Breachlord's Amalgam*, *Esh's Prowess*, *Tul's Avalanche*, *Vruun's Inevitability*, *Uhtred's Rite*, *Medved's Felling*, *Vorana's Siege*, *Olroth's Conviction*, *Zarokh's/Arbiter's* supports). |
| **`/us/Meta_Skill_Gem`** | `30` table rows | Meta-Gems (*Cast on Shock*, *Cast on Freeze*, *Cast on Ignite*, *Cast on Critical*, *Cast on Minion Death*, *Cast on Dodge*, *Barrier Invocation*, *Elemental Invocation*, *Reaper's Invocation*) that socket Active Spell Gems inside the Meta-Gem's own sub-sockets and build `Energy` per condition. |

---

## 4. Section 3: `Modifiers` & Crafting Hub (`/us/Modifiers`, `/us/Keywords`, `/us/Desecrated_Modifiers`, `/us/Crafting`, `/us/Liquid_Emotions`, `/us/Quality`, `/us/Corrupted`, `/us/Expedition_Logbook`)

- **`/us/Modifiers`**:
  - `#Modifiers`: Links to all `68` `#ModifiersCalc` equipment, jewel (`Ruby`, `Emerald`, `Sapphire`, `Diamond`, and `Time-Lost` variants), flask, charm, relic (`7` types), tablet (`8` types), and waystone (`Low`, `Mid`, `Top`) modifier calculators.
  - `#Acronym`: Official GGG internal modifier/tag acronym dictionary.
- **`/us/Keywords` (`1,030+` entries)**:
  - Complete dictionary of PoE2 mechanics (*Aggravated Bleeding*, *Armour Break*, *Bonded*, *Culling Strike*, *Daze*, *Decimating Strike*, *Deflect*, *Electrocute*, *Empowered*, *Exposure*, *Glory*, *Heavy Stun*, *Honour*, *Infusion*, *Intimidate*, *Jagged Ground*, *Light Stun*, *Lucky/Unlucky*, *Maim*, *Overflow*, *Parry*, *Perfect Timing*, *Pin*, *Presence*, *Rage*, *Recoup*, *Sanctified*, *Spirit*, *Surrounded*, *Unleash*).
- **`/us/Desecrated_Modifiers`**:
  - `#JewelsDesecratedMods` (`32` mods), `#DesecratedMods` (`198` equipment mods including `Amanamu's`, `Kurgal's`, and `Ulaman's` `ilvl 65` boss mods), `#DesecratedWaystoneMods` (`19` mods: `11` Abyssal prefixes + `8` suffixes), `#AbyssalifyRef` (`28`).
- **`/us/Crafting`**:
  - Documents the **3-tier currency system** (`Normal` / `Greater` / `Perfect` Transmutation, Augmentation, Regal, Exalted, and Chaos Orbs), all `50` Omens, and **Preserved Bone Desecration targets**:
    - `Gnawed` / `Preserved` / `Ancient Collarbone` -> **Rare Amulet, Ring, or Belt**
    - `Gnawed` / `Preserved` / `Ancient Jawbone` -> **Rare Weapon or Quiver**
    - `Gnawed` / `Preserved` / `Ancient Rib` -> **Rare Armour**
    - `Preserved Cranium` -> **Rare Jewel**
    - `Vertebrae` -> **Waystone**
- **`/us/Liquid_Emotions`**:
  - `#LiquidItem` (`27` Delirium emotions), `#LiquidEmotionsPassives` (`875` Amulet Instilling Notable recipes), and `#LiquidEmotionsOnlyPassives` (`17` Delirium-exclusive notables that do not appear on the normal connected tree).
- **`/us/Quality`, `/us/Corrupted`, `/us/Expedition_Logbook`**:
  - `/us/Quality`: `#QualityRef` (`54`), `#GemsQuality` (`356` gem quality effects), plus Strongbox/Atlas/Abyss (`of Kurgal` `+(3–5)% to Quality of all Skills` on Amulets) quality modifiers.
  - `/us/Corrupted`: `#CorruptedMods` (`125` Vaal Orb corruption implicits across Weapons, Armour, Jewellery, and Jewels).
  - `/us/Expedition_Logbook`: `#Terrian` (`10` terrains), `#NPC` (`5`: Dannig, Tujen, Rog, Gwennen, Olroth), `#Areas` (`16`), and `#ExpeditionLogbookMod` (`24` Logbook implicit/area mods).

---

## 5. Section 4: `Quest`, `Acts`, `Classes`, `Passives`, `Waystones` & `EndGame`

### 5.1 Permanent Campaign Stat & Book Rewards (`/us/Passive_skill#QuestStats` — 104 Entries)
Critical for `CampaignAutopilot` and `ItemEvaluator` resistance/spirit verification:
- **Weapon Set Passive Skill Points (`24` total points)**:
  - *Act 1*: `CrowbellSkillBookUsed` (+2), `The Lost Lute` (Una's Lute, +2).
  - *Act 2*: `Tradition's Toll` (Kabala, Constrictor Queen in Keth, +2), `Final Letter` / Deshar (+2).
  - *Act 3*: `QuadrillaBossSkillBookUsed` (Mighty Silverfist in Jungle Ruins, +2), `SacrificialHeartDestroyed` (Aggorat altar with Sacrificial Dagger, +2).
  - *Act 4 & Interludes*: `SerpentClanCasterBossDropUsed` (+2), `A4BlindBeastSkillBookUsed` (Isle of Kin, +2), `A4Tattoo4Used` (+2), `InterludeFrozenPrisonerBossSkillBookUsed` (+2), `InterludePart2SkillBookUsed` (+2), `IceTusksSkillBookUsed` (+2), `InterludeFinalSkillBookUsed` (+2), `LogbookQuestRune1Used` (+1), `G5_6_7_FishCaught` (+1).
- **Permanent Spirit Upgrades (`+100` Base Campaign Spirit)**:
  - *Act 1*: `The King in the Mists` (Freythorn) -> `SpiritDraught1Used` (**`+30 to Spirit`**).
  - *Act 3*: `Ignagduk, the Bog Witch` (The Azak Bog) -> `GemcrustSkullUsed` (**`+30` / `+40 to Spirit`**).
  - *Act 4 / Endgame*: `SpiritDraught2Used` (**`+30 to Spirit`**), `LogbookQuestRune3Used` (**`+10 to Spirit`**).
- **Permanent Elemental Resistance, Life, Mana & Charm Rewards**:
  - *Act 1*: `Beira of the Rotten Pack` (Clearfell) -> `CroneDropUsed` (**`+10% to Cold Resistance`**); `Candlemass, the Living Rite` (Ogham Manor) -> `ManorGargoyleUsed` (**`+20 to Maximum Life`**).
  - *Act 2*: `KinarhaShrineActivated` (Spires of Deshar — Sisters of Garukhan) -> **`+10% to Lightning Resistance`**; `Valley of the Titans` Altar -> `MedallionSerpentActive` (**`30% increased Charm Charges gained, +1 Charm Slot`**) OR `MedallionHyenaActive` (**`30% increased Charm Effect Duration, +1 Charm Slot`**).
  - *Act 3*: `Blackjaw, the Remnant` (Jiquani's Machinarium) -> `SoulCoreConsumableUsed` (**`+10% to Fire Resistance`**); `Servi` Venom Draughts (The Venom Crypts, pick 1 of 3): `SnakeLadyPotionUsed1` (`25% increased Stun Threshold`), `SnakeLadyPotionUsed2` (`30% increased Elemental Ailment Threshold`), or `SnakeLadyPotionUsed3` (`25% increased Mana Regeneration Rate`).
  - *Act 4 & Interlude Boons*:
    - `Tattoo1/2/3Used`: `+5 Dexterity`, `+5 Intelligence`, `+5 Strength`; `Tattoo1_2/2_2/3_2Used`: `+5% Lightning / Cold / Fire Resistance`.
    - `DominusEstateLibraryBookUsed`: **`+5% to Chaos Resistance`**.
    - `Act4KaomTotemUsed`: `30% increased Global Armour, Evasion and Energy Shield` OR `Act4RakiataTotemUsed`: `+15% of Armour applies to Elemental Damage, Gain Deflection equal to 12% of Evasion, 12% faster start of ES Recharge`.
    - **7 Sekhema Boons (`InterludeP2Sekhemas_01`–`07`)**: `Tabana's Boon` (`+5% all Elemental Resistances`), `Orbala's Boon` (`3% increased Movement Speed`), `Ahkeli's Boon` (`15% increased Global Defences`), `Galai's Boon` (`20% increased Presence AoE`), `Halani's Boon` (`12% increased Cooldown Recovery Rate`), `Kochai's Boon` (`+5 to all Attributes`), or `Alima's Disgrace` (`5% increased Experience gain` at the cost of `-5% resistances / -3% move speed / -5% attributes`).
- **Gold Respec Cost Table (`/us/Passive_skill#GoldRespec` — Levels `1` to `100`)**:
  - Scales from `15 Gold` per point at Level 1 (`98 Gold` at Level 10, `163 Gold` at Level 14) up to endgame levels.

### 5.2 Campaign Acts & Interludes (`/us/Act`, `/us/Quest`, `/us/QuestRewards`)
- **`/us/Quest`**: `#QuestItem` (`202` quest items), `#QuestRewards` (`50` NPC reward tables), `#Quest` (`117` quest state definitions), `#Subzone` (`69` subzones).
- **Act Breakdown**:
  - `/us/Act_1` (`18` Areas, `18` Quests, `51` Text Audio, `G1_WorldMap` topology graph)
  - `/us/Act_2` (`23` Areas, `16` Quests, `36` Text Audio, `G2_WorldMap` topology graph)
  - `/us/Act_3` (`19` Areas, `9` Quests, `44` Text Audio, `G3_WorldMap` topology graph)
  - `/us/Act_4` (`20` Areas, `24` Quests, `58` Text Audio, `G4_WorldMap` topology graph — Kingsmarch, Whakapanu Island, Isle of Kin, Abandoned Prison, Wolvenhold, Kriar Village, Howling Caves)
  - `/us/Interlude` (`22` Areas across 3 Interludes: `Interlude: The Curse of Holten`, `Interlude: The Stolen Barya`, `Interlude: Doryani's Contingency`)
  - `/us/Act_5` (*Oriath*) & `/us/Act_6` (*Azmeri*): Releasing with **Patch `1.0.0`** on December 11, 2026 to replace the Interludes.

### 5.3 Character Classes, Ascendancies & Keystones (`/us/Ascendancy_class`, `/us/Keystone`, `/us/Notable`)
- **`12` Playable Classes & `26+` Ascendancies (`/us/Ascendancy_class`)**:
  1. **`Warrior`**: `Titan`, `Warbringer`, `Smith of Kitava`
  2. **`Ranger`**: `Deadeye`, `Pathfinder`
  3. **`Huntress`**: `Amazon`, `Ritualist`, `Spirit Walker`
  4. **`Witch`**: `Infernalist`, `Blood Mage`, `Lich`, `Abyssal Lich`
  5. **`Sorceress`**: `Stormweaver`, `Chronomancer`, `Disciple of Varashta`
  6. **`Mercenary`**: `Tactician`, `Witchhunter`, `Gemling Legionnaire`
  7. **`Druid`**: `Oracle`, `Shaman`
  8. **`Monk`**: `Invoker`, `Acolyte of Chayula`, `Martial Artist`
  9. **`Shadow`** *(New in `1.0.0`)*: `Assassin`, `Infiltrator`
  10. **`Duelist`** *(New in `1.0.0`)*: `Knight`, `Master of Arms`
  11. **`Marauder`** & **`Templar`** *(In client `.datc64` tables)*
- **`41` Keystones (`/us/Keystone` — `33` Base Tree + `8` Timeless Jewel Keystones)**:
  - **33 Base Tree Keystones**: `Resolute Technique`, `Giant's Blood` (wield 2H Axes/Maces/Swords in 1 hand at `3x` attribute requirements and `50%` less Life from Strength), `Unwavering Stance`, `Avatar of Fire`, `Blood Magic`, `Zealot's Oath`, `Ancestral Bond` (Totems reserve `75 Spirit` each, no limit), `Pain Attunement`, `Chaos Inoculation` (Life = 1, Immune to Chaos & Bleeding), `Eldritch Battery`, `Mind Over Matter`, `Whispers of Doom`, `Necromantic Talisman`, `Conduit`, `Resonance`, `Eternal Youth`, `Primal Hunger`, `Dance with Death`, `Heartstopper`, `Oasis` (Cannot use Charms, `30% more` Flask recovery), `Vaal Pact`, `Iron Reflexes`, `Glancing Blows` (Evade Unlucky, Deflect Lucky), `Elemental Equilibrium`, `Bulwark`, `Crimson Assault`, `Trusted Kinship` (2 Companions of different types), `Hollow Palm Technique`, `Blackflame Covenant`, `Ritual Cadence`, `Scarred Faith`, `Lord of the Wilds` (equip Sceptre while wielding a Talisman), `Wildsurge Incantation`.
  - **8 Timeless Jewel Keystones**:
    - **`Heroic Tragedy` (Expedition)**: `Black Scythe Training` (*Vorana* — `1% ES per 2 Str`), `Circular Teachings` (*Medved* — `1% Armour per 2 Dex`), `Knightly Tenets` (*Olroth* — `1% Evasion per 2 Int`).
    - **`Undying Hate` (Abyss)**: `Sacrifice of Flesh` (*Amanamu*), `Sacrifice of Loyalty` (*Kulemak*), `Sacrifice of Mind` (*Kurgal*), `Sacrifice of Blood` (*Tecrod*), `Sacrifice of Sight` (*Ulaman*).
- **`1,354` Notables (`/us/Notable`)**: `1,193` Base Tree Notables + `161` Timeless Jewel Notables.

### 5.4 Waystones & Endgame Atlas (`/us/Waystones`, `/us/EndGame`, `/us/atlas-skill-tree/`)
- **Area-Level Elemental Resistance Penalty Table (`/us/Waystones#LevelResistPenalty`)**:
  > [!IMPORTANT]
  > In PoE2, Elemental Resistance penalties scale dynamically by the **Area Level** you enter:
  > - `Area Level 1–15`: `0%`
  > - `Area Level 16–32`: `-10%`
  > - `Area Level 33–44`: `-20%`
  > - `Area Level 45–53`: `-30%`
  > - `Area Level 54–59`: `-40%`
  > - `Area Level 60–64`: `-50%`
  > - `Area Level 65+`: **`-60%`**
- **Waystone & Atlas Data Tables (`/us/Waystones`)**:
  - `#WaystonesItem` (`16` tiers), `#EndGameMaps` (`173` Endgame Map areas with full boss stats), `#MapLegends` (`36` Atlas biome/content icons), `#MapDeviceRecipes` (`14` Reliquary Vault & Pinnacle recipes), `#DesecratedWaystoneMods` (`19` Abyssal prefixes/suffixes), `#WaystonesMods` (`107` standard prefixes/suffixes), `#MapContent` (`69`), and `#KiracLevels` (`16` Map Level `68`–`83` completion thresholds from `0` to `101` maps).

---

## 6. Section 5: All 17 League & Endgame Mechanics Hubs

1. **`/us/Atziris_Temple` (*Atziri v0.4*)**: `81` Temple Rooms (`Garrison`, `Commander`, `Armoury`, `Smithy`, `Synthflesh Lab`, `Spymaster`, `Thaumaturge`, `Flesh Surgeon`, `Royal Architect`), `15` Upgrades, `9` Medallions, `23` Temple Crafting actions, `100` Temple Levels, and pinnacle boss **`Atziri, the Red Queen`**.
2. **`/us/The_Burning_Monolith`**: Level `74` Pinnacle arena for **`The Arbiter of Ash`** / **`The Arbiter of Divinity`**, unlocked by collecting the 3 Citadel fragments:
   - **The Iron Citadel (Blue)**: Boss `Count Geonor` -> drops `Ancient Crisis Fragment` / `Primary Calamity Fragment`.
   - **The Copper Citadel (Orange)**: Boss `Jamanra, the Abomination` -> drops `Faded Crisis Fragment` / `Secondary Calamity Fragment`.
   - **The Stone Citadel (Red)**: Boss `Doryani, Royal Thaumaturge` -> drops `Weathered Crisis Fragment` / `Tertiary Calamity Fragment`.
3. **`/us/Trial_of_the_Sekhemas`**:
   - **4 Floors (`#Floors`)**: Floor 1 `Test of Strength` (`Rattlecage, the Earthbreaker`), Floor 2 `Test of Will` (`Rafiq of the Frozen Spring` & `Hadi of the Flaming River`), Floor 3 `Test of Cunning` (`Ashar, the Sand Mother`), Floor 4 `Test of Time` (`Zarokh, the Temporal`).
   - `18` Pledges, `48` Boons, `58` Afflictions, `84` Rooms, and `12` Relic Inventory slot unlock coordinates (`#RelicInventory`).
4. **`/us/The_Trial_of_Chaos`**:
   - Bosses: `Uxmal, the Beastlord`, `Chetza, the Feathered Plague`, `Bahlak, the Sky Seer`, and **`The Trialmaster`**.
   - `122` Trial Modifiers (`#Modifiers`), `21` Currency Wagers (`#Wager`), and `3` Trial Lengths (`Level 1 = 4 rooms`, `Level 60 = 7 rooms`, `Level 75 = 10 rooms`).
5. **`/us/Breach`**: `19` Breach items (Splinters, Breachstone, 8 Catalysts), `19` Atlas Passives, `16` Encounter Skills, and pinnacle boss **`Xesht, We That Are One`** (`7` Uniques).
6. **`/us/Ritual`**: `22` Ritual items (Omens, `Audience with the King`), `20` Atlas Passives, `11` Ritual Altars/Rune types, and pinnacle boss **`The King in the Mists`** (`5` Uniques).
7. **`/us/Delirium`**: `16` Delirium items (`Simulacrum Splinter`, `Simulacrum`, Liquid Emotions), `44` Delirium Mods, `17` Atlas Passives, and bosses **`Kosis, The Revelation`** (`7` Uniques) & **`Omniphobia, Fear Manifest`**.
8. **`/us/Expedition`**: `17` Expedition items (Artifacts, Coinage, Logbooks), `62` Remnant Mods (`#RemnantMod`), `57` Minimap Icons, `15` Atlas Passives, and bosses **`Olroth, Origin of the Fall`** (`5` Uniques), **`Uhtred`**, **`Vorana`**, and **`Medved`**.
9. **`/us/Abyss` (*v0.3*)**: `27` Abyss items (Preserved Bones, Abyssal Eyes, Lightless Uniques), `14` Abyss Uniques, `23` Abyss Archnemesis Mods, and bosses **`Tasgul`**, **`Vandroth`**, **`Igrulog`**, and **`Vessel of Kulemak`**.
10. **`/us/Azmeri_Spirit` (*v0.2*)**: `4` Wisp types (`#Wisps`), `12` Torment/Spirit modifiers (`#Torment`), `38` Refs, and `1` Unique.
11. **`/us/Rogue_Exile`**: `14` named Rogue Exiles (`#RogueExiles`) that wear full player unique loadouts and drop their equipped items on death.
12. **`/us/Archnemesis`**: `178` Monster Archnemesis Mods (`#ArchnemesisMods`), `91` Player-gained Archnemesis Mods (`#PlayerArchnemesisMods` for `Headhunter` / `Ritual Sacrifice`), and `23` Abyss Archnemesis Mods.
13. **`/us/Shrine`**, **`/us/Strongbox`**, **`/us/Essence`**, and **`/us/Runes_of_Aldur_league`**: `43` Shrines, `278` Strongboxes (`12` Unique Strongboxes, `171` Strongbox Mods), `95` Essences (`82` Essence Stash Tab slots), and *Runes of Aldur* league mechanics.

---

## 7. Section 6: `Monster`, `GameConstants`, `Commands`, `MinimapIcons`, `NPCs` & `Economy`

1. **`/us/Monster` (`736` Monsters & `497` Monster Mods)**:
   - `#Monster` (`736` monster pages with per-level Life, Damage, Attack Time, Armour, Evasion, Energy Shield, and Elemental/Chaos Resistances), `#MonsterMods` (`497`), `#MonsterDefault` (`33`), `#MonsterStats` (`100` levels), `#MonsterMagicStats` (`21`), `#MonsterRareStats` (`23`), and `#MonsterUniqueStats` (`21`).
2. **`/us/Commands` (`52` Slash Commands & `23` Realms)**:
   - **52 Slash Commands**: Includes PoE2-specific commands such as `/resetatlas`, `/reclaimjewels`, `/reclaimexpeditioninventories`, `/reloaditemfilter`, `/itemfilter <name>`, `/reset_xp`, `/remaining`, `/deaths`, `/kills`, `/hideout`, `/guild`, `/town`, `/exit`, `/destroy`.
   - **23 Realms**: `America` (Texas), `WashingtonDC`, `SanJose` (California), `Europe` (Amsterdam), `London`, `Frankfurt`, `Milan`, `Singapore`, `Australia`, `Stockholm`, `Brazil` (Sao Paulo), `Paris`, `Miami`, `Russia` (Moscow), `Aotearoa` (Auckland), `Japan`, `Korea` (Seoul), `Canada` (East), `SouthAfrica`, `HongKong`, and `TestOne`/`TestTwo`/`TestThree`.
3. **`/us/MinimapIcons` (`653` Minimap Icons & `18` Monster Icons)**:
   - Maps internal `MinimapIcons.datc64` icon names (`Id`) and sprite coordinates to in-game radar symbols (correlating 1:1 with `DPB2` minimap/quest state and `exCore2` radar icons).
4. **`/us/NPCs` & Lore (`53` Historical Lore Pages)**:
   - `#NPCsDoodadCategory` (`15`), `#TextAudio` (`309`), `#Conversation` (`306`), `#NPCTalk` (`45`), `/us/FlavourText`, and `53` lore encyclopedias (`Atziri` through `Lumerius`).
5. **`/us/Economy` (PoE2DB Native Currency Exchange Tracker)**:
   - Tracks 24-hour Chaos/Divine values, 7-day sparklines, and 24-hour traded volume across **13 tabs**: `Currency` (`34`), `Fragments`, `Ritual`, `Essences`, `Breach`, `Delirium`, `Expedition`, `Runes`, `Soul Cores`, `Idols`, `Uncut Gems`, `Abyss`, `Gems`, and `Atziri's Temple`.

---

## 8. Section 7: `Version 1.0.0` (*Conquerors of Wraeclast* — Dec 11, 2026 Full Release Preview)

Published on `/us/Version_1.0.0`, `/us/Shadow`, and `/us/Duelist`:
- **Campaign Conclusion (`Act 5: Oriath` & `Act 6`)**: Concludes the PoE2 campaign (replacing the temporary Interludes) as players return to war-torn Oriath to battle the Twilight Order and the Beast.
- **New Class — `Shadow` (`Assassin` & `Infiltrator` Ascendancies)**:
  - Specializes in **Daggers**, **Traps** (`8` trap types that detonate sequentially upon leaving Stealth), **Stealth** (kills reset Stealth cooldown), **Shades** (shadow clones), **`Darkness`** resource, and **`Eclipse`**.
- **New Class/Ascendancy — `Duelist` (`Knight` & `Master of Arms`)**:
  - **`Knight`** recruits a customizable **`Squire Companion`** (outfitted with weapons, armour, and melee Skill Gems), deploys empire **`War Banners`**, and rides a chariot with **`Mounted Charge`**.
- **New League — `Conquerors of Wraeclast`**:
  - Large-scale faction conquest across `100` Atlas castles (`Ezomytes`, `Maraketh`, `Karui`) and vampire lord **`Severa`**, `3` Independent Commanders for autonomous Atlas missions, and a new **Blood-Infused Reforging** crafting system that replaces unwanted modifiers with permanently fractured modifiers.
