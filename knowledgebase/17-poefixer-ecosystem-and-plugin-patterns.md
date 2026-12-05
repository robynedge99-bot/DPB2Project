# POEFixer Ecosystem & Open-Source Plugin Patterns (`PoE2 0.5.4 / 0.5.5f`)

> [!IMPORTANT]
> **Quarantined External Reference — Read Before Using:**
> This document records static reverse-engineering findings on `8ead9d8908a17ef2-PoeFixer.zip` (`Fixer.exe`), `POEFixer/FixerWiki`, and the 23 open-source C++ plugins in `POEFixer/PluginCatalog` (`catalog.json`, generated `2026-11-25T13:03:37Z`).
> - **Never co-run `Fixer.exe` alongside `DreamPoeBot.exe` / Path of Exile 2** (high anti-cheat & hook conflict risk).
> - **Port algorithms, PoE2 metadata paths, UI control names, and scoring tables into `ForbiddenRitesSuite` C# extensions**, rather than running `Fixer.exe`.

---

## 1. Binary Teardown: `8ead9d8908a17ef2-PoeFixer.zip` (`Fixer.exe`)

| Property | Observed Value |
| :--- | :--- |
| **Archive Path** | `%USERPROFILE%\Downloads\8ead9d8908a17ef2-PoeFixer.zip` |
| **Archive SHA-256** | `9A2622576A3BF34C9CE6D4FD76405684569E9F7A56B4A1C4A15163F68CFC6332` |
| **Payload** | `Fixer.exe` (`23,614,492` bytes) |
| **Payload SHA-256** | `755CE37F303108E4B7C82D9A486D86B7A1EAC0350B38E59636B994D9AD3F05DB` |
| **Format / Arch** | PE32+ (`x86_64`), native C++ (`CLR RVA = 0x0`, `MSVCP140.dll` / `VCRUNTIME140.dll`) |
| **Code Signing** | Unsigned (`IMAGE_DIRECTORY_ENTRY_SECURITY` absent; REA `ev_d4ab4552134c659ec68ded6f625a10cd38ad59473c98767c8ed8510c066f8668`) |
| **Packer / Protector** | **Oreans Themida** (`.themida` `25.6 MB` virtual section, `.boot` `16.59 MB` raw/virtual section, overall entropy `7.9523` — REA `ev_22e25127fa0e7ddf6e30f13b70d2ec6c387c0eb4fd99827ab195671832a26461`) |
| **Manifest** | `requestedExecutionLevel level="requireAdministrator"` |
| **Stub Imports (`40` DLLs)** | `d3d11.dll`, `d2d1.dll`, `DWrite.dll`, `D3DCOMPILER_47.dll` (ImGui `1.93.0` DX11 overlay), `WINHTTP.dll`, `WININET.dll`, `WS2_32.dll`, `CRYPT32.dll`, `bcrypt.dll`, `XINPUT1_4.dll` (imphash `e04eb7cf8a6e654da54534400d5e2027`, REA `ev_4739ffd87d00b6f1a146a1c7c82d9a486d86b7a1eac0350b38e59636b994d9ad3f05db`) |
| **Ghidra Overview** | `14` segments, `24` stub procedures, `84` stub strings (REA `ev_d2414cd18f062f072fa29de89d2091c0d9ac2451f5c38c826bf0923b739b64b5`). Real logic and PoE2 offsets are encrypted inside `.boot` / `.themida`. |

---

## 2. `POEFixer/FixerWiki` Architecture & Trade Patterns

From `POEFixer/FixerWiki.wiki` (`wiki_en.md`, `Trade-Bridge.md`, `Trade-Cookies.md`, `PoE2_ClientString_Tags.md`, `Plugin-Development-Guide.md`):

