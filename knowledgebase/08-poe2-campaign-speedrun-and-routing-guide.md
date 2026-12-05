# 08. Path of Exile 2 Campaign Speedrun & Optimal Leveling Route Guide (`Patch 0.5 / 0.5.5 Forbidden Rites`)

> **Scope & Sources Synthesized**:
> - **Domistae PoE2 Codex (`0.5.5 Forbidden Rites`)**: `https://domistae.github.io/poe2-leveling/` ([Leveling Hub](https://domistae.github.io/poe2-leveling/poe2_leveling_guide.html), [Act I](https://domistae.github.io/poe2-leveling/poe2_act1_guide.html), [Act II](https://domistae.github.io/poe2-leveling/poe2_act2_guide.html), [Act III](https://domistae.github.io/poe2-leveling/poe2_act3_guide.html), [Act IV](https://domistae.github.io/poe2-leveling/poe2_act4_guide.html), [Interludes 5.1–5.3](https://domistae.github.io/poe2-leveling/poe2_interludes_guide.html))
> - **Maxroll PoE2 Campaign Walkthrough & League Cheat Sheet (`havoc616` / `Tenkiei`)**: `https://maxroll.gg/poe2/getting-started/path-of-exile-2-campaign-guide` & `https://maxroll.gg/poe2/resources/campaign-league-mechanic-rewards-cheat-sheet`
> - **AOEAH 0.5 Campaign Speedrun & Fast Leveling Route Guide (`Angormus` / `Enormous` meta)**: `https://www.aoeah.com/news/4581--poe-2-05-campaign-speedrun--fast-leveling-route-guide`
> - **LepreStore Fast Campaign Walkthrough & Cheese Spots**: `https://leprestore.com/guides/poe-2/campaign-guide/`
> - **PoE2 Wiki Acts Quick Guide**: `https://www.poe2wiki.net/wiki/Guide:Acts_quick_guide`
> - **Local Workspace Ground Truth**: [`knowledgebase/07-poe2db-complete-encyclopedia-deep-dive.md`](07-poe2db-complete-encyclopedia-deep-dive.md) & `evidence/excore2/exilecampaigns2-route.json` (`19,380`-line quest/flag state machine).

---

## 1. Core Speedrunning Pillars (The Sub-4 to 5-Hour Formula)

1. **"Town Is Lava" & Continuous Forward Motion**:
   - Never idle in town. Even moving in an uncertain direction inside a combat zone beats standing still in town.
   - Do inventory management and vendor hovering **during town/caravan/boat movement or dialogue animations**.
   - Make at most **1–2 vendor checks per Act** (only at weapon base or movement speed boot breakpoints) using a pre-written **Vendor Regex** string.
2. **Mobility Meta — Wolf Form + `Pounce` (Weapon Set 2) vs. Sprinting**:
   - **99% of classes** can equip any **Talisman** (Primal weapon, prefer high local Attack Speed) in **Weapon Set 2 (offhand/swap)**, set **Wolf Form** as default on swap, and engrave **`Pounce`** at **Character Level 6 (Tier 3 Uncut Skill Gem)**.
   - Using `Pounce` on cooldown gives near-sprint speed **without** the Sprint heavy-stun/knockdown penalty when clipped by stray ranged projectiles.
   - Prioritize **Movement Speed Boots** (`10%` at Level 1+, `15%–20%` at Level 16/33+; or Uniques `Luminous Pace` [10% MS] / `Wanderlust` [Lv 11, 20% MS, slow-immune]).
3. **XP Management & Target Selection (`Magic Packs = 3.5x XP`)**:
   - **Kill Magic (Blue) Packs, Skip White Stragglers & Tanky Rares**: Magic monsters grant **~3.5x the XP** of normal white monsters for minimal extra time. Skip isolated white mobs and skip tanky yellow Rares unless your single-target bursts them instantly or they guard a quest/ritual objective.
   - **Safe Under-Level Formula**: You receive **zero XP penalty** when staying within the safe margin below `AreaLevel` (press `Tab` to view):
     $$\text{Safe Margin} = 3 + \left\lfloor \frac{\text{CharacterLevel}}{16} \right\rfloor$$
     Staying **2–3 levels below the zone level** is optimal speedrun pace. Target **Lv 14** for Geonor (Act 1), **Lv 28–29** for Jamanra (Act 2), **Lv 40–42** for Doryani (Act 3), **Lv 52** for Tavakai (Act 4), and **Lv 58–60** entering Maps after the Interludes.
4. **Weapon Breakpoints, Free Red Vale Rack & Currency Rationing**:
   - **Never Mule**: Do not waste time creating a second character for starter gear/gems. In **Act 1 (`The Red Vale`)**, clicking the **Weapon Racks** is **guaranteed** to drop every 2nd-tier martial weapon (`Long Quarterstaff`, `Smithing Hammer`, `Tense Crossbow`).
   - **Spend Currency Only at Base Breakpoints**:
     - *Crossbows*: **Lv 8** (first affix tier), **Lv 16 `Varnished Crossbow`** (carries all of Act 2), **Lv 33**.
     - *Maces/Hammers*: **Lv 4**, **Lv 11**, **Lv 22 `Cultist Greathammer`**.
     - *Casters/Minions*: Prioritize **`+X to Level of all Spell / Projectile / Attack / Minion Skills`** on Wands, Staves, Foci, Sceptres, Bows, and Quivers.
   - **Currency Rationing**: Use `Orb of Transmutation` + `Orb of Augmentation` freely on breakpoint bases, but limit yourself to **1–2 `Regal Orbs` per Act** (strictly on weapons). Save `Artificer's Orbs`, `Blacksmith's Whetstones`, and `Greater Runes` for key breakpoints or end-of-Act 4 transition gear.
   - **Gold Priority**: **Belts** have the highest Gold-per-inventory-slot ratio (1x2 slots) when looting for vendor gold. Leave off-attribute rares **unidentified** before selling (`6x` Gold multiplier vs `2x` when identified).
5. **Life Flask, EHP & Boss Resistance Swap Rules**:
   - **Mandatory Life Flask Upgrades**:
     - **Lv 4**: `Medium Life Flask` (`90` Life / 5s — free from Areagne's Cauldron in Grelwood without even killing her)
     - **Lv 10**: `Greater Life Flask` (`150` Life / 4s — **must buy/equip before Executioner & Geonor**)
     - **Lv 16**: `Grand Life Flask` (`260` Life / 4s)
     - **Lv 23**: `Giant Life Flask`
     - **Lv 30+**: Upgrade at Servi in Ziggurat Encampment and every ~10 levels thereafter. Always roll flasks Magic for `"increased amount recovered"`.
   - **Life + ES Benchmarks**: End of Act 1 = **`~300`** | End of Act 2 = **`~600`** | End of Act 3 = **`~900`** | End of Act 4 = **`~1,200+`**. Equip a high-base Body Armour early (a single Act 1 chest piece increases survival from ~6 hits to ~8 hits).
   - **Boss Elemental Resistance Priorities** (swap Runes/Rings/Charms before entering arena):
     - **Act 1 (`Count Geonor`)**: **Cold Resistance** (+ `Raise Shield` blocks his freezing projectiles)
     - **Act 2 Early (`Rudja` / `Azarian`)**: **Fire Resistance** (pick `Offering of Fire` in Buried Shrines for a free `Ruby Ring` + `Lesser Desert Rune`)
     - **Act 2 Final (`Tor Gul` / `Jamanra`)**: **Lightning Resistance** (+ some Fire)
     - **Act 3 (`Viper Napuatzi`)**: **Chaos & Poison / Fire** (`Antidote Charm`)
     - **Act 3 Final (`Doryani`)**: **Lightning & Fire Resistance**
     - **Act 4 (`Torvian` / `Tavakai`)**: **Fire & Tri-Elemental Resistance**
   - **Area-Level Resistance Penalty**: Remember that entering zones at `AreaLevel 16 / 33 / 45 / 54 / 60 / 65+` applies `-10% / -20% / -30% / -40% / -50% / -60%` Elemental Resistance penalties!
6. **Ascendancy Timing & Leveling Ascendancy Meta**:
   - **Delay 1st Ascendancy from Lv 22 to Lv 28**: Skip the mobile `Balbala, the Traitor` fight in `Traitor's Passage` (Lv 17). Instead, kill the **Watchful Twins (`Hunin, Storm Caller` & `Mugin, Frost Bringer`)** in **Deshar (Lv 26–27)** for a **Lv 28 `Djinn Barya`**. When entering `Trial of the Sekhemas` at Lv 28, manually select the Lv 28 Barya (not the Lv 22 default) for much stronger rewards and an effortless boss kill.
   - **Trial of the Sekhemas Room Priority**: **`Ritual > Chalice > Hourglass > Gauntlet`** (Rares chunk the timer in Hourglass and are marked in Chalice; always `Augment` a 1-mod Relic).
   - **Trial of Chaos (`Act 3`, Lv 33–40)**: **Soul Core Animation-Cancel Tech** — Dodge Roll between the *slam* and *twist* of the Soul Core placement animation to duplicate a single Soul Core across all altars!
   - **Leveling Ascendancies**: Pick front-loaded Ascendancies during campaign (`Infernalist -> Demon Form`, `Warrior -> Smith of Kitava` [stash a *white* body armour first!], `Mercenary -> Sorcery Ward`) and respec at endgame. **Warning**: Lock in your final Ascendancy choice *before* claiming the final `+2 Skill Points` from The Hooded One after completing all 3 Interludes.
7. **Boss Spawn Damage Reduction & Dialogue/Checkpoint Skips**:
   - **Strip Boss Spawn DR**: Bosses have high decaying damage reduction when they first become targetable, which decays faster the **further the boss walks**. Stand **off to the side** when a boss spawns to force it to walk toward you before dumping burst cooldowns!
   - **UI & Hotkey Micro-Tech**:
     - In `Options -> Game`, disable **Gemcutting Restrictions** and **Equipping Restrictions**.
     - Hold **`Ctrl` + Left-Click** on the Passive Tree to allocate points without clicking Confirm; bind **`Quick Assign`** in hotkeys for instant attribute pathing.
     - Use **`Ctrl + Shift + Left-Click`** / **`Right-Click`** to bind skills directly to Weapon Set 1 or Weapon Set 2.
   - **Checkpoint & Dialogue Skips**:
     - *Cemetery of the Eternals*: After opening the Memorial Gate, immediately click `Respawn at Checkpoint` to skip Lachlann's long walking monologue.
     - *The Halani Gates*: If Sekhema Asala gets stuck fighting terracotta soldiers, click `Respawn at Checkpoint` to snap her directly to the gate.

---

## 2. In-Zone Visual Navigation Cues (`Patch 0.5 / 0.5.5` Streamlined Tells)

GGG level designers reworked campaign tilesets in `0.5+` and embedded deterministic **in-world visual navigation cues** so runners never have to memorize static maps:

| Act & Zone | Visual / Audio Cue | Exact Destination It Points To |
| :--- | :--- | :--- |
| **Act 1 — `The Grelwood`** | **Glowing Magical Roots** on the forest floor | Leads directly to the **Tree of Souls** (`Una` & Runic Seals). |
| **Act 1 — `The Grelwood`** | **Follow the River Upstream** | Leads directly to **`The Red Vale`** entrance. Also, `The Grelwood` Waypoint and `The Grim Tangle` entrance always spawn on **opposite sides** of the zone. |
| **Act 1 — `The Grim Tangle`** | **Mushroom Clusters** vs. **Casket Trail** | **Mushrooms** lead to `Ervig, Rotted Druid` (optional Support Gem); **Caskets** lead directly to **`Cemetery of the Eternals`**. |
| **Act 1 — `Mausoleum of the Praetor`** | **Glowing Pillar Switch** near a large sarcophagus + checkpoint | Opens the hidden **`Forgotten Riches`** vault (repeatable gold + rare chests). |
| **Act 1 — `The Hunting Grounds`** | **Locust Trail** (after clearing the small in-zone Ritual) | Flies directly to the **`Freythorn`** entrance. |
| **Act 1 — `The Hunting Grounds`** | **Blood Trails** (dead livestock) vs. **Road Signpost** | **Blood trails** lead straight to **`The Crowbell`** (`+2 Skill Points`); the **Signpost** points to **`Ogham Farmlands`**. |
| **Act 1 — `Freythorn`** | **Dark Smoke Tendrils** from the central Boss Ritual Altar | Point along the exact vector toward each **uncleared small Ritual Altar**. |
| **Act 1 — `Ogham Village`** | **Paved Cobblestone Road** | Leads directly to **Renly's Workshop** (`Smithing Tools` for Salvage Bench + `Blacksmith's Chest` for `Artificer's Orb` & `Blank Rune`). |
| **Act 1 — `Ogham Manor`** | **Alternating Staircase Vector (Zig-Zag Rule)** | Each floor descends in the **opposite direction** from the floor above (if Floor 1 boss/exit is Left, Floor 2 exit is Right). |
| **Act 2 — `Mawdun Mine`** | **Connected Railroad Tracks** | At every track junction, follow the **connected turnout rail** to stay on the main path to `Rudja, the Dread Engineer` and skip dead ends. |
| **Act 2 — `Traitor's Passage`** | **Yellow Maraketh Parchment Seals** on tunnel walls | At the guaranteed intersection, the branch with **Yellow Parchment** leads to **`Balbala, the Traitor`**; the bare branch leads to **`The Halani Gates`**. |
| **Act 2 — `Mastodon Badlands`** | **Cracks in the Ground** | Follow the surface cracks straight to the **`Lightless Passage`** (`Well of Souls` / Abyssal Desecration unlock). |
| **Act 2 — `Valley of the Titans`** | **3 Giant Buried Titan Heads** | Visible from far away; each head marks the entrance to one of the **3 Ancient Seals** (arranged in a triangle around the perimeter). |
| **Act 3 — `Jungle Ruins`** | **Explorer Camps** (talk to the Explorers) | Talking to the camp explorers **reveals the next zone transition directly on your minimap**. |
| **Act 3 — `Jiquani's Machinarium`** | **Loot Filter Audio Drop Sound** | Small Soul Cores trigger loot-filter drop audio off-screen when you walk near their room (`U-shaped` layout). |
| **Act 3 — `The Drowned City` & `Utzaal`** | **Identical Mirrored Layout & Paved Road** | `Utzaal` (Past) shares the exact layout of `The Drowned City`; follow the paved road to the post-bridge chokepoint for **`Viper Napuatzi`**. |
| **Act 3 — `Temple of Kopec`** | **Triangular Floor Rule** | Each pyramid floor is a triangle; the **far corner** from your entry stairs has a `50%` chance of holding the exit stairs. |
| **Act 3 — `Aggorat`** | **Town Crier Chanting Audio** | Follow the chanting voice to the pyramid edge (`Sacrificial Altar` top-right for `+2 Skill Points`, `The Black Chambers` top-left). |
| **Interlude 5.2 — `The Khari Crossing`** | **Wayfinder's Seals** | Point west toward **`Pools of Khatal`**; `Molten Shrine` (`Skullmaw Stairway`, `+5% Max Life`) is north-east near `The Galai Gates`. |
| **Interlude 5.3 — `Kriar Village` & `Kriar Peaks`** | **2 Roving Azmeri Wisps** & **Blue Spirit Owls** | Roving Wisps guide you down the linear path to **`Lythara`** (`+40 Spirit`); **Blue Spirit Owls** at `10–11 o'clock` in `Kriar Peaks` mark **`Elder Madox`** (Free Unique Item). |

---

## 3. Act-by-Act Speedrun Routing Checklist (`Acts I–IV & Interludes 5.1–5.3`)

### Act I — Ogham (`Target Level: 1 -> 14` | `+4 Skill Points`, `+30 Spirit`, `+20 Life`, `+10% Cold Res`, `Salvage Bench`)
1. **`The Riverbank` (Lv 1)**: Talk to Wounded Man -> kill Zombie & equip weapon -> open `GallowsTutorialChest2` (socket Skill Gem) -> kill **`The Bloated Miller`** -> enter `Clearfell Encampment`.
2. **`Clearfell Encampment`**: Talk to Renly (`Uncut Skill Gem Lv 1`). Buy/equip a **Talisman** in Weapon Set 2 if available for Wolf Form mobility.
3. **`Clearfell` (Lv 2–3)**:
   - Loot **Abandoned Stash** in the Mysterious Campsite (`Uncut Skill Gem Lv 1`).
   - Kill **`Beira of the Rotten Pack`** (center/north) -> consume `Head of the Winter Wolf` (**`+10% Cold Resistance`**).
   - *Skip `The Mud Burrow` (`The Devourer`)* in pure speedruns unless your build urgently needs an extra `Uncut Support Gem Lv 1`.
   - Tag Waypoint and cross bridge into **`The Grelwood`**.
4. **`The Grelwood` (Lv 3–5)**:
   - Follow **glowing roots** to **Tree of Souls** -> tag Waypoint & summon Una.
   - *(Optional)* Open the **Cauldron** inside Areagne's Hut for free **Medium Life & Mana Flasks** (you do not need to kill Areagne to loot the cauldron!).
   - Tag `The Grim Tangle` Waypoint (opposite side of Grelwood WP), then follow the **river upstream** into **`The Red Vale`**.
5. **`The Red Vale` (Lv 5–6)**:
   - Activate **3 Obelisks of Rust** & kill **`The Rust King`** (`Runed Girdle` / `Guard` / `Skull Cap` + `Uncut Skill Gem Lv 3`).
   - **Click the Weapon Racks** for guaranteed Tier-2 martial weapons (`Long Quarterstaff`, `Smithing Hammer`, `Tense Crossbow`).
   - Portal to Town -> talk to Renly for **`Runed Spikes`** -> Waypoint to `The Grelwood` -> stab 3 Runic Seals at Tree of Souls -> talk to Una -> Portal to Town -> talk to Una -> Waypoint to **`The Grim Tangle`**.
6. **`The Grim Tangle` (Lv 6)**:
   - Follow the **Casket trail** straight to **`Cemetery of the Eternals`** (skip `Ervig, Rotted Druid` unless you want an extra Support Gem).
7. **`Cemetery of the Eternals`, `Mausoleum` & `Tomb` (Lv 6–9)**:
   - Talk to `Lachlann the Lost` and tag Waypoint.
   - **Speedrun Order**: Run **`Mausoleum of the Praetor` (`Draven`) FIRST**, then **`Tomb of the Consort` (`Asinia`) SECOND** (so Asinia's zone/drops scale higher; grab `Haunted Treasure` in Tomb for a guaranteed Rare + Support Gem Lv 1).
   - Open the **Memorial Gate** -> *click `Respawn at Checkpoint` to skip Lachlann's monologue* -> kill **`Lachlann of Endless Lament`** (melee can stand between his legs) -> loot `Count Lachlann's Ring` -> step into **`The Hunting Grounds`** to tag its Waypoint -> Portal to Town -> talk to Una & **The Hooded One** (unlocks free mass Identification).
8. **`The Hunting Grounds` & `Freythorn` (Lv 10–12)**:
   - Follow **blood trails** to kill **`The Crowbell`** (**`+2 Weapon Set Passive Skill Points`**).
   - Clear the small in-zone Ritual (`Uncut Support Gem Lv 1`) and follow the **locust trail** to **`Freythorn`** (also tag `Ogham Farmlands` Waypoint if passed).
   - In **`Freythorn`**, follow the **dark smoke tendrils** from the main altar to clear the 3 small Ritual Altars -> kill **`The King in the Mists`** (Purple debuff = **Keep Moving**; Red debuff = **Stand Still**) -> consume `Gembloom Skull` (**`+30 Spirit`** + **`Uncut Spirit Gem Lv 4`**).
9. **`Ogham Farmlands` & `Ogham Village` (Lv 12–13)**:
   - In `Ogham Farmlands`, pounce through the berry bushes near the checkpoint hut to loot **`Una's Lute`** (**`+2 Weapon Set Passive Skill Points`** from Una in town).
   - In `Ogham Village`, follow the **cobblestone road** to Renly's Workshop -> loot **`Smithing Tools`** (unlocks **Salvage Bench**; *once per league*) and **`Blacksmith's Chest`** (guaranteed **`Artificer's Orb`** + **`Blank Rune`**).
   - Kill **`The Executioner`** -> pull Lever -> free Leitis -> enter **`The Manor Ramparts`** & tag Waypoint -> Portal to Town (claim `+2 Skill Points` from Una, `Uncut Skill Gem Lv 5` from Leitis, and **upgrade to a `Greater Life Flask` [Lv 10]**).
10. **`The Manor Ramparts` & `Ogham Manor` (Lv 13–14)**:
    - Enter `Ogham Manor`. On **Floor 1**, kill **`Candlemass, the Living Rite`** -> consume `Candlemass' Essence` (**`+20 Maximum Life`**).
    - Descend using the **Zig-Zag rule** (opposite direction each floor) to **Floor 3** -> equip Cold Resistance -> kill **`Count Geonor`** (stand off to the side at spawn to strip DR; dodge-roll under his sword in Phase 2) -> Portal to Town -> talk to The Hooded One (`"Follow the Beast's trail"`) -> **Act II**.

---

### Act II — Vastiri Desert (`Target Level: 14 -> 29` | `+4 Skill Points`, `+10% Lightning Res`, `+1 Charm Slot`, `1st Ascendancy`)
1. **`Vastiri Outskirts` & `The Ardura Caravan` (Lv 14–15)**:
   - Hug the edge to find and kill **`Rathbreaker`** (stay away from the top cliff edge so javelin throwers don't aggro) -> Portal/Checkpoint back -> talk to Zarka (`Uncut Skill Gem Lv 5`) -> board **`The Ardura Caravan`**.
   - Talk to The Hooded One & Sekhema Asala -> use Desert Map to visit `The Halani Gates` (blocked) -> talk to Asala -> Desert Map to **`Mawdun Quarry`**.
2. **`Mawdun Quarry` & `Mawdun Mine` (Lv 15–16)**:
   - Loot `Faridun War Cache` near the bridge checkpoint in Quarry (`Artificer's Orb`).
   - In **`Mawdun Mine`**, follow **connected railroad tracks** -> kill **`Rudja, the Dread Engineer`** (`Uncut Skill Gem Lv 6`) -> free `Risu` -> Portal to Caravan -> talk to Risu & Asala -> Desert Map to **`Traitor's Passage`**.
3. **`Traitor's Passage` & `The Halani Gates` (Lv 17–18)**:
   - In `Traitor's Passage`, ignore the yellow-parchment branch (`Balbala` — **skip until Lv 28 Deshar Barya!**) and take the bare branch straight to **`The Halani Gates`**.
   - Summon Asala, escort her through the 3 gates (checkpoint-reset if she lags), defeat **`Jamanra, the Risen King`**, run down the stairs to the sandstorm -> Portal to Caravan -> talk to Zarka (`Uncut Skill Gem Lv 7`) & Asala.
4. **`Mastodon Badlands` & `The Bone Pits` FIRST (Lv 19–21)**:
   - **Speedrun Order**: Run **Mastodon Badlands BEFORE Keth** so Keth scales up and `Kabala` drops a **Level 7 Skill Gem**!
   - *(Once per league)* Follow **ground cracks** in `Mastodon Badlands` to `Lightless Passage` -> `The Well of Souls` -> talk to `Lurking Creature` (unlocks **Abyssal Desecration Crafting**).
   - In **`The Bone Pits`**, kill hyenas/Goliaths until **`Sun Clan Relic`** drops, and kill **`Iktab & Ekbab`** for **`Mastodon Tusks`** -> Portal to Caravan.
5. **`Keth`, `The Lost City` & `Buried Shrines` (Lv 22–24)**:
   - In **`Keth`**, kill serpent enemies until **`Kabala Clan Relic`** drops, and kill **`Kabala, Constrictor Queen`** (**`+2 Weapon Set Passive Skill Points`** + Lv 7 Gem).
   - Pass through `The Lost City` into **`Buried Shrines` / `The Heart of Keth`** -> open the **Elemental Offering** (pick Fire/Water/Lightning for a guaranteed **Resistance Ring + Lesser Elemental Rune**) -> kill **`Azarian, the Forsaken Son`** (keep him away from the 4 corner fire-pots!) -> ignite Water Goddess for **`The Essence of Water`** -> Portal to Caravan.
6. **`Valley of the Titans` & `The Titan Grotto` (Lv 25–26)**:
   - Place both `Sun Clan` and `Kabala Clan Relics` into the **Relic Altar (Medallion)** near the Waypoint for **`+1 Charm Slot`** + **`30% increased Charm Charges gained`** (or Duration; swappable anytime).
   - Follow the **3 Giant Buried Titan Heads** around the perimeter to click the **3 Ancient Seals** -> enter **`The Titan Grotto`**.
   - Kill **`Zalmarath, the Colossus`** (stand under his **right armpit** to cheese most slams) -> loot **`The Flame Ruby`** -> Portal to Caravan -> talk to Zarka for **`The Horn of the Vastiri`** -> travel to `Traitor's Passage` node on Desert Map -> walk to the **front prow of the Caravan** and **Sound the Horn** -> talk to Asala -> Desert Map to **`Deshar`**.
7. **`Deshar`, `Path of Mourning` & `The Spires of Deshar` (Lv 26–27)**:
   - In **`Deshar`**, loot **`Final Letter`** from the `Fallen Dekhara` corpse (deliver to Shambrin in town for **`+2 Weapon Set Passive Skill Points`**) and kill the 2 Vulture bosses (**`Hunin, Storm Caller` & `Mugin, Frost Bringer`**) for a **Lv 28 `Djinn Barya`**.
   - Cross `Path of Mourning` into **`The Spires of Deshar`** -> click **`Sisters of Garukhan` Shrine** (**`+10% Lightning Resistance`**) -> kill **`Tor Gul, the Defiler`** -> Portal to Caravan.
8. **`Trial of the Sekhemas` (Lv 28 — 1st Ascendancy) & `The Dreadnought` (Lv 28–29)**:
   - Travel to **`Trial of the Sekhemas`**, manually insert your **Lv 28 `Djinn Barya`**, prioritize `Ritual > Chalice > Hourglass > Gauntlet`, and claim your **First Ascendancy (2 Points)**.
   - *(Note: `Dreadnought Vanguard` was removed in Patch 0.5!)* Travel directly to **`The Dreadnought`** -> stack Lightning Resistance -> kill **`Jamanra, the Abomination`** (pin him against a wall edge so he doesn't teleport backward; stand behind Asala's shield during the windstorm) -> Portal to Caravan -> talk to Hooded One & Asala (`"Travel to the Sandswept Marsh"`) -> **Act III**.

---

### Act III — Utzaal & Aggorat (`Target Level: 30 -> 42` | `+4 Skill Points`, `+30 Spirit`, `+10% Fire Res`, `Reforging Bench`, `2nd Ascendancy`)
> **Patch `0.5` Route Streamlining**: `Infested Barrens` is entered directly from `Jungle Ruins`, and **`The Azak Bog` is now a side zone inside `The Matlan Waterways`** (no longer in Infested Barrens!). Also, **6 `Vaal Beacons`** across Act 3 (`Jungle Ruins`, `Venom Crypts`, `Infested Barrens`, `Chimeral Wetlands`, `Jiquani's Sanctum`, `Matlan Waterways`) unlock the core **Fate of the Vaal** portal.

1. **`Sandswept Marsh` & `Ziggurat Encampment` (Lv 30)**:
   - Loot **Orok Campfire Basket** (guaranteed **`Lesser Jeweller's Orb`**) and optional `Rootdredge` (`Uncut Skill Gem Lv 9`) -> enter **`Ziggurat Encampment`** -> upgrade to Lv 30 Flasks at Servi -> exit north to **`Jungle Ruins`**.
2. **`Jungle Ruins` & `The Venom Crypts` (Lv 30–31)**:
   - Talk to **Explorer Camps** to reveal zone exits on your minimap (Gwendolyn Albright camp also gives guaranteed **Rare Gloves**; Ravaged Corpse gives a **Rare Belt**).
   - Kill **`Mighty Silverfist`** (dodge **sideways**, never backward, against his rolling slam) -> **`+2 Weapon Set Passive Skill Points`**.
   - Tag the Waypoint next to **`The Venom Crypts`**, enter `The Venom Crypts`, loot **`Corpse-snake Venom`**, and return it to **Servi** in town for an **`Artificer's Orb`** and a **PERMANENT (un-swappable) choice**:
     - **`25% increased Stun Threshold`** *(Speedrun Meta choice)*
     - `30% increased Elemental Ailment Threshold`
     - `25% increased Mana Regeneration Rate`
3. **`Infested Barrens` & `Chimeral Wetlands` (Lv 31–33)**:
   - From `Jungle Ruins`, enter **`Infested Barrens`** (Sebastian Carroway camp = guaranteed **Rare Boots**) -> **`Chimeral Wetlands`** (Ravaged Camp = guaranteed **Rare Body Armour**).
   - Tag `Temple of Chaos` Waypoint, then kill **`Xyclucian, the Chimera`** (break the stone pillar under him at 75%/50%/25% HP to stun him) -> loot **`Chimeral Inscribed Ultimatum`** -> enter **`Jiquani's Machinarium`**.
   - *(Complete **2nd Ascendancy** in `Temple of Chaos` when ready using the **Soul Core dodge-roll animation cancel** to fill all sockets with 1 core!)*
4. **`Jiquani's Machinarium` & `Jiquani's Sanctum` (Lv 33–34)**:
   - In **`Jiquani's Machinarium`**, listen for loot-filter drop audio to grab **Small Soul Cores** -> unlock the side door to kill **`Blackjaw, the Remnant`** and consume `The Flame Core` (**`+10% Fire Resistance`**) -> proceed to **`Jiquani's Sanctum`**.
   - In **`Jiquani's Sanctum`**, place **2 Medium Soul Cores** into the two corner generators (**NEVER click `Respawn at Checkpoint` while carrying a Soul Core or it drops on the ground!**) -> kill **`Zicoatl, Warden of the Core`** (stand near the **triangle vertices** to dodge his expanding triangle slam) -> loot **`Large Soul Core`** -> Waypoint back to **`Jungle Ruins`**.
5. **`The Matlan Waterways` & `The Azak Bog` (Lv 33–35)**:
   - Insert `Large Soul Core` at the `Jungle Ruins` Waypoint altar -> enter **`The Matlan Waterways`**.
   - Walk over the **pressure pads** (levers were replaced by auto-activating pads in `0.5`, and the final canal is pre-drained!).
   - Enter the side zone **`The Azak Bog`** -> activate the **Flameskin Ritual** effigies (`Ignagduk's Harvest` grants massive bonus Fire Resistance for the fight) -> kill **`Ignagduk, the Bog Witch`** -> consume `Gemrot Skull` (**`+30 Spirit`** + **`Uncut Spirit Gem Lv 10`**) -> finish `Matlan Waterways` -> Portal to Town -> talk to Alva at the bottom of the Ziggurat stairs -> enter **`The Drowned City`**.
6. **`The Drowned City`, `The Molten Vault` & `Apex of Filth` (Lv 35–37)**:
   - *(Once per league)* Enter **`The Molten Vault`**, kill **`Mektul, the Forgemaster`** within the 4-minute molten gold timer, and give `The Hammer of Kamasa` to Oswald to unlock the **Reforging Bench** (+ `Uncut Skill Gem Lv 10` & `Artificer's Orb`). *Skip on alt characters!*
   - Enter **`Apex of Filth`** -> kill **`Queen of Filth`** (stay close to her so she doesn't spam her rolling slam) -> loot **`Temple Door Idol`** -> Portal to Town -> talk to Alva to open **`Temple of Kopec`**.
7. **`Temple of Kopec`, `Utzaal`, `Aggorat` & `The Black Chambers` (Lv 37–42)**:
   - Climb **`Temple of Kopec`** (check the **far corner** of the triangle on each floor first; stay in the shade) -> kill **`Ketzuli, High Priest of the Sun`** -> enter the Time Portal to **`Utzaal` (Past)**.
   - In **`Utzaal`**, follow the paved road to kill **`Viper Napuatzi`** (bring Chaos/Poison charm + Fire res). Kill **Vaal Goliaths** (enemies with a shoulder canister) in `Utzaal` or `Aggorat` until **`Sacrificial Heart`** drops.
   - In **`Aggorat`**, follow the Town Crier's chanting to the **Sacrificial Altar** (top-right) -> loot **`Sacrificial Dagger`** & stab the **`Sacrificial Heart`** (**`+2 Weapon Set Passive Skill Points`**) -> enter **`The Black Chambers`** (top-left).
   - Kill **`Doryani, Royal Thaumaturge` / `Doryani's Triumph`** -> wait ~30s for loot -> Portal to Town -> talk to Doryani & Alva -> **Act IV (`Kingsmarch`)**.

---

### Act IV — Karui Archipelago (`Target Level: 42 -> 52` | `+4 Skill Points`, `+5% Max Mana`, `Tattoos`, `Lesson`, `Hideout`, `Verisium Anvil`)
> **Non-Linear Island Rules**: Weapon Pieces and **Matiki's Cage** are randomized across the 4 islands (`Whakapanu`, `Shrike`, `Abandoned Prison`, `Isle of Kin`) each league, and **1 Torn Map Piece** drops on each of the 4 outdoor coast zones (`Whakapanu`, `Shrike`, `Isle of Kin`, `Kedge Bay`).

1. **`Kingsmarch` Hub Setup (Lv 42)**:
   - Talk to Doryani, Alva, Tujen, **Ange** (unlocks **Shoreline Hideout**, **Currency Exchange**, and **Asynchronous Trade**), **Farrow** (starts **`The Runeseeker`** quest), and **Makoru** on the ship.
2. **Island 1 — `Whakapanu Island` & `Singing Caverns` (Lv 42–43)**:
   - Click **Petrified Pirate** on coast (**`Torn Map Piece 1/4`**).
   - *(Optional)* Kill **`The Great White One`** in Shark Pit for **`Shark Fin`** (trade to Kaimana in Ngakanu/Kingsmarch for **`Uncut Gem Lv 11`** + permanent **Kaom's Lesson** [`30% increased Global Defences`] OR **Rakiata's Lesson** [`15% Armour to Elemental / 12% Evasion to Deflect / 12% faster ES Recharge`]; *permanent choice!*).
   - In **`Singing Caverns`**, kill **`Diamora, Song of Death`** & free **Matiki** (if caged here).
3. **Island 2 — `Shrike Island` (Lv 43–44)**:
   - Click **Corpse Nest** (**`Torn Map Piece 2/4`**) -> kill **`Scourge of the Skies`**.
4. **Island 3 — `Abandoned Prison` & `Solitary Confinement` (Lv 44)**:
   - Loot **`Chapel Key`** from mobs -> open Chapel & activate **`Goddess of Justice`** (**`+30% Life Flask Recovery`** OR **`+30% Mana Flask Recovery`**; *swappable anytime*).
   - In **`Solitary Confinement`**, kill **`The Prisoner`** (fire the **Arena Ballistas** at 50%, 25%, and 10% HP to stop his regeneration phase!).
5. **Island 4 — `Isle of Kin` & `Volcanic Warrens` (Lv 45–46)**:
   - Click **Flayed Sailor** on shore (**`Torn Map Piece 3/4`**), click **Voltaxic Spire** (zone-wide Move Speed + Damage buff), and kill **`Mimok the Enslaved`** in Beast Pen (guaranteed **Tier 4 Support Gem**) + optional **`The Blind Beast`** (**`Greater Blank Rune`**).
   - In **`Volcanic Warrens`**, optional **Magma Twins** (**Kill Order Matters**: kill Lightning first for a `Ruby Ring`, or Fire first for a `Topaz Ring`) -> kill **`Krutog, Lord of Kin`**.
6. **`Eye of Hinekora`, `Halls of the Dead` & `Trial of the Ancestors` (Lv 46–48)**:
   - Talk to Matiki at the Well of Passing -> complete the 3 Tests of Mettle -> enter the hidden **Silent Hall** (behind the waterfall/checkpoint after the tests; also has a chest with `Spirit Gem Lv 12`) and click **Pay Your Respects** (**`+5% to Maximum Mana`**).
   - In **`Halls of the Dead`**, complete the 3 clover-leaf trials for **3 Permanent Tattoos** (*cannot be changed!*):
     - **`Tawhoa's Test`**: `+5 Dexterity` OR **`+5% Lightning Resistance`**
     - **`Tasalio's Test`**: `+5 Intelligence` OR **`+5% Cold Resistance`**
     - **`Ngamahu's Test`**: `+5 Strength` OR **`+5% Fire Resistance`**
   - Kill **`Yama the White`** -> loot `Silver Coin` -> enter **`Trial of the Ancestors`** -> talk to Navali for `Tattoo of Hinekora` (**`+2 Weapon Set Passive Skill Points`**).
7. **`Kedge Bay`, `Journey's End` & `Plunder's Point` (Lv 47–49)**:
   - In **`Kedge Bay`**, click **Dead Man's Chest** (**`Torn Map Piece 4/4`**) -> enter **`Journey's End`**.
   - Summon Tujen -> kill **`Captain Hartlin`** (`Verisium Ingots`) -> get `Verisium Spikes` from Dannig in town -> return to Freya's cage, break the Karui Totems, and kill **`Omniphobia, Fear Manifest`** -> talk to Tujen in town (**`+2 Weapon Set Passive Skill Points`** + `Uncut Skill Gem Lv 13`).
   - **Mandatory `Plunder's Point` (`Verisium Anvil` Unlock)**: Hand all **4 Torn Map Pieces** to Makoru -> sail to **`Plunder's Point`** -> complete Dannig's Expedition -> enter **`Deserted Post`** -> summon **Farrow** to unlock the **Verisium Anvil (Runeforging)** for your account/hideout!
8. **`Arastas`, `The Excavation`, `Ngakanu` & `Heart of the Tribe` (Lv 49–52)**:
   - In **`Arastas`**, break Lorandis' ambush barrier -> ring both **Golden Bells** (**Morning Bell = `3x Regal Orb`**, **Evening Bell = `3x Exalted Orb`**) -> kill **`Torvian, Hand of the Saviour`** (bait his Rock Toss into the elevated priests to break his damage reduction).
   - In **`The Excavation`**, kill **`Benedictus, First Herald of Utopia`** -> sail to **`Ngakanu`** -> **`Heart of the Tribe`** -> kill **`Tavakai, the Chieftain`** (3 phases) -> return to Kingsmarch and talk to The Hooded One to unlock **The Interludes**.

---

### Interludes 5.1–5.3 — Optimal Order: `5.3 (Mount Kriar) -> 5.1 (Ogham) -> 5.2 (Vastiri)` (`Target Level: 52 -> 59`)
> **Why `5.3 -> 5.1 -> 5.2` is Optimal**: All 3 Interludes can be run in **any order**, and entering an Interlude immediately applies the next Resistance Penalty bracket. Running **`5.3 (Mount Kriar)` first** gives you **`+40 Spirit`** (`Lythara` in Kriar Village) and a **Free Unique Item** (`Elder Madox` in Kriar Peaks) right at Level 52!

1. **Interlude 5.3 — `Doryani's Contingency` (`Mount Kriar` — `The Glade`, Lv 52–55)**:
   - **`Ashen Forest`**: Click the **Ancient Monument** (`Uncut Skill Gem Lv 14`) -> enter **`Kriar Village`**.
   - **`Kriar Village`**: Follow the **2 roving Azmeri Wisps** down the linear path -> kill **`Lythara, the Wayward Spear`** quickly before wisps stack on her -> consume `Gemcrust Skull` (**`+40 to Maximum Spirit`** + `Uncut Spirit Gem Lv 14`).
   - **`Glacial Tarn` & `Howling Caves`**: Hug the wall to enter **`Howling Caves`** -> kill **`The Abominable Yeti`** (`Icy Tusks` -> deliver to Hilda in town for **`+2 Weapon Set Passive Skill Points`**) -> return to `Glacial Tarn` and kill **`Rakkar, the Frozen Talon`** -> enter **`Kriar Peaks`**.
   - **`Kriar Peaks`, `Etched Ravine` & `The Cuachic Vault`**: At `10–11 o'clock` in `Kriar Peaks` (look for blue spirit owls), talk to **`Elder Madox`** to claim **1 Free Unique Item**! Continue through `Etched Ravine` (kill **`Stormgore, the Guardian`**) into **`The Cuachic Vault`** -> kill **`Zelina, Blood Priestess` & `Zolin, Blood Priest`** -> summon Doryani.
2. **Interlude 5.1 — `The Curse of Holten` (`Ogham` — `The Refuge`, Lv 55–56)**:
   - **`Scorched Farmlands` & `Stones of Serle`**: Kill **`Isolde & Heldra`** -> enter `Stones of Serle`, activate all **6 Runed Megaliths**, and kill **`Siora, Blade of the Mists`** to lift the Darkness barrier -> enter **`The Blackwood`** (click **Omen Altars** for free crafting Omens) -> enter **`Holten`**.
   - **`Holten`, `Wolvenhold` & `Holten Estate`**: Buy **Greater Runes** (~2,000 Gold each) from **`Soul of the Ferryman`** on the Holten docks -> enter **`Wolvenhold`** and kill **`Oswin, the Dread Warden`** (`Warden's Ledger` = **`+2 Weapon Set Passive Skill Points`** + guaranteed Unique & Vaal Orb) -> enter **`Holten Estate`** and kill **`Thane Wulfric & Lady Elswyth`**.
3. **Interlude 5.2 — `The Stolen Barya` (`Vastiri` — `The Khari Bazaar`, Lv 56–58)**:
   - **`The Khari Crossing`**:
     - Head north-east to the **Molten Shrine (`Skullmaw Stairway`)** and consume **`Molten One's Gift`** (**`+5% to Maximum Life`**).
     - Head south-east to kill **`Akthi, the Final Sting` & `Anundr, the Sandworm`** -> talk to Risu in town (**`+2 Weapon Set Passive Skill Points`**).
   - **`Pools of Khatal` & `Sel Khari Sanctuary`**: Trade `Yoon's Barya` and `Rangeen's Barya` at the **Two Wishes** altars for **2 Rare Jewellery pieces** (Ring / Amulet / Jewel) -> kill **`Elzarah, the Cobra Lord`**.
   - **`The Galai Gates`, `Qimah` & `Qimah Reservoir`**: Kill **`Vornas, the Fell Flame`** -> in **`Qimah`**, click **`Orbala's Pillar` (Seven Pillars)** to choose **1 of 7 swappable Sekhema Boons**:
     - `Orbala's Boon`: **`3% increased Movement Speed`**
     - `Tabana's Boon`: **`+5% to all Elemental Resistances`**
     - `Halani's Boon`: **`12% increased Cooldown Recovery Rate`**
     - `Ahkeli's Boon`: **`15% increased Global Defences`**
     - `Galai's Boon`: **`20% increased Presence Area of Effect`**
     - `Kochai's Boon`: **`+5 to all Attributes`**
     - `Alima's Disgrace`: **`5% increased Experience Gain`** (with negative inversion of the other 6 boons)
   - Enter **`Qimah Reservoir`** -> kill **`Azmadi, the Faridun Prince`** -> activate Grand Barya.
4. **Endgame Unlock (`Kingsmarch` -> `Oriath` / `The Ziggurat Refuge`, Lv 58–60)**:
   - Return to **`Kingsmarch` (Act 4)** and talk to **The Hooded One** for your final **`+2 Weapon Set Passive Skill Points`** (bringing your campaign total to **all `24` Weapon Set Skill Points** and **`+100` Base Spirit**!).
   - Travel to **`Oriath` / `The Ziggurat Refuge`**, speak to Farrow, The Hooded One, and Doryani, and open your first **Waystone Map**.

---

## 4. Complete Permanent Campaign Rewards & League Bonus Cheat Sheet

### 4.1 All Permanent Character Stat & Bench Rewards (`Acts I–IV + Interludes`)

| Act | Zone | Boss / Object / NPC | Permanent Reward | Swappable? |
| :--- | :--- | :--- | :--- | :--- |
| **Act 1** | `Clearfell` | `Beira of the Rotten Pack` | **`+10% to Cold Resistance`** | Permanent |
| **Act 1** | `The Hunting Grounds` | `The Crowbell` | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Act 1** | `Freythorn` | `The King in the Mists` | **`+30 to Maximum Spirit`** + `Uncut Spirit Gem Lv 4` | Permanent |
| **Act 1** | `Ogham Farmlands` | `Una's Lute` (deliver to Una) | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Act 1** | `Ogham Village` | `Smithing Tools` (deliver to Renly) | Unlocks **Salvage Bench** *(1st char per league)* | Account |
| **Act 1** | `Ogham Manor` (Floor 1) | `Candlemass, the Living Rite` | **`+20 to Maximum Life`** | Permanent |
| **Act 2** | `Mastodon Badlands` | `Lightless Passage` -> `Well of Souls` | Unlocks **Abyssal Desecration Crafting** *(1st char)* | Account |
| **Act 2** | `Keth` | `Kabala, Constrictor Queen` | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Act 2** | `Valley of the Titans` | `Relic Altar` (`Sun` + `Kabala` Relics) | **`+1 Charm Slot`** + `30% Charm Charges` OR `30% Duration` | **Yes** (at Altar) |
| **Act 2** | `Deshar` | `Final Letter` (`Fallen Dekhara` -> Shambrin) | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Act 2** | `The Spires of Deshar` | `Sisters of Garukhan` Shrine | **`+10% to Lightning Resistance`** | Permanent |
| **Act 3** | `Jungle Ruins` | `Mighty Silverfist` | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Act 3** | `The Venom Crypts` | `Corpse-snake Venom` (-> Servi) | **`25% Stun Threshold`** OR `30% Ailment Threshold` OR `25% Mana Regen` | **No (Permanent!)** |
| **Act 3** | `Jiquani's Machinarium` | `Blackjaw, the Remnant` (`Small Soul Core`) | **`+10% to Fire Resistance`** | Permanent |
| **Act 3** | `The Azak Bog` | `Ignagduk, the Bog Witch` | **`+30 to Maximum Spirit`** + `Uncut Spirit Gem Lv 10` | Permanent |
| **Act 3** | `The Molten Vault` | `Mektul, the Forgemaster` (-> Oswald) | Unlocks **Reforging Bench** *(1st char per league)* | Account |
| **Act 3** | `Utzaal` / `Aggorat` | `Sacrificial Heart` + `Sacrificial Dagger` | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Act 4** | `Kingsmarch` | `Ange` -> `Shoreline Hideout` | Unlocks **Hideout**, **Currency Exchange**, **Async Trade** | Account |
| **Act 4** | `Whakapanu Island` | `Great White One` (`Shark Fin` -> Kaimana) | **`Kaom's Lesson`** (`30% Defences`) OR **`Rakiata's Lesson`** (`Elem Armour/Deflect/ES`) | **No (Permanent!)** |
| **Act 4** | `Abandoned Prison` | `Goddess of Justice` (`Chapel Key`) | **`30% Life Flask Recovery`** OR **`30% Mana Flask Recovery`** | **Yes** (at Statue) |
| **Act 4** | `Eye of Hinekora` | `Silent Hall` (`Pay Your Respects`) | **`+5% to Maximum Mana`** | Permanent |
| **Act 4** | `Halls of the Dead` | `Tawhoa's` / `Tasalio's` / `Ngamahu's Test` | **3 Tattoos**: `+5% Light/Cold/Fire Res` OR `+5 Dex/Int/Str` | **No (Permanent!)** |
| **Act 4** | `Trial of the Ancestors` | `Yama the White` -> `Navali` | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Act 4** | `Journey's End` | `Captain Hartlin` -> `Omniphobia` (-> Tujen) | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Act 4** | `Plunder's Point` | `4 Torn Map Pieces` -> `Deserted Post` (Farrow) | Unlocks **Verisium Anvil (Runeforging)** *(1st char)* | Account |
| **Int 5.3** | `Kriar Village` | `Lythara, the Wayward Spear` | **`+40 to Maximum Spirit`** + `Uncut Spirit Gem Lv 14` | Permanent |
| **Int 5.3** | `Howling Caves` | `The Abominable Yeti` (`Icy Tusks` -> Hilda) | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Int 5.3** | `Kriar Peaks` | `Elder Madox` (`10–11 o'clock`) | **1 Free Unique Item** (choice) | One-time |
| **Int 5.1** | `Wolvenhold` | `Oswin, the Dread Warden` (`Warden's Ledger`) | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Int 5.2** | `The Khari Crossing` | `Skullmaw Stairway` (`Molten One's Gift`) | **`+5% to Maximum Life`** | Permanent |
| **Int 5.2** | `The Khari Crossing` | `Akthi & Anundr` (-> Risu) | **`+2 Weapon Set Passive Skill Points`** | Permanent |
| **Int 5.2** | `Qimah` | `Orbala's Pillar` (`Seven Pillars`) | **1 of 7 Sekhema Boons** (`3% MS`, `+5% All Res`, `12% CDR`, etc.) | **Yes** (at Pillar) |
| **Final** | `Kingsmarch` | `The Hooded One` (after all 3 Interludes) | **`+2 Weapon Set Passive Skill Points`** (**Total: `24`**) | Permanent |

### 4.2 Guaranteed Campaign League Mechanic Bonus Rewards (`Maxroll 0.5.4+ Cheat Sheet`)

| Act | Zone | Guaranteed First-Clear Bonus Reward |
| :--- | :--- | :--- |
| **Act 1** | `The Grelwood` / `The Grim Tangle` / `Tomb of the Consort` | `Lesser Ward Rune` / `Uncut Skill Gem (Lv 3)` / `Artificer's Orb` |
| **Act 1** | `Mausoleum of the Praetor` / `The Hunting Grounds` / `Freythorn` | **`Regal Orb`** / **`Exalted Orb`** / `Uncut Support Gem (Lv 1)` |
| **Act 1** | `Ogham Village` / `The Manor Ramparts` / `Ogham Manor` | `Runic Alloy` / `Uncut Skill Gem (Lv 5)` / **`Orb of Alchemy`** |
| **Act 2** | `Vastiri Outskirts` / `Mawdun Mine` / `The Halani Gates` | `Uncut Spirit Gem (Lv 5)` / **`Exalted Orb`** / **`Gemcutter's Prism`** |
| **Act 2** | `Mastodon Badlands` / `The Titan Grotto` | **`Lesser Jeweller's Orb`** / `Uncut Support Gem (Lv 2)` |
| **Act 3** | `Jungle Ruins` / `The Venom Crypts` / `Jiquani's Machinarium` | `Uncut Support Gem (Lv 3)` / `Uncut Skill Gem (Lv 9)` / **`Artificer's Orb`** |
| **Act 3** | `Matlan Waterways` / `The Drowned City` / `Temple of Kopec` / `Aggorat` | `Uncut Spirit Gem (Lv 10)` / **`Medved's Crest of the Circle`** / `Spirit Gem (Lv 11)` / `Skill Gem (Lv 11)` |
| **Act 4** | `Isle of Kin` / `Kedge Bay` / `Eye of Hinekora` / `Ngakanu` | **`Gemcutter's Prism`** / `Uncut Support Gem (Lv 4)` / **`Chaos Orb`** / **`Greater Jeweller's Orb`** |