- **Trade Bridge (Browser Extension Pattern):** Unpacked Chrome/Edge/Firefox extension communicating over local port `47362` so live searches use the user's authenticated browser session (avoiding TLS/JA3 mismatches and surfacing a `Cloudflare` status notification when a pinned tab hits a Turnstile/bot check).
- **Group `POESESSID` Isolation:** Up to `10` search groups can each hold a separate `POESESSID` (`19` concurrent searches per IP/session), while purchases use the main account session.
- **Hideout Instance Refresh:** On sign-in and hourly while idle in hideout, moves into a fresh hideout instance (up to `10` tries) until landing on a game server closer to the login gateway.
- **Currency Exchange Scheduling & Gold Floor:** Supports time-windowed (`When`) Flip/Buy/Sell rules with a hard `gold_reserve + 50,000` minimum gold floor.
- **PoE2 Client String Tags (`PoE2_ClientString_Tags.md`):** Complete dictionary of `clientstrings.json` / `clientstrings2.json` tags (`<white>`, `<red>`, `<green>`, `<yellow>`, `<grey>`, `<aqua>`, `<dodgerblue>`, `<atlaswhite>`, `<kalguurlightgrey>`, `<goldvalue>`, `<questitem>`, `<currencyitem>`, `<corrupted>`, `<enchanted>`, `<rgb(r,g,b)>`, `<itemvisual:Id>`, `[Key|Display Text]`).

---

## 3. Combat, ThreatSense, Movement & Stuck Recovery

### A. Ground Effects (`POEFixer/GroundEffects`)
- PoE2 `VisibleServerGroundEffect` entities (`EntityType::Renderable`, path containing `"ground_effect"` or `"groundeffect"`) all share one metadata path.
- Variant discrimination requires reading the `GroundEffect` component (`TypeId`, `EndEffect`, `BuffVisual1`, `BuffVisual2`, `AoFile`, `Radius`).
- **Radius resolution:** `GroundEffect.Radius` -> fallback `max(|Render.ModelBoundsX|, |Render.ModelBoundsY|)` -> fallback `40.0f`, clamped to `[4.0f, 500.0f]`.
- **Default hostile rules:** `"ShockedGround"`, `"ChilledGround"`, `"IgnitedGround"`, `"CausticCloud"`. (Explosions/volatiles are *not* exposed via `GroundEffect`).

### B. Amanamu Void Immunity (`POEFixer/AmanamuVoidAlert`)
- **Monster Mod:** `MonsterAbyssLightlessFaction1` (`Metadata/Monsters/MonsterMods/LeagueAbyss/LightlessWells`, `Hash32 = 0xBFDA2A36u`).
- **Buffs:** `"abyss_lightless_well"` (identifies Lightless Well monster) and `"abyss_lightless_well_immune"` (monster is **immune** while standing inside its void cloud).

### C. Target Filtering, Aim & Trajectory (`POEFixer/AutoMyAim`, `POEFixer/WhereAreYouGoing`)
- **Hostile filter:** Skip `CurrentHP <= 0`, `MonsterFriendly`, `PinnacleBossHidden`, `EntityState::Useless`, `Metadata/Monsters/MonsterMods/`, and buffs `"hidden_monster"`, `"frozen_in_time"`.
- **Monster destination prediction:** Read `ActorAction` (`0x80` = moving, `0x400` = using ability) and `Pathfinding` route (`0 < x,y < 65535`, cell distance `[2.0, 250.0]`); skill target overrides walking route.

### D. 7-Step Stuck Recovery & PoE2 Interactable/UI Quirks (`POEFixer/FollowBot`)
- **Dual Stuck Detector:** Displacement `< 1.5f` cells over `1200ms` **OR** projected progress along local path tangent `< 2.0f` cells over `2500ms`.
- **7-Step Recovery Ladder (resets after `4000ms` good progress):**
  1. `RepathBlock`: temporarily block `pos + dir * 3` (`radius = 2`, `20s`) and replan.
  2. `SideStep`: `Perp(dir) * 6f` alternating `±` (`450ms`).
  3. `Door`: click closed `TriggerableBlockage` within `12f` and `<= 6f` of path (`400ms`).
  4. `Backtrack`: 10s position history `>= 8f` away with LoS (`1500ms`).
  5. `Dodge`: dodge/sprint along path, verifying `Actor.AnimationId` changed within `400ms`.
  6. `EscapeProbe`: test 8 directions at radii `{10, 20, 30}` with LoS, pick max `(baseGoalDist - newDist - 0.05*r)` (`2000ms`).
  7. `GiveUp`: cooldown (`3000ms`).
- **`MultiplexPortal` `StateMachine` `"portal"` state (index `1`):** `0 = Uninitialised`, `1 = Player`, `2 = Town`, `3 = Map Device`, `4 = Map Return`, `5 = Camp Teleport`, `6 = Return To Parent Area`, `7 = Return To Child Area`.
- **Death Screen UI Control Names:** Root `"death_screen"`; buttons `"respawn_at_checkpoint_button"`, `"revive_at_checkpoint_button"`, `"respawn_button"`, `"spectate_button"`.
- **Guild Stash Skin Quirk:** `"Metadata/MiscellaneousObjects/Stash"` also prefixes guild stash skins — always check `"GuildStash"` in the entity name/path.

### E. Skill DPS, Buffs, Belt Swap & Loot Categories (`SkillDPS`, `BuffOverlay`, `BeltToggleOnBuff`, `PickMyLoot`, `ExamplePlugin`)
- **Skill DPS (`SkillDPS`):** Per-skill `Stats.dat` runtime keys (`SetIndex == 0`): `691` (`aps * 100`), `692` (`dps * 100`), `694` (`baseCastMs`), `695` (`cps * 100`), `1982` (`avgHit * 100`), `1983` (`avgUse * 100`), `2079` (`showAvg`).
- **Animation & Buff Fingerprinting (`ExamplePlugin`):** Non-action `Actor.AnimationId` denylist `{0x0: Idle, 0x4: Run, 0x5: TakeHit, 0x6: Death}`.
- **Walker / Stolen-Mod Buffs (`BeltToggleOnBuff`):** `"Shroud Walker"`, `"Shade Walker"` (`monstershroudwalker`, `monstershadewalker`) and numbered player buff `"stolen_mods_buff_<N>"`.
- **Legacy `_79` Buff Suffix Guard (`BuffOverlay`):** Strip trailing `"_79"` or `"_<digits>"` carefully when matching buff IDs.
- **Unique Price-Aliasing Guard (`PickMyLoot`):** Reject non-stackable / unique categories when pricing ground items by base name so rare rings/belts never price-alias to expensive uniques.

---

## 4. Trial of the Sekhemas (`POEFixer/SekhemaHelper`)

- **Room Scoring Base & Profiles (`WeightProfiles.h`, `PathFinder.cpp`):**
  - `kRoomScoreBase = 1000000.0` (must be subtracted per room in pathfinding so longer branches don't win by `1e6` per hop).
  - **Default Room Weights:** `Escape = +100`, `Chalice = 0`, `Ritual = 0`, `Boss = 0`, `Hourglass = -200`, `Gauntlet = -1000`.
  - **Default Reward Weights:** `Honour Galai = 300`, `Boon = 200`, `Gold Key = 200`, `Golden Cache = 120`, `Large Fountain = 100`, `Silver Key = 100`, `Silver Cache = 60`, `Fountain = 50`, `Honour = 50`, `Bronze Key = 50`, `Bronze Cache = 30`, `Merchant = 20`, `Pledge to Kochai = 20`, `Random = 20`, `Curse = -200`.
  - **Severe Afflictions (`-4000`):** `Glass Shard`, `Ghastly Scythe`, `Veiled Sight`, `Myriad Aspersions`, `Deceptive Mirror`, `Purple Smoke`, `Red Smoke`, `Black Smoke`.
  - **Build-Aware Scaling (`WeightCalculator.cpp`):** Dynamically scales `Sharpened Arrowhead`, `Iron Manacles`, `Shattered Shield`, and `Corrosive Concoction` against player `Armour` (`235`), `MaximumLife` (`239`), `MaximumEnergyShield` (`241`), and `EvasionRating` (`276`); sets `Worn Sandals = 0` when `QueenOfTheForest` (`9491`) is allocated. Applies `-300` to `Merchant` when `sacredWater < 120` and `-300` to `Honour` when `honourPct > 75%`.
- **Door `StateMachine` Indices (`EntityScanner.cpp`):**
  - `Sanctum/Objects/SanctumRoomSelectorDoor` (`stateIdx = 0`)
  - `Sanctum/Objects/SanctumLogicDoor` (`stateIdx = 1`)
  - `Sanctum/Objects/FloorTransitionDoor` (`stateIdx = 1`)
  - `KethAscendancy/Objects/KethDoor` (`stateIdx = 0`)
  - `Objects/SanctumAirlockBlocker` (`stateIdx = 0`)
- **Floor Bosses & `Burden of Leadership`:**
  - F1: `SaltGolemBoss`, F2: `Sentinel(Mace|Unarmed)Boss`, F3: `Shakari` (excluding `ShakariMinion`/`ShakariDuo`), F4: `SilentSpiresApparition` (`kBossAbsenceMs = 5000` for blink/phase despawns).
  - `WorldArea` ID `Sanctum_N*` preserves the floor number `1..4` even when rooms are hidden by *The Burden of Leadership*.
- **Escape Crystal TSP:** Coarse `3x3` walkable downsample, seal closed doors, 8-dir Dijkstra + exact Held-Karp TSP (`n <= 12`) ending at the farthest closed `Completion` door.
- **UI Paths:** Trial panel `TopRoot -> [1, 84]`; room matrix `panel -> [0, 0, 1] -> child[layer] -> child[room]`; Resource HUD `InventoryRoot.ParentAddress.child[13]` (`[0,1]` Water, `[1,1]` Bronze, `[2,1]` Silver, `[3,1]` Gold, `[5,1]` Honour).

---

## 5. Tablets, Waystones, Reforging & Stash (`TabletReforge`, `TabletHelper`, `WaystoneHelper`, `QuickStash`)

- **Precursor Tablets (`TabletHelper`, `TabletReforge`):**
  - **Uses-Left Calculation:** Sum `RoundValue(m.Value0)` across **`ImplicitMods` ONLY** where `m.Name` or `m.Id` contains `"toweradd"` (`0 < v < 1000`). Explicit `"TowerAdditional..."` mods also contain `"toweradd"`, so filtering to `ImplicitMods` is critical.
  - **8 Stash Categories (left-to-right order):** `Irradiated, Ritual, Expedition, Delirium, Breach, Abyss, Temple, Overseer`.
  - **12×8 Tablet Stash Grid Gotcha:** PoE2 creates square UI controls for all `96` empty cells—only treat a cell as occupied if it has a child named `"tablet_use_label"` with numeric text. Distinguish the Fragment tab's `"Tablets"` subtab from user-named `"Tablets"` stash tabs by requiring a `"Fragments"` subtab sibling.
  - **Reforging Bench (`TabletReforgeController.h`):** PoE2 reuses freed item entity memory addresses for reforged outputs; exclude reforged outputs by `ModsSignature` rather than entity address. Wait `kForgeResultReadyPauseMs = 1415` ms after clicking Reforge.
  - **Sanctified Check:** Inspect hover tooltip (or `Ctrl+C` clipboard) since host memory lacks a `Sanctified` flag on tablets in `0.5.x`.
- **Waystones (`WaystoneHelper`):**
  - `data/waystone_data.json` maps **108 map mod IDs** across **32 affix families** (`14` Prefix, `18` Suffix) and **5 aggregated map stats** (`8206` Rarity, `8207` Pack Size, `8208` Magic/Rare Packs, `8209` Monster Potency, `8210` Waystone Drop Chance).
  - Includes `StatKeyCalibrator` to auto-recover shifted `Stats.dat` row keys after `3` observations.
- **Game `"Highlight Items"` Search State (`QuickStash`):**
  - PoE2 `0.5.5` stash-item UI element offsets: `0x4E0` (`itemEntity`), `0x624` (`matchState`: `2` = matched/outlined, `1` = not matched, `0` = pending), `0x710` (`searchText`). Requires `400ms` query settle + `300ms` unchanged signature.

---

## 6. Ritual, Runeshape, Atlas & `0.5.5f` Zone Tracking (`RitualHelper`, `NinjaPricer`, `ForetoldRewards`, `FarmCounter`)

- **Ritual Favours (`RitualHelper`):**
  - Locale-independent UI control names: `"tribute_button"` (bottom Offer/Defer button) and `"layby_pay_button"` (defer hourglass toggle), plus `GameString("RitualRewardWindowPrepayButton")`. Skip unrevealed `"Metadata/Items/MicrotransactionCurrency/HiddenItem"`.
  - **Server-Refresh Race Guard:** Snapshot `(slotX, slotY, path, name, stack, unique, rect)` before clicking, sleep full `60ms` on scans, and re-verify `bottom == DeferItem` within `250ms` before every click so a server refresh never buys instead of deferring.
- **Runeshape / `Expedition2Encounter` (`NinjaPricer`):**
  - Full `34`-entry `Expedition2Runes` table (`0..22` regular, `23..32` rare/purple `Sky, Earth, Life, Bond, Ward, Soul, Death, Oath, Time, Power`, `33` `Bait`).
  - `0.5.4` **Propagating Rune Carryover:** `propagatingSlots`, `propagatingRunes`, `propagatingHasRare`.
- **Rite of the Nameless (`ForetoldRewards`, `0.5.5f`):**
  - Exact offline 4-word WELL512 PRNG (`CalcWell`), `67` `RitualAtlasLineMods` rows, `v57` stat keys (`26381` = `map_ritual_rite_additional_maps`, `26382` = `map_ritual_rite_additional_modifier_chance_%`, `25954` = unique gate).
  - **Base Chaos <-> Exalted Swap Bug:** `RitualRiteContainsChaosOrbs2/4/8` actually drop Exalted Orbs and vice versa (Greater/Perfect are not swapped).
- **`0.5.5f` Zone Catalog, Atziri Beacons & Loot Diff (`FarmCounter`):**
  - `ZoneCatalog.generated.h` (`448` zones): pass-through subzones (`Delirium_HungerBoss`, `Abyss_Depths1..3`, `Abyss_Boss1..2`), `IncursionTemple`, `ChayulaLeague*`, `MapUberBoss_*`, and `MapHideout*_Claimable` (`isHideout = false`).
  - **Atziri Beacons:** Scraped from UI text prefixed with `"<<" + "incursion_temple_tokens>>"` (`N/60`) via amortized BFS (fixed child indices broke in `0.5.4b`).
  - **Backpack Lazy-Load Guard:** Wait `1500ms` after entering a new map and require `2` consecutive identical `1s` snapshots before locking inventory baselines.
  - **Gold Profit:** Sum positive deltas only while `InMap` so hideout vendor spending never subtracts from map profit.

---

## 7. Client Memory, `.datc64` / `.psg` & Signatures (`BuildPlanner`, `GetBackMyZoom`, `Radar`, `GGPKExplorer`)

- **`GetBackMyZoom` Byte Signatures:**
  - `InfiniteZoom`: `"F3 0F 5F C8 F3 0F 5D 0D ?? ?? ?? ?? F3 0F 11 8E"` (`+4`, `8x 0x90`)
  - `NoAtlasFog`: `"F3 0F 59 51 ?? F3 0F 58 C1"` (`+0`, `5x 0x90`)
  - `RevealMap`: `"FF 50 28 66 41 C7 47 ?? 00 00 41 C6 47 ??"` (`+8`, `2x 0x90`)
  - `PlayerLightRadius`: `"F3 44 0F 58 C6 F3 44 0F 59 3D"` (RIP-relative float at `+5`)
- **`Radar` Walkable Grid & Projection:** 4-bit nibble-packed walkable grid (`byteIdx = gy * (w/2) + (gx/2)`, even = `& 0x0F`, odd = `>> 4`); pass relative height `(entityZ - playerZ)` into `GridToLargeMap`.
- **`BuildPlanner` (`PoE2 0.5.5`):** `Inventories.dat` rows (`Flask1=11`, `cellX 2..4, cellY=0` = Charm1..3; ignore hidden `cellY=1` locked charm row; `SkillSlots1=62`, `AscendancySkills1=95`, `Ring3=101`).
- **`GGPKExplorer`:** `.datc64` 8-byte `0xBBBBBBBBBBBBBBBB` boundary marker, `NULL_MARKER_32 = 0xFEFEFEFE`, `NULL_MARKER_64 = 0xFEFEFEFEFEFEFEFE`; `.psg` `ORBIT_RADII[10] = {0, 82, 162, 335, 493, 662, 846, 251, 1020, 1200}`.
