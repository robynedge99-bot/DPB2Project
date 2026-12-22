# DPB2 & Path of Exile 2: External Tools, Repositories & Ecosystem Reference

> **Quick Reference Guide**: Architecture, public repositories, commercial plugins, memory discovery tools, sandboxing platforms, and operational guidelines for **Path of Exile 2 (PoE2)** and **DreamPoeBot2 (DPB2)**.  
> **Companion Master Report**: `reports/04-dpb2-poe2-external-ecosystem-and-tools.md`

---

## 1. Scope Boundaries: PoE2 vs. PoE1 Segregation

Path of Exile 2 features an overhauled 64-bit engine, Faustus Currency Exchange, dedicated gem socket panels (`'G'`), checkpoint travel, and waystones. Legacy PoE1 tools fail on PoE2 due to incompatible memory layouts, differing runtimes, and removed mechanics.

### Explicitly Excluded (PoE1 Only) Tools
- **`Seronecore`** (`https://seronecore.com`): Strictly PoE1; official site explicitly disclaims PoE2 support.
- **`0hara.tools`** (`0hara`): TrapBot, SimulacrumBot, and trade tools built strictly for DPB1 on PoE1.
- **`The Thief`** (`poenjoyer`): Built exclusively for Heist contracts/blueprints; Heist does not exist in PoE2.
- **`ExileFriend`** (`pallala.`): Built for Timeless Domain 5-way resets and PoE1 party links.
- **`ExileApi` (Standard)**: In-process PoE1 memory overlay; incompatible with PoE2 `InGameState`.

---

## 2. DPB2 Architecture & Extension Engineering Cheatsheet

### 2.1 Target Runtimes & Toolchain
- **Host Process**: `DreamPoeBot.exe` (.NET 8.0 x64 AppHost; Raw disk SHA-256: `09ceeebeca5dcb6c5eb8be53545883231586060c1495d2ddc9761f146b8aeafa`; Unpacked CoreCLR PE payload SHA-256: `70623f49dc96e6fc94b457ef4ef17545a65921d089d8b5b97cd7cf64c0932eb8` per `INVESTIGATION_LEDGER.md`).
- **Extension SDK**: Microsoft `.NET 10 SDK` targeting `net10.0-windows` with `<PlatformTarget>x64</PlatformTarget>`.
- **Runtime Compiler**: Microsoft Roslyn C# compiler (`4.12.0`) embedded in `DreamPoeBot.dll` compiles plugins without Visual Studio.
- **Native Bridge**: `SoftMagic.dll` (OLLVM-obfuscated; Raw disk SHA-256: `67642d10ebd7213c809c002e392618457114cf40869ca60946447f493edff1ec`; Unpacked/native memory base payload SHA-256: `848c0aa3fb658aa9407f95197e29a84ff542d401007f4ca76a518d5410fc0fc9` per `INVESTIGATION_LEDGER.md`), dynamic PEB resolution of `ntdll!NtReadVirtualMemory`, `'SMB2'` Named Pipe, and 40-byte seqlock shared-memory block (`'DLS2'`, `0x32534c44`) at `[base + 0x6c0]`.
- **3D Navigation**: `RecastManaged.dll` (mixed-mode C++/CLI) wrapping native Recast & Detour.

### 2.2 Canonical `.csproj` Configuration
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <PlatformTarget>x64</PlatformTarget>
    <UseWPF>true</UseWPF>
    <Nullable>disable</Nullable>
    <ImplicitUsings>disable</ImplicitUsings>
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
    <OutputPath>..\..\Plugins\MyExtension\</OutputPath>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="DreamPoeBot">
      <HintPath>..\..\DreamPoeBot.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="log4net">
      <HintPath>..\..\log4net.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="Newtonsoft.Json">
      <HintPath>..\..\Newtonsoft.Json.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
```
*Rule*: Always set `<Private>false</Private>` on DPB2 host references. Deploy to `Plugins/<Name>/<Name>.dll`.

### 2.3 ProcessHookManager Lease Protocol
```csharp
// Guard: Ensure player is in game, alive, and session is uncontested
if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead) return;
if (LokiPoe.ProcessHookManager.IsEnabled) return;

bool ownsInput = false;
try
{
    ownsInput = true;
    LokiPoe.ProcessHookManager.Enable();
    if (LokiPoe.ProcessHookManager.IsEnabled)
    {
        // Execute input commands safely
        await PerformInputRoutine();
    }
}
finally
{
    if (ownsInput)
    {
        ownsInput = false;
        try { LokiPoe.ProcessHookManager.ClearAllKeyStates(); }
        finally { LokiPoe.ProcessHookManager.Disable(); }
    }
}
```

### 2.4 Coroutine Multitasking Rules
- **No Blocking Calls**: Never invoke `Thread.Sleep()`, `Task.Wait()`, `.Result`, or `.GetAwaiter().GetResult()` in bot loops.
- **Yielding**: Cooperatively yield via `await Coroutine.Yield();` or `await Coroutine.Sleep(ms);`.
- **Thread Safety**: Never read `LokiPoe.Me` or game memory inside `Task.Run()` background threads.

---

## 3. CLI Arguments & Exit Codes Quick Reference

### 3.1 Complete 27 CLI Arguments Inventory (`Help/CommandLineArguments.txt`)
Supports `-`, `--`, or `/` prefixes, with `:` or `=` value assignment:

| # | CLI Argument | Syntax Example | Operational Purpose |
| :-: | :--- | :--- | :--- |
| 1 | `log_path` | `--log_path:MyCharacter` | Stores logs in specified subfolder of `Logs/`. |
| 2 | `global_override` | `--global_override:Profile1.json` | Loads custom global settings for multi-client isolation. |
| 3 | `pid` | `--pid:4512` | Binds DPB2 directly to a specific Path of Exile 2 process ID. |
| 4 | `pname` | `--pname:PathOfExileSteam` | Binds DPB2 to a target process by executable name. |
| 5 | `gamesetting` | `--gamesetting:"D:\PoE2 Settings"` | Overrides directory containing `poe2_production_Config.ini`. |
| 6 | `noautoattach` | `--noautoattach` | Disables automatic process scanning and attachment on launch. |
| 7 | `bot` | `--bot:AcademyBot` | Selects active `IBot` extension on startup. |
| 8 | `routine` | `--routine:AcademyRoutine` | Selects active `IRoutine` combat extension on startup. |
| 9 | `mover` | `--mover:AcademyMover` | Selects active `IPlayerMover` navigation extension on startup. |
| 10 | `silent` | `--silent` | Suppresses modal GUI message dialogs requiring user confirmation. |
| 11 | `exitoncompileerrors` | `--exitoncompileerrors` | Exits with code `7` if Roslyn compilation fails. |
| 12 | `exitonloaderrors` | `--exitonloaderrors` | Exits with code `9` if assembly loading fails. |
| 13 | `failwitherror` | `--failwitherror:8` | Exits with specified numeric exit code (automation testing). |
| 14 | `autostart` | `--autostart` | Automatically starts the bot loop after initialization. |
| 15 | `autominimize` | `--autominimize` | Minimizes DPB2 window to taskbar upon launch. |
| 16 | `softwarerendering` | `--softwarerendering` | Disables WPF hardware acceleration (essential for VPS/RDP). |
| 17 | `authkey` | `--authkey:YOUR_KEY` | Supplies DreamAuth licensing key via command-line. |
| 18 | `autoauthlogin` | `--autoauthlogin` | Automatically authenticates with saved/supplied key. |
| 19 | `config` | `--config:ProfileName` | Loads a specific named bot configuration profile. |
| 20 | `randomprofile` | `--randomprofile` | Randomly selects an existing configuration profile from settings. |
| 21 | `nocompile` | `--nocompile` | Skips Roslyn compilation; reuses cached assemblies. |
| 22 | `global_backup_directory` | `--global_backup_directory:"D:\Backups"` | Restores `GlobalSettings.json` from specified backup path. |
| 23 | `autoupdate` | `--autoupdate` | Automatically executes signed updater (`DreamUpdate.Apply.exe`). |
| 24 | `autoupdatenorestart` | `--autoupdatenorestart` | Applies staged updates and exits without restarting. |
| 25 | `noupdate` | `--noupdate` | Bypasses all remote updater checks against DreamAuth servers. |
| 26 | `HookCompatibility0` | `--HookCompatibility0` | Enables alternative hook compatibility mode for fallback graphics/VMs. |
| 27 | `HookCompatibilityDepth` | `--HookCompatibilityDepth:1` | Specifies hook unwinding depth threshold for anti-tamper compatibility. |

### 3.2 Diagnostic Application Exit Codes (`ApplicationExitCodes.cs`)
- `0`: `None` — Completed cleanly.
- `1`: `UnsupportedClientVersion` — PoE2 client version mismatch.
- `2`: `OffsetsMissing` — Missing required memory offsets.
- `3`: `UpdaterNotFound` — `DreamUpdate.Apply.exe` missing.
- `4`: `UpdateException` — Cryptographic updater error.
- `5`: `Updating` — Exiting to apply update files.
- `6`: `Restarting` — Intentional process restart.
- `7`: `CompileErrors` — User C# compilation error in Roslyn.
- `8`: `AuthError` — DreamAuth license failure or expired balance.
- `9`: `LoadErrors` — Third-party extension assembly load failure.
- `998`: `Unknown` — Unhandled global exception.
- `999`: `MissingPrerequisites` — Missing OS runtime/redistributable.

---

## 4. Extension Interfaces & Starter Templates

The official starter kit is located at `dpb2-academy-starter/` (or downloaded from `https://dreampoebot.com/downloads/developers/dpb2-academy-starter.zip`):

| Interface / Class | Responsibility | Key Lifecycle / Methods | Return Value Semantics |
| :--- | :--- | :--- | :--- |
| **`IBot`** | Master session owner | `Start()`, `Tick()`, `Stop()`, `Coroutine` loop | Owns top-level execution thread and input session. |
| **`IRoutine`** | Combat logic & skill rotation | `Logic(string id, object param)` | `LogicResult.Provided` vs `LogicResult.Unprovided`. |
| **`IPlayerMover`** | 3D Spatial movement | `MoveTowards(Vector2i destination)` | `true` = command submitted (not destination reached). |
| **`IPlugin`** | Auxiliary features & tools | `Initialize()`, `Deinitialize()`, `Enable()`, `Disable()` | Base contract has NO `Tick()`; must implement `ITickEvents`. |
| **`ITickEvents`** | Execution ticks for plugins | `Tick()` | Called by active bot on every engine pulse. |
| **`IStartStopEvents`**| Session start/stop hooks | `Start()`, `Stop()` | Notified when user starts or stops the bot. |
| **`ITask`** | Prioritized workflow unit | `Task<bool> Run()` | `true` = handled turn (halts lower tasks); `false` = pass. |
| **`JsonSettings`** | Configuration persistence | `Save()`, `Load()` | Auto-serializes to `Settings/<Name>/<File>.json`. |

---

## 5. Public Repositories & Open Source Developer Bridges

### 5.1 DPB2 AI Evaluation & Reflection Bridges
1. **`rushtothesun/DPBMcpEval`** ([github.com/rushtothesun/DPBMcpEval](https://github.com/rushtothesun/DPBMcpEval)):
   - Dual-server Model Context Protocol (MCP) bridge connecting AI agents to a running DPB2 process.
   - Hosts `McpHttpServer.cs` on `http://localhost:5100/mcp` for live C# snippet compilation and execution.
   - Enforces `ProcessHookManager` safety wrappers around all dynamic evaluations.
2. **`yuridevx/csharp-dll-mcp`** ([github.com/yuridevx/csharp-dll-mcp](https://github.com/yuridevx/csharp-dll-mcp)):
   - Static assembly reflector using `MetadataLoadContext` to query `DreamPoeBot.dll` TypeDefs, properties, and methods offline over stdio.
3. **`MMMJR/MP2-Bot-DPB-POE2-`** ([github.com/MMMJR/MP2-Bot-DPB-POE2-](https://github.com/MMMJR/MP2-Bot-DPB-POE2-)):
   - Open-source modular bot and plugin implementation designed for DPB2 on PoE2.

### 5.2 Game Data & Asset Parsers
- **`jchantrell/exiledb`** ([github.com/jchantrell/exiledb](https://github.com/jchantrell/exiledb)): Unpacks PoE2 CDN patch bundles and `.ggpk` files; extracts `.datc64` tables into SQLite.
- **`LocalIdentity/poe2-datconverter`** ([github.com/LocalIdentity/poe2-datconverter](https://github.com/LocalIdentity/poe2-datconverter)): Lead PoB developer tool converting `.datc64`, `.csd`, and `.it` files to JSON schemas.
- **`SnosMe/poe-dat-viewer`** ([github.com/SnosMe/poe-dat-viewer](https://github.com/SnosMe/poe-dat-viewer)): Schema-driven interactive viewer for `.datc64` tables.
- **`rajtik76/poe2-toolkit`** ([github.com/rajtik76/poe2-toolkit](https://github.com/rajtik76/poe2-toolkit)): TypeScript library fetching patch data, decoding assets, and parsing passive tree graphs.

---

## 6. PoE2 Memory Discovery, Offsets & Radar Overlays

### 6.1 Sikaka/POE2Radar Architecture & Pointer Chain
- **Source**: [github.com/Sikaka/POE2Radar](https://github.com/Sikaka/POE2Radar) (.NET 10, Windows x64, Direct2D).
- **Security**: Strictly read-only (`PROCESS_VM_READ`), zero DLL injection, zero API hooks.

```
AOB Scan: "48 39 2D ?? ?? ?? ?? 0F 85"
 └─> GameState
       └─> InGameState
             ├─> AreaInstance @ InGameState + 0x2A0
             │     ├─> AreaInfo @ AreaInstance + 0x98 (WorldAreas row)
             │     ├─> AreaLevel @ +0xBC, AreaHash @ +0x114
             │     ├─> ServerData @ AreaInstance + 0x5B0
             │     │     ├─> PlayerServerData @ +0x48 -> PlayerInventories @ +0x320
             │     │     └─> League Name @ ServerData + 0x2160
             │     ├─> LocalPlayer @ AreaInstance + 0x5D0
             │     ├─> AwakeEntities (std::map) @ AreaInstance + 0x6F0
             │     ├─> SleepingEntities (std::map) @ AreaInstance + 0x700
             │     └─> TerrainStruct @ AreaInstance + 0x8D0 (Walkable +0xD0, Stride +0x130)
             ├─> UiRoot @ InGameState + 0x300
             └─> Camera @ InGameState + 0x378
```

- **Research Suite**: Includes CLI probe suite (`--recover`, `--verify-fields`, `--map-watch`, `--devtree` at `localhost:7778`, `--atlas-probe`).

### 6.2 Radar & Overlay Comparison Matrix

| Tool | Focus / Type | Read-Only | Key Capabilities | Source Link |
| :--- | :--- | :---: | :--- | :--- |
| **`POE2Radar`** | Navigation / Radar | Yes | External Direct2D radar, offset research CLI suite, local REST API (:7777). | [github.com/Sikaka/POE2Radar](https://github.com/Sikaka/POE2Radar) |
| **`POE2GPS`** | Pure Navigation | **Strict** | Stripped of all input automation/flasks; controller thumbstick navigation (`L3`/`R3`). Active distribution via OwnedCore (original GitHub repo sunset/privated by author). | [OwnedCore Thread 1107586](https://www.ownedcore.com/forums/path-of-exile-2/path-of-exile-2-bots-program/1107586-release-poe2gps-v0-19-6-read-only-poe2-navigation-overlay-radar-atlas-controller-support.html) |
| **`POE2Radar (Patching)`** | In-Memory Trainer | No | Byte patching (`WriteProcessMemory`): No Atlas Fog, Reveal Map, Infinite Zoom. | [github.com/NattKh/POE2Radar](https://github.com/NattKh/POE2Radar) |
| **`GameHelper2`** | Modular Overlay | Yes | Out-of-process memory reader with ImGui transparent overlay and dynamic plugins. | [github.com/Gordin/GameHelper2](https://github.com/Gordin/GameHelper2) |
| **`ExileCore2`** | Community Overlay | Yes | QoL framework hosting Copilot (auto-combat), MapIcons, and WaystoneCrafter. | [OwnedCore 1070986](https://www.ownedcore.com/forums/path-of-exile-2/path-of-exile-2-bots-program/1070986-exilecore2-advanced-qol-framework.html) |

---

## 7. Commercial Ecosystem Directory

### 7.1 ExPlugins by Seu (`explugins.xyz` — Complete 14-Module PoE2 Suite & `RestarterEx v1.1.0.4`)
- **Website**: [https://explugins.xyz/](https://explugins.xyz/) | **PoE2 Directory**: [https://explugins.xyz/poe2](https://explugins.xyz/poe2) | **Pricing / Bonuses**: [https://explugins.xyz/order](https://explugins.xyz/order) / [https://explugins.xyz/bonuses](https://explugins.xyz/bonuses) | **Discord**: [https://discord.gg/NHSmckem36](https://discord.gg/NHSmckem36) (`qq_0` handles license keys)
- **Delivery & Licensing Architecture**:
  - **Paid Cloud-Streamed Modules (`ExPluginsAuthCore`)**: The PoE2 DPB2 bots and plugins are **not** distributed as standalone `.dll` or `.zip` downloads on `cdn.explugins.xyz`. Instead, DPB2's built-in `PremiumContentManager` loads `ExPluginsAuthCore`, which authenticates the user's `ExPluginsKey` and streams the encrypted `.NET 10` assemblies into memory at runtime while reporting telemetry to `https://explugins.xyz/dashboard`.
  - **Publicly Available Official Tool (`RestarterEx.7z`)**: Downloaded locally at [`%USERPROFILE%\Downloads\RestarterEx.7z`](file:///%USERPROFILE%/Downloads/RestarterEx.7z) (SHA-256 `216d3410fa818deee5ce40d8c0c5e7bb166c4806da76eeadd0cfa1ccd3bc4b62`) and unpacked to `extracted/RestarterEx`. Contains `RestarterEx.exe` (`6,131,954` bytes, `.NET 8.0` Single-File Bundle AppHost, raw SHA-256 `61889cdb2085bf7238406813e915cf9f506d8fdc837596079988193754381270`, REA `ev_4c803de4c3ffc34dacbd96ece9dd360f7007b2a88ebac6be606675f85ee468dc`; unpacked `RestarterEx.dll` `v1.1.0.4` SHA-256 `d7eb92412d6b79d87a6d6d0ac3ff96549a556a09bfbfca5ce5388af4607c4802`, REA `ev_cf05204bb1c7f1735a567701ffa5eff4a77133b425e83080fae124638126c865`, `ev_b36064f847a6ee30787a548f9247cb7d167cb820fd5752c8e6673c1833687602`, `ev_32a1d1531f715ece44a20c350110f648d10ba54f80bb2667dd55ebc0a29ca57e`) and `handle64.exe` (SHA-256 `24bafcc570cc9bbb6b6e6652a57a519e0464e3996891aaba6f55299cce20b04f`, REA `ev_2894a3527ae1317a279ce9467682b6a2479a60f8020906f6e76204a4350e0e22`).
  - **Historical Decompiled Source Snapshot (PoE1 / DPB1 Only — May 2023)**: [github.com/vlaskinarita/Papashagodx-Seusheque-ExPlugins-source](https://github.com/vlaskinarita/Papashagodx-Seusheque-ExPlugins-source) contains a decompiled snapshot of Seu's (`Seusheque` / `Papashagodx`) legacy `ExPluginsOld.sln` (`ExPlugins.MapBotEx`, `ExPlugins.SqRoutine`, `ExPlugins.SimulacrumPluginEx`, `ExPlugins.ItemFilterEx`, `ExPlugins.AutoLoginEx`, `ExPlugins.AutoPassiveEx`, `ExPlugins.BulkTraderEx`, `ExPlugins.EquipPluginEx`, `ExPlugins.EXtensions`) prior to switching obfuscators. **Warning (Rule 0)**: That repository targets legacy PoE1 (`.NET 4.8`) and cannot be compiled or run directly on PoE2/DPB2, though its task-chain architecture and `EXtensions` patterns show the direct lineage of the PoE2 suite.
- **Complete 14-Module PoE2 Product Matrix**:
  1. **`MapBotEx` (`$2.00/day`, [explugins.xyz/poe2/mapbot](https://explugins.xyz/poe2/mapbot))**: Autonomous endgame mapping engine with 6 Atlas routing modes (`Cleansed Focus`, `Exploration`, `Biome Focus`, `Boss Rush`, `Grand Expedition Focus`, `Uber Ritual`), weighted Waystone crafting (`Transmute`/`Alch` -> `Aug` -> `Regal` -> `Exalt` up to 6 mods + `Vaal` + Chaos Omen rerolling), dual 4-row `TARGET`/`TRANSIT` Precursor Tablet sets, Batch Mapping (up to 40 ready waystones carried), and 13 in-map mechanics (`Breach`, `Hive Fortress`, `Essences`, `Azmeri Spirits`, `Expedition`, `Abyss`, `Abyssal Depths`, `Ritual`, `Delirium`, `Simulacrum`, `Runed Monoliths`, `Vaal Beacons`, `Viridian Wildwood`).
  2. **`FollowBotEx` (`$0.67/day`, [explugins.xyz/poe2/followbot](https://explugins.xyz/poe2/followbot))**: Party follower (`Invite Whitelist`, `Follow Distance >= 25`, `Minimum Distance`, `Try to stay behind the leader`, `Cancel Grace Period` via Dodge Roll, `Open portals on local transition`, `Accept trades from leader`, and `Questing Mode` for campaign items/NPCs/Venom Draught/ready-checks/revives).
  3. **`BossFarmerEx` (`$0.34/day`, [explugins.xyz/poe2/bossfarmer](https://explugins.xyz/poe2/bossfarmer))**: Farms 5 PoE2 pinnacle bosses inside `MapBotEx` via Atlas `CTRL-waypoint` (`Arbiter of Ash` [Crisis Fragments], `Vessel of Kulemak` [Kulemak's Invitation + Lich power stealing: Amanamu/Kurgal/Ulaman], `The Raven Trickster` [`Raven's Reflection` -> `The Withered Willow` -> `Paracosm`], `The Bodach` [5x `Call of the Shadows`], and `Xesht, We That Are One`). Integrates with `EXchanger` to auto-buy entry keys (`Out of entries`: `Stop`, `WaitAtAnge`, or `FarmMaps`).
  4. **`SimulacrumPlugin` (`Free with any bot`, [explugins.xyz/poe2/simulacrum](https://explugins.xyz/poe2/simulacrum))**: Enters Atlas Simulacrums once regional Delirium reaches `100%` (or crafts Non-Free Simulacrums onto unlocked delirious maps from stash), clicks wave escalations (`Escalating Threats`, `Apex Predators`, `Pure Emotions` + leftover shards), holds a `Hard Anchor` by the monolith, runs an 8s quiet-wave 6-waypoint arena rim sweep (`SimSweep`), unloads into the arena stash, and claims `SimulacrumEndMirror` rewards.
  5. **`SqRoutine` (`Free with any bot`, [explugins.xyz/poe2/sqroutine](https://explugins.xyz/poe2/sqroutine))**: Shared combat routine featuring `DEFAULT` vs `ELITE` skill rotations, boss dormancy precasting (`Frost Wall`, orbs, storms, sigils), `Content Leash` (corrals combat around chests/shrines/essences/valuable drops), `Dodge Boss Abilities` + `Projectile dodging`, `Kite Mobs` + `Orbit Elite Mobs`, `Hit and Run`, `Rhoa Mount: Never dismount`, `Return to weapon set 1 after a weapon set 2 skill`, `Mana Tempest: min mana %`, and advanced Totem/Ballista management (`Keep totems up around me`, `Keep the totem limit up during a ritual`, `Totems ignore the Mind Over Matter mana floor`).
  6. **`ItemFilterEx` (`Free with any bot`, [explugins.xyz/poe2/itemfilter](https://explugins.xyz/poe2/itemfilter))**: Live Exalted Orb price-feed loot rulebook (`Keep any item worth at least`, `Keep uniques worth at least`, `Disenchant unwanted uniques` for Chance shards vs Gold vendor, `Exceptional bases` [uncorrupted ilvl 78+ max-socket or 28%+ quality], `Small rares to vendor` up to 2x2, `Runes min tier`, `Tablets min affected maps`, `Uncut gems` min level for Skill/Spirit/Support, per-tier T1–T16 waystone & tablet stock caps, Unid Unique protection list, and `AdvancedRareFilter` AND/COUNT/SUM/WEIGHTED_SUM rules).
  7. **`OverlayEx` (`$0.67/day` or `Free with any bot`, [explugins.xyz/poe2/overlay](https://explugins.xyz/poe2/overlay))**: Transparent Direct2D/WPF overlay + manual-play assistant (`Loot assist`, `Flask assist`, `Skill assist` including Monk charge skills/Banners, `Dodge assist`), full walkable area `MapHack` layout painter, 6-nearest-exit & quest/boss guide path renderer, stash/inventory live price tags + weapon DPS display, and 12-voice server TTS drop announcer.
  8. **`EXchanger` (`$0.34/day`, [explugins.xyz/poe2/exchanger](https://explugins.xyz/poe2/exchanger))**: Hideout trade automation between maps: (a) Ange Faustus `Currency Exchange` order book trader (anchors where order-book depth reaches 30 units, undercuts by `%`, enforces `Gold Floor`, sells whole groups like Essences/Runes/Smithing Materials), (b) Trade2 player-hideout restock buyer for Waystones, Tablets, and Uniques using `AutoLoginEx`'s `POESESSID`, and (c) Ange `Merchant Tab` shop manager (`ClaimEarningsTask`, `ManageShopTask`, `RepriceShopTask` markdown ladder).
  9. **`MulePluginEx` (`$0.34/day` or `Free with FollowBot / 10+ sessions`, [explugins.xyz/poe2/mule](https://explugins.xyz/poe2/mule))**: Bi-directional Personal Stash <-> Guild Stash muling and restocking for currency, uncut gems, jewels, uniques, socketed rares, ilvl 78+ exceptional bases, T1–T16 waystones, and content-weighted tablets, plus direct guild stashing for `FollowBotEx`.
  10. **`RunesEx` (`Free with MapBot`, [explugins.xyz/poe2/runes](https://explugins.xyz/poe2/runes))**: Automates `Runes of Aldur` remnants and detonator expeditions inside `MapBotEx`: weights all 34 runes (`-100` to `+100`), prioritizes rewards above a Divine threshold (`Mirror of Kalandra`, `Divine Orb`, `Perfect Exalted Orb`, `Hinekora's Lock`, `Aldur's Legacy`, `Medved's Boon`, `Perfect Flux`), rerolls weak remnants with `Liquid Verisium`, plans multi-charge detonator chains (blasting high-value gold-frame carry runes early and high-slot remnants late while avoiding `Never detonate` Vaal Relics), enters boss arenas (`Tomb of the Fallen Knight`), and dives sub-zones (`Runic Catacombs`).
  11. **`TempleEx` (`Free with any plugin`, [explugins.xyz/poe2/temple](https://explugins.xyz/poe2/temple))**: Automates `Vaal Ruins` / `Atziri's Temple` inside `MapBotEx`: tracks crystal income from energized `Vaal Beacons`, travels via Atlas `CTRL-waypoint` or beacon portal, places 9x9 console room cards and medallions (`Atziri rush`, `Architect's Chamber` branch -> `Royal Access Chamber` via Xipocado's Console -> `Atziri's Chambers` -> `Atziri's Vault`), and clears rooms.
  12. **`GenesisEx` (`Free with any plugin`, [explugins.xyz/poe2/genesis](https://explugins.xyz/poe2/genesis))**: Tracks `Hiveblood` (0–100,000 cap; default trip trigger `50,000`), withdraws stashed Wombgifts (`Lavish` -> Currency, `Revelatory` -> Breachstone, `Signet` -> Ring, `Ornate` -> Amulet, `Banded` -> Belt), travels via Atlas `CTRL-waypoint` to `Monastery of the Keepers`, crafts them at the `Genesis Tree` pausing between types to loot births, and 3-to-1 reforges spare Wombgifts/Catalysts at the hideout `Reforging Bench`.
  13. **`AutoPassiveEx` (`Free with any plugin`, [explugins.xyz/poe2/autopassive](https://explugins.xyz/poe2/autopassive))**: Imports PoB2 builds (`pobb.in`, `poe.ninja`, `maxroll.gg`, `poe2db.tw`, `pastebin`, `rentry`), allocates connected Character passives (including Str/Dex/Int attribute node choices and weapon-set passives), Ascendancy nodes, and Atlas tree points, and performs automated level-profile respecs via `The Hooded One` when Gold exceeds `Gold reserve`.
  14. **`AutoLoginEx` & `StatPlugin` (`Free with any plugin`, [autologin](https://explugins.xyz/poe2/autologin) / [stat](https://explugins.xyz/poe2/stat))**: `AutoLoginEx` handles auto-relog, `Ctrl+Enter` town/hideout login, 10-attempt failure cutoff, terminal ban/patch/unlock-code detection, and stores `POESESSID` for `EXchanger`. `StatPlugin` tracks per-map and session `Exalted/h` (`Divine/h`), Ritual income, stash net worth, waystone sustain (`Maps Found - Maps Entered`), and persistent item/map history.

### 7.2 Philtomation by Phil6564
- **Website**: [https://philtomation.de](https://philtomation.de) | **Discord**: [https://discord.gg/TSuwrPmXGM](https://discord.gg/TSuwrPmXGM)
- **Products**:
  - `poe2_follow`: Smart party follower for carry/support setups.
  - `poe2_questFollow`: Automated campaign quest leveling follower.
  - `PHILter2` ([philtomation.de/philter2](https://philtomation.de/philter2)): Guarded unique-item live filter.

### 7.3 Automated Trade Bots
- **Auto Merchant** (`poenjoyer`): Autonomous trade sniper with live search, US VPS execution, and merchant tab selling ([OwnedCore 1105166](https://www.ownedcore.com/forums/mmo/path-of-exile/poe-buy-sell-trade/1105166-auto-merchant-trade-bot-dreampoebot-flip-items-fast-efficiently-poe1-poe2.html)).
- **ExileMerchant** (`Rage76152`): Public tab selling bot integrated with ExPlugins MapBot for material restocking ([OwnedCore 1072585](https://www.ownedcore.com/forums/path-of-exile-2/path-of-exile-2-buy-sell-trade/1072585-exilemerchant-poe2-fully-automated-trade-bot-w-free-trial.html)).
- **Merchant Teleporter** (`Rem1x`): High-speed instant buyout sniper via WebSocket US VPS ([dreampoebot.com](https://dreampoebot.com/) partner).

---

## 8. Multiboxing & Ecosystem: MultiABF (`v1.0.69`) & AI Bot Forge (`ControlPanel2 v2.0.331.0`)

- **Repository**: [github.com/firerister-ops/MultiABF-Releases](https://github.com/firerister-ops/MultiABF-Releases) | **Portal**: [https://aibotforge.pro/](https://aibotforge.pro/) | **Discord**: `https://discord.gg/TaUVDVVXDK`
- **Verified Local Archives (2026-12-20)**:
  - `MultiABF-1.0.60-win-x64.zip`: `125,784,478` bytes, SHA-256 `e9a4d82953e563b17e47dd49f479d49858be2cce1c0c5681b5149bf31ba9b431` (extracts single-file `MultiABF.exe` `v1.0.60.340`, `301,648,483` bytes, SHA-256 `8840714cd196a519a5a6d6c26a1e870e4361f8d4e36c9eb808967e4510a22c50`).
  - `ControlPanel2-2.0.331.0-win-x64.zip`: `226,967,175` bytes, SHA-256 `88ebb2b1b5485fa7886614ef1353ae601445fc18a1188e35a64dc19dc464dda9` (self-hosted `.NET 10.0` + `ASP.NET Core` + `MahApps.Metro` WPF hybrid; embeds `DirectRuntime` `1.0.59` with 40 native modules).
- **MultiABF Core Architecture (`v1.0.25+` Direct-Only)**:
  - **Direct Mode Only**: Sandboxie Plus backend/installer was **removed in `v1.0.25`** (legacy Sandboxie profile data is left on disk but cannot run). Supports current Windows user (including Admin) or optional separate standard Windows user accounts (`SeparateUser`).
  - **Per-Profile Isolation & Hardware Identity (`ID` / `ID!`)**: Launches DPB1/DPB2 against the managed game PID with private per-profile DPB copies/settings (`%LOCALAPPDATA%\MultiABF\data\profiles\<id>\dpb\`). Independent hardware/WMI/Vulkan/CPU/GPU/Storage identity channels fail gracefully to native values with a red `ID!` badge instead of blocking launch; full catalogs stay local (`identity-catalogs/<id>.json`).
  - **Network & Proxy Library**: Built-in TXT/CSV SOCKS5 proxy importer, HTTP-over-SOCKS5 availability check, Windows Credential Manager password storage, and named account-to-proxy binding.
  - **Performance & Multi-GPU**: Window wall grid with live previews and hotkeys (`Ctrl+Shift+F12` return, `Ctrl+Alt+Left/Right` cycle), per-profile resolution & FG/BG FPS caps (default `1600x900`, `30/10 FPS`), optional DX11/Vulkan background render suppression with static cached frame (`v1.0.57`, kept On while DPB is active; DX12 unsupported), VRAM-weighted GPU distribution (`v1.0.42`), and bounded pagefile auto-growth (`32–128 GiB`).
  - **Updates & Diagnostics**: Signed background auto-updater (6h check, idle-only install with rollback), game-update interlock (running client blocks shared update; failed updater falls back to `--nopatch --nologo` with unchanged-file receipt), and redacted diagnostic ZIPs (4×64 KiB DPB log tails, max 80 entries, excludes paths/secrets/endpoints).
  - **Known Local Quirks (`v1.0.60–v1.0.69`)**: Requires Admin elevation (`Win32 740` / `ERROR_ELEVATION_REQUIRED` otherwise); `cpuRatePercent: 50` quirk reported locally when **Limit CPU** is unchecked (workaround: set textbox to `100`); copied profiles do not carry over custom plugin DLLs or `BuildProfiles/*.json`; Direct slots keep dual `poe2_production_Config.ini` copies (`profiles\ABF_Direct_*\` and `direct-profiles\<slotIdNoDashes>\`).
  - **Release Notes (`v1.0.61 → v1.0.69`)**:
    - **`v1.0.61` (`2026-12-20`):** Requests Windows Admin rights on launch (`requireAdministrator`); logs panel privilege level + Win32 error in diagnostics.
    - **`v1.0.62` (`2026-12-21`):** Added built-in **API** documentation & Local HTTP API (`http://127.0.0.1:17841/api/v1`, `X-MultiClient-Token`).
    - **`v1.0.64` (`2026-12-21`):** Auto bug reports attach redacted DPB log from failed run.
    - **`v1.0.65` (`2026-12-22`):** Auto-recovers when saved firmware source mismatches host (`identity_firmware_source_changed`).
    - **`v1.0.66` (`2026-12-22`):** Retains redacted local SMBIOS baseline per Direct profile.
    - **`v1.0.68` (`2026-12-22`):** Added built-in read-only local stdio MCP server (`--agent-mcp`, `multiabf_initialize`, `multiabf_profiles_list`, `multiabf_windows_list`; requires elevated host).
    - **`v1.0.69` (`2026-12-22`):** DPB2 stop reports include `7475` stop reason, preceding heartbeat counters, and game/controller process states.
- **ControlPanel2 & AI Bot Forge Ecosystem (`posc` / `PoeScope.*`)**:
  - **Self-Hosted Worker Architecture**: Embeds `DirectRuntime` (`1.0.59`, `nativeProtocol: 8`, `sandboxieBackend: false`) and runs self-hosted workers via `--account-broker`, `--direct-user-worker`, and `--dpb-worker`.
  - **Runtime Stack (`posc.deps.json`)**: `.NET 10.0` (`win-x64`), `Microsoft.AspNetCore.App`, `MahApps.Metro`, `Microsoft.Data.Sqlite` (`8.0.31`), `DotRecast.Core/Detour/Recast` (`2026.3.1`), `Iced` (`1.21.0` x86/x64 disassembler), and `PoeScope.{Api,Core,Items,Runtime,Transport}`.
  - **PoE2 Mapping Stack (`MapBot2` / `MapRunner` Beta)**: Portal lists `MapBot2` + `Dpb2Adapter` + `CombatRoutine2` + `WASDPlayerMover` (boss-rush prototype). Dec 17, 2026 showcase (`youtu.be/P_-JLI0VvsE`, 8:50, *Decay CI • Whirling Blades • Dreamer's Wrath*) demonstrates 9 runs including T15 Waystones (`Crux of Nothingness`, `Stone/Iron/Copper Citadels`, `The Patriarch Halls`) and standard maps (`Bastille`, `Steaming Springs`, `Reservoir`, `Cenotes`).
  - **Architectural Pattern Worth Studying (No PoE1 Porting)**: Dual-layer build/route schema (`ai-bot-forge.runtime/2` compiled snapshots + embedded `ai-bot-forge.configurator.v1` authoring profile) with per-stage weights, `statCaps`, `mana-budget` aura reservation solver, and quest DAG transport rules.
  - **Operational Uptime Warning**: Firerister flags **`>12h` continuous uptime** as a major ban red flag.

---

## 9. Anti-Cheat & Operational Security Quick Rules

1. **Mouse Movement Math**:
   - Never use direct coordinate snapping (`SetCursorPos` / raw `SendInput`).
   - Implement continuous cubic Bézier/Hermite splines with randomized control points.
   - Model velocity using Fitts' Law (rapid acceleration, decelerating approach).
   - Inject Gaussian micro-jitter ($\sigma = 0.5$–$1.5$ px) and occasional 10–15% destination overshoots.
2. **Account Age Pools**:
   - Fresh accounts are placed in GGG's untrusted telemetry pool; run limited hours with conservative actions.
   - Use aged accounts for heavy farm operations.
3. **Network Hygiene**:
   - Limit to $\le 2$ concurrent accounts per public residential IP.
   - Use dedicated, non-blacklisted SOCKS5 proxies per client profile.
4. **Environment Sanitization**:
   - Run DPB2 with administrator elevation to avoid injection hook failures.
   - Regularly purge game client logs and crash minidumps in `%APPDATA%\Path of Exile 2\Logs\`.


---

## 11. Live PoE2 Economy APIs, Arbitrage Calculators & Trade2 Stateless URLs (Added 2026-11-07)

| Platform / URL | Primary Capability | Key Endpoints / Technical Mechanics for DPB2 Integration |
| :--- | :--- | :--- |
| **POE2 Scout**<br>`https://poe2scout.com/`<br>`https://api.poe2scout.com/swagger` | Canonical PoE2 market intelligence & live Currency Exchange / Unique pricing API | - **OpenAPI Spec:** Saved locally at `evidence/poe2scout-openapi-v1.json`<br>- **Active Leagues (`GET /poe2/Leagues`):** `Runes of Aldur` (`shortName: "runes"`), `HC Runes of Aldur`, `Forbidden Rites` (`shortName: "forbiddenrites"`), `HC Forbidden Rites`<br>- **Direct Metadata Mapping:** Maps DPB2's `item.Metadata` (`BaseItemTypeId`, e.g., `Metadata/Items/Currency/CurrencyAddModToRare`) to live `Exalted Orb`, `Chaos Orb`, and `Divine Orb` exchange rates<br>- **Endpoints:** `/poe2/Leagues/{leagueName}/Items`, `/Currencies/ByCategory`, `/Uniques/ByCategory`, `/ExchangeSnapshot`, `/Currencies/Pairs/{id1}/{id2}/History` |
| **Path of Profits (PoE2)**<br>`https://pathofprofits.com/currency-exchange-poe2.html` | PoE2 Faustus Currency Exchange **Triangle Arbitrage** (`A -> B -> C -> A`) & Gold Efficiency Calculator | - **PoE2 Faustus Gold Fee Table (`modules/exchange.js` `poe2GoldFees` per unit received):**<br>  - `Scroll of Wisdom` (`CurrencyIdentification`): `1 Gold`<br>  - `Orb of Transmutation` (`CurrencyUpgradeToMagic`): `50 Gold`<br>  - `Regal Orb` (`CurrencyUpgradeMagicToRare`): `120 Gold`<br>  - `Exalted Orb` (`CurrencyAddModToRare`): `120 Gold`<br>  - `Chaos Orb` (`CurrencyRerollRare`): `160 Gold`<br>  - `Vaal Orb` (`CurrencyCorrupt`): `160 Gold`<br>  - `Orb of Augmentation` (`CurrencyAddModToMagic`): `200 Gold`<br>  - `Orb of Alchemy` (`CurrencyUpgradeToRare`): `200 Gold`<br>  - `Divine Orb` (`CurrencyModValues`): `800 Gold`<br>  - `Orb of Chance` (`CurrencyUpgradeRandomly`): `1,000 Gold`<br>  - `Orb of Annulment` (`CurrencyRemoveMod`): `1,000 Gold`<br>  - `Artificer's Orb` (`CurrencyAddEquipmentSocket`): `1,000 Gold`<br>- **Triangle Arbitrage Math:** Floors received quantity to whole integers at each leg (`Math.floor`), requires `>= 10x` hourly volume support per leg, and ranks routes by **`Div / 100k Gold`** (`perGold`) so `CurrencyExchangeUi` bots maximize profit per Gold spent. |
| **poe2.ai**<br>`https://poe2.ai/` | Live `poe2scout`-priced PoE2 Crafting, Waystone, Loot Filter, Overlay & Build Optimizer suite | - **`/craft` (Craft Appraiser):** Step-by-step craft planner with affix odds, all-in live currency cost, and miss-recovery branches<br>- **`/waystones` (Waystone Planner):** Priced `Alch -> Exalt -> Vaal` recipe, target affixes, and Precursor Tablet setup per mechanic (Breach, Delirium, Currency)<br>- **`/filter` (Auto-Updating Loot Filter):** Dynamically tiers ground drops by live `poe2scout` currency values<br>- **`/overlay` (In-Game Overlay):** Live-prices Ritual tribute boards, Runeshape rewards, and inventory items<br>- **`/optimizer` (Build Optimizer):** Ranks budgeted gear upgrades by `DPS / EHP gain per Exalted Orb` |
| **PoeStash (PoE2)**<br>`https://www.poestash.com/poe2/economy`<br>`https://www.poestash.com/` | PoE2 economy tracker, stash wealth analyzer, craft engine & profit-flipping finder | Tracks live PoE2 currency/unique trends, stash tab net worth, and profitable crafting/flipping spreads. |
| **Wealthy Exile**<br>`https://wealthyexile.com/` | Bulk stash valuation & farming strategy profit-per-hour tracker | Evaluates whole-stash liquidity and bulk category pricing for endgame farming loops. |
| **PoE2 Official Trade2 Stateless GZIP-Base64 URLs**<br>`https://www.pathofexile.com/trade2/search/poe2/{League}/{GzipBase64}` | Stateless client-side URL encoding for PoE2 Trade2 searches | Any PoE2 Trade2 query JSON (e.g., `{"status":{"option":"available"},"stats":[{"type":"and","filters":[]}]}`) can be **GZIP-compressed and Base64-encoded (`H4sI...`)** and appended directly to `https://www.pathofexile.com/trade2/search/poe2/Runes%20of%20Aldur/<GzipBase64>` to open an exact Trade2 search without an authenticated POST call. |

---

## 12. `ExileCore2` (`exCore2`) Ecosystem, Discord (`1315088615071678535`) & Extracted PoE2 Datasets (Added 2026-11-07)

All 16 curated open-source PoE2 JSON/text datasets from the `exCore2` GitHub organization and the `Core for PoE2` Discord (`#plugin-releases`, `#reagent-forum`, `#dev-talk`) are archived locally under `evidence/excore2`:

| Local Evidence File | Upstream Repository | Size | Purpose & Integration into `ForbiddenRitesSuite` |
| :--- | :--- | :---: | :--- |
| `evidence/excore2/radar-targets.json` | `exCore2/Radar` | `61 KB` | Covers `93` PoE2 Area IDs (`G1_1`–`G4_11_2`, Interludes `P1_1`–`P3_7`, Endgame Towers `MapLostTowers`/`MapAlpineRidge`/`MapBluff`/`MapMesa`/`MapSwampTower`, and `Sanctum*`) with exact `.tdt` tiles, boss rooms, permanent stat quests, and skip flags (`Mud Burrow`). |
| `evidence/excore2/exilecampaigns2-route.json` | `syrairc/ExileCampaigns2` | `603 KB` | Complete unified PoE2 campaign route store mapping every campaign step to `QuestFlag` IDs (`SamuelZombieAttackSeen`), entity `Path` matches (`GallowsTutorialChest2`), and transitions. Accompanied by `evidence/excore2/exilecampaigns2-area-objectives.json`, `evidence/excore2/exilecampaigns2-area-targets.json`, and `evidence/excore2/exilecampaigns2-area-transitions.json`. |
| `evidence/excore2/threatsense-effect-rules.json` | `devklex/ThreatSense` | `20 KB` | Lethal ground explosions, Volatiles (`VolatilePlants`, `VolatileRocks`, `LivingCrystals`, `flameblood_volatile`), Bearers, Drowning Orbs, Mana Siphon, and Abyss hazards integrated into [`ForbiddenRitesRoutine.cs`](../ForbiddenRitesSuite/ForbiddenRitesRoutine/ForbiddenRitesRoutine.cs). |
| `evidence/excore2/reagent-custom-ailments.json` | `exCore2/ReAgent` | `1.7 KB` | Maps 12 hazard categories to exact PoE2 internal `Buff` names (`puncture_moving`, `corrupted_blood_rain`, `ground_fire_burn`, `searing_bond_in_beam`, `ground_desecration`, `viper_strike_orb`), integrated into `FlaskAndDefenseTask` in [`ForbiddenRitesBot.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/ForbiddenRitesBot.cs). |
| `evidence/excore2/minimapicons-ignored-entities.txt` & `evidence/excore2/minimapicons-mod-alerts.txt` | `exCore2/MinimapIcons` | `4.6 KB` | Invincible Delirium/Ritual/Ground-effect daemon entity blacklist (`IsIgnoredDaemonEntity`) and lethal monster on-death mod strings (`Volatile`, `Bearers`, `Thorns`) integrated into [`ForbiddenRitesRoutine.cs`](../ForbiddenRitesSuite/ForbiddenRitesRoutine/ForbiddenRitesRoutine.cs). |
| `evidence/excore2/runes-of-aldur-recipes.json` | `darkfirechanell-lab/RunesOfAldur` | `68 KB` | Maps all 33 `Runes of Aldur` internal IDs (`RemnantRune*`, `RemnantRareRune*`) and every Runeshape Combination recipe to its exact reward. |
| `evidence/excore2/mapmodhelper-waystone-data.json` | `devklex/MapModHelper` | `40 KB` | Waystone affix catalog mapping every PoE2 map mod to generated stats (`Monster Effectiveness`, `Item Rarity`, `Pack Size`, `Monster Rarity`, `Waystone Drop Chance`). |
| `evidence/excore2/exilemaps-maps.json`, `evidence/excore2/exilemaps-content.json`, `evidence/excore2/exilemaps-rumors.json`, `evidence/excore2/exilemaps-ritualmods.json` | `exCore2/ExileMaps` | `68 KB` | Endgame Atlas layout weights, biome tags, mechanic weights (`Anomaly Map Boss = 6.5`, `Corrupted Nexus = 5.0`), Island Rumors, and `RitualRite*` Foretold Bounties. |
| `evidence/excore2/autopilot-poe2-buffs.json` | `darkfirechanell-lab/AutoPilot-PoE2` | `215 KB` | Complete RePoE dump of PoE2 Buff, Debuff, Hex, Mark, Herald, Charge, and Seal IDs. |

---

## 13. KalandraHub Suite (`KalandraHub.zip` / `Hub_Manager.dll v0.1.7.0`) Static Analysis Reference (Added 2026-11-08)

- **Archive Identity**: `%USERPROFILE%\Downloads\KalandraHub.zip` (`145,353,786` bytes, SHA-256: `dc497f85e9d6a19f0491694c03a0fde3b48e6955a49b9081d02af7c6a77776ce`).
- **Core Assembly**: `Hub_Manager.dll` (`831,488` bytes, `.NET 8.0` x64 CIL+RTR, SHA-256: `c5350af7cd04078f2f06d4a21931a4c41dff9232b8695f7c963a719644b6af78`, MVID `c73cc760-51ea-48d1-8e8e-a706ce44aa80`, REA Evidence IDs: `ev_fcb045b4113678d8ccd2652f75c0d1a3e0ebf9bf6ce26a8da7975112be8a4dfd`, `ev_a455cef12f47cbbf2f74cd9c44f6100e6ed2789a2b734739efbc722fbbccc3da`).
- **Architecture & Shared Native Libraries**:
  - `KalandraHub.zip` ships only the launcher shell (`Hub_Manager.dll`, `KalandraHub.exe`, native `Update.exe` SHA-256 `d0f9d04491fab8a39972f76d85f61ce43554cc97fccc03ca6fb61381a635f13f`), a shared `.NET 8.0.26` Desktop runtime (`SharedRuntime/`), and `SharedLibs/` (`OpenCvSharpExtern.dll`, `tesseract50.dll`, `leptonica-1.82.0.dll`, Oodle `oo2core.dll`, `WebView2Loader.dll`).
  - Sub-apps are downloaded on demand via `AppInstallerService.GetWithFailoverAsync` (`0x060000bf`) using header `x-kalandra-key: Kalandra_Secret_Key_2026_8899` against `https://files.kalandrahub.com/Tool_Download/<Package>.zip` with automatic failover to `https://github.com/thanhhai88/Tool-Updates/releases/download/Tool_Download/<Package>.zip` and `https://github.com/mir4hellboy001-glitch/Tool-Updates/releases/download/Tool_Download/<Package>.zip`.
- **Sub-Application Catalog (`Hub_Manager.Core.AppCatalog.GetDefaultApps` `0x06000186`) & DPB2 Relevance**:
  1. **`POE Tune Graphic` (`POE.Tune.Graphic.zip` -> `POE2_tune_Graphic.exe`, Free)**: Uses `oo2core.dll` to patch `Content.ggpk` (texture reduction down to black screen, remove Delirium fog, hide corpses, disable shadows/sound). Useful for lowering GPU/VRAM usage on multi-client VMs (avoid `Map Revealed` / `Atlas Revealed` / `Zoom` byte modifications on main accounts).
  2. **`ExileSandbox` (`ExileSandbox.zip` -> `ExileSandbox.exe` / `PoeMultiWindow.exe`, Paid)**: Multi-window PoE1/PoE2 sandbox using shared NTFS `Content.ggpk` junctions (`GGPK Junction: Active (Shared)`), per-slot HWID spoofing, per-slot proxy + kill-switch, and Windows `EcoQoS` CPU/RAM throttling.
  3. **`Follow Bot` (`Follow.Bot.zip` -> `FBP.exe` / `FollowBot.exe`, Paid)**: Multi-account (5-slot) background `PostMessage` party follower with 3 skill rule categories (`Attack (Target Monster)`, `Support / Banner (Target Ally/Leader)`, `Culling (Finisher by Rarity)`), `Don't cast through wall`, `Smart Enter Portal`, and `Auto Accept Invite`.
  4. **`Price Market` (`Price.Market.zip` -> `Price_Market.exe`, Paid/Freemium)**: Live PoE2 (`Forbidden Rites`) market tracker featuring a **Payment Optimization (Arbitrage)** panel that computes `% Savings vs Base Price (1h/4h/12h/24h)` across `Divine`, `Exalt`, `Chaos`, and `Annul` quotes.
  5. **`Auto Craft` (`Auto.Craft.zip` -> `Auto Craft.exe` / `QoL1.exe`, Paid)**: OpenCV/Tesseract screen roller for PoE2 (`Perfect Orb of Transmutation` + `Perfect Orb of Augmentation` + `Orb of Annulment`, `Chaos Orb`, `Divine Orb`) using weighted Prefix/Suffix mod groups. Superseded in DPB2 by direct `Item.Stats` / `Item.Affixes` memory reads.
  6. **`Auto Trade` (`Auto.Trade.zip` -> `ALS.exe` / `Live search C#.exe`, Paid)**: Monitors up to 20 `pathofexile.com/trade2/search/poe2/...` live search links, whispers/buys bulk or item listings (`Skip 'In Demand' Items`, `Check item before buy`, `Time-life: 10s`), and auto-stashes when inventory is full.
  7. **`POE2 Flask` (`POE2.Flask.zip` -> `Flask 2.exe`, Free)**: External Life/Mana/Shield % flask trigger, auto-pause/logout at low HP, and `F10` 5x12 grid auto-stasher. Superseded by `FlaskAndDefenseTask` in `ForbiddenRitesBot`.

---

## 14. ExiledBot 2 Beta (`v0.9.4f` -> `v0.11.0b`) Static Analysis & Integrated Mechanics (Added 2026-11-08)

- **Analyzed Artifacts**:
  - **Legacy Local Build (`v0.9.4f`, 2025-11-11)**: [`%USERPROFILE%\Documents\POEFUN\ExiledBot 2 Beta v0.9.4f\ExiledBot2Premium.dll`](file:///%USERPROFILE%/Documents/POEFUN/ExiledBot%202%20Beta%20v0.9.4f/ExiledBot2Premium.dll) (`13,545,984` bytes, SHA-256: `5d8e0a578ce9dbfe83be3d4d09329453a05bf655da00107a5c972353a1d2bc1b`, REA Evidence ID: `ev_71cd3158adddc808ff36ecb36bff5e177a688866ac9667524bfc08548f522b31`).
  - **Latest Upstream Build (`v0.11.0b`, 2026-11-07 for PoE2 `0.5.5f`)**: [`%USERPROFILE%\Documents\POEFUN\ExiledBot 2 Beta v0.11.0b\ExiledBot2Premium.dll`](file:///%USERPROFILE%/Documents/POEFUN/ExiledBot%202%20Beta%20v0.11.0b/ExiledBot2Premium.dll) (`10,156,032` bytes, SHA-256: `b958e14fc6e37b395064ed909e6b63877a12d23fd1da9230b413a93b1aeb1a7a`, REA Evidence ID: `ev_604a86397c5128181a2c09a2a643328b5107a79e05eaa7164dcc039d28cd07c1`).
  - **Archived Configs & Datasets**: `evidence/exiledbot2` (`runeshape_rewards.txt`, `RUNES OF ALDUR - 0.6.IPD`, `Maps-default.ipd`, `config.ini`).
- **Key Subsystems & Integrated Knowledge in `ForbiddenRitesSuite`**:
  1. **Combat Positioning (`Escape` / `Wiggle` / `Adaptive` + Boss Circling)** -> Integrated into [`ForbiddenRitesRoutine.cs`](../ForbiddenRitesSuite/ForbiddenRitesRoutine/ForbiddenRitesRoutine.cs):
     - **Reactive Hit-Window Tracking (`RecordPlayerHitWindow`)**: Tracks `Health + EnergyShield` drops across a `2000ms` window (`damage_tracking_window = 2000`, `damage_hits_threshold = 3`).
     - **Lateral Wiggle (`TryGetWigglePosition`)**: Steps laterally (`±90°` with `±25°` jitter) when taking `>= 3` burst hits in `2000ms` or engaging `>= 2` monsters while healthy.
     - **Adaptive Escape**: Forces escape kiting when `HealthPercent < 40%`, `EnergyShieldPercent < 30%`, `ManaPercent < 20%` (`v0.10.1c` `adaptive_mana_escape_threshold`), `>= 5` hostiles within `28f`, or during Unique boss fights below `60%` HP.
     - **Wall-Aware Unique Boss Circling (`TryGetBossCirclingPosition`)**: Orbits `Rarity.Unique` bosses in `45°` increments at `28` units (`100%`/`75%`/`55%` fallback radii), snapping unwalkable boss coordinates via `ExilePather.FastWalkablePositionFor` and reversing orbit direction (`CW <-> CCW`) when blocked by arena walls.
  2. **Priority Target Archetypes (`GetPriorityTargetBonus`) & Invincible Entities (`IgnoredDaemonSubstrings`)** -> Integrated into [`ForbiddenRitesRoutine.cs`](../ForbiddenRitesSuite/ForbiddenRitesRoutine/ForbiddenRitesRoutine.cs):
     - **River Hags (`+45.0`)**: Prioritizes `RiverHag` / `"River Hag"` (`v0.10.1`) before they summon lethal `DrowningOrb`s.
     - **Undead Raisers / Necromancers (`+35.0`)**: Prioritizes `Necromancer`, `RaiseUndead`, `Summoner`, `UndeadShaman`, and `Reviver` (`kill_raise_undead_first`) ahead of summoned fodder.
     - **Invincible Entities**: Added `CaptainRothBossCannon`, `Azmerian`, `SpiritOfTheOwl`, `OwlSpirit`, `AbyssFish`, `Abyss_Fish`, `SkeletonSoldierRangedMapBossClone`, `BloodlinesGhostTotem`, `Monsters/Parasites`, and `NecromancerOrb`.
  3. **3-Stage Escalating Unstuck & Body-Block Detection (`PerformStuckRecovery`)** -> Integrated into [`ForbiddenRitesMover.cs`](../ForbiddenRitesSuite/ForbiddenRitesMover/ForbiddenRitesMover.cs):
     - Detects live body-blocking actors (`Distance <= 10f`) and escalates from Stage 1 (perpendicular hop + Dodge Roll) -> Stage 2 (`_stuckCounter >= 3`: reverse-diagonal retreat hop + Dodge Roll) -> Stage 3 (`_stuckCounter >= 4`: `ExilePather.Reload(true)`).
  4. **Updated `v0.11.0b` Endgame Atlas Node Filter (`IsIgnoredEndgameAtlasNode`) & Waystone Brick Mods (`EvaluateWaystoneScore`)** -> Integrated into [`Poe2LootTriageEngine.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/Poe2LootTriageEngine.cs):
     - Filters out the `v0.11.0b` multi-floor/broken-transition nodes (`Sinkhole`, `The Molten Vault`, `The Silent Cave`, `Sprawling Jungle`, `Ruins of Kingsmarch`, `Monastery of the Keepers`, etc.) while allowing `Mire`, `Riverside`, `Blooming Field`, `Necropolis`, and `Sandspit`.
     - Detects `MaximumPlayerResistances`, `PenetrateElementalResistances`, `LifeAndEsRecovery`, `CooldownRecovery`, `TemporalChains`, and `Enfeeble` waystone brick mods.
  5. **Runeshape Named Boons (`ScoreRuneshapeRewardText`), Highlight Unstucker (`Keys.Z`), World Levers (`IsPriorityInteractiveMetadataOrName`) & Encounter Anchoring** -> Integrated into [`ForbiddenRitesBot.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/ForbiddenRitesBot.cs):
     - Scores top `v0.11.0b` Runeshape rewards (`Olroth's Boon`, `Vorana's Boon`, `Uhtred's Boon`, `Medved's Boon`, `Aldur's Legacy`, `Aldur's Saga`, `Perfect Chaos Orb`, `Perfect Exalted Orb`, `Astrid's Creativity`, `Serle's Triumph`, `Uhtred's Saga`, `Masterwork Rune`, `Celestial Alloy`, `Cadigan's Epiphany`, `Charging Rune`, `Vision Rune`).
     - Double-taps `Keys.Z` on loot attempt `3/4` to reset displaced 2D ground item labels.
     - Interacts with `AtlasPointDoodad` (boss skill books), `BossChainAnchor`, `FlowingMetal_StartButton`, `PrisonLever`, `TortureLever`, `DoorLever`, `CryptSecretDoorSwitch`, `LiftLower_Transition`, `BossPlatformLever`, `PrecursorBeaconEast`, `SummonDoryani`, `MirrorKalandraPrimer`, `SimulacrumEscalationShard`, and `SimulacrumEndMirror`.
     - Anchors stationary near active Runeshape/Expedition remnants, Farrow quest icons, locked Strongboxes, and active `RitualRune` altars while nearby monsters are alive.
  6. **ExiledBot 2 Discord (`1185938052389019769`) & `c4Luffy/exiled-bot-pickit-generator` (`v4.57.3`) Deep-Dive Integrations**:
     - **Archived Datasets**: `evidence/exiledbot2/c4Luffy-game_data.json` and `evidence/exiledbot2/c4Luffy-rare-stat-menu.txt` from [github.com/c4Luffy/exiled-bot-pickit-generator](https://github.com/c4Luffy/exiled-bot-pickit-generator).
     - **Unidentified-Premium Unique Jewel Protection (`IsStashUnidUnique` — `#eb2-general` / `#eb2-bug-report-forum` "Unid Stash Problem")**: Protects all Unidentified Unique Jewels (`Sapphire`, `Emerald`, `Ruby`, `Diamond`, `Time-Lost`, `Timeless` — `Voices`, `Megalomaniac`, `From Nothing`, `Against the Darkness`, `Heroic Tragedy`, `Prism of Belief`, `Controlled Metamorphosis`, `Grand Spectrum`). `AutoIdentifyAndEquipTask` NEVER uses a Scroll of Wisdom on them (preventing a 5,000+ Div loss on a 2-socket `Voices` roll), `TownVendorAndStashTask.ShouldStashItem` stashes them unidentified, and `ShouldVendorItem` never sells them.
     - **31 Drop-Only Exotic Crafting Bases (`ExoticCraftingBases`) & 4 Normal Chance Bases (`NormalChanceBases`)**: `Poe2LootTriageEngine.IsExoticOrChanceBase` loots, preserves (`KeepValuableGearOrUnique`), and stashes all 31 drop-only Exotic bases at ANY rarity (`Biostatic Ring`, `Breach Ring`, `Refined Breach Ring`, `Corona Amulet`, `Dusk`/`Gloam`/`Penumbra`/`Tenebrous` Amulets & Rings, `Grasping Ring`, `Oneiric Ring`, `Forking`/`Invoking`/`Sinew`/`Stalking Belt`, `Grasping Mail`, `Sacrificial Regalia`, etc.) plus `Rarity.Normal` `Utility Belt`, `Heavy Belt`, `Gold Ring`, and `Stellar Amulet`.
     - **Unpriced Pinnacle Keys, Breach Wombgifts, Reliquary Keys & Emergent Runes (`IsHighValueSpecialDrop`)**: Explicitly captures `Raven's Reflection` (Simulacrum Delirium pinnacle key not listed on `poe.ninja`), `An Audience with the King`, `Kulemak's Invitation`, `Call of the Shadows`, `Expedition Logbook`, `Simulacrum`, `Crisis Fragment`s, `Origin Core`/`Spark`/`Cradle`, `Reliquary Key`s, `Wombgift`s (`Banded`, `Lavish`, `Ornate`, `Signet`), `Splinter`s, and `Emergent` Runes (`Emergent Vigour`, `Emergent Possibility`, `Emergent Protection`, `Emergent Instinct`).
     - **Runeshape Click-Loop Guard & Checkpoint UI Interlock (`#eb2-bug-report-forum` `morik1` 2026-11-07 & `#eb2-releases` `v0.10.2`)**: `ExpeditionRuneshapeTask` closes `CheckPointUi` / `EscapeState` before interacting with Runeshape remnants and tracks per-remnant attempts (`_remnantAttempts[remnant.Id]`), blacklisting any remnant ID (`_completedOrBlacklistedRemnantIds`) after `CombineRunes()` or `6` attempts so `ExpeditionRuneshapeTask` and `ZoneExplorerTask` can never loop on a spent or bugged Runeshape rock.

---

## 15. October–November 2026 GitHub Ecosystem Discovery & `ForbiddenRitesSuite` Upgrades (Added 2026-11-09)

A live sweep of GitHub (`https://api.github.com/search/repositories` for `DreamPoeBot`, `poe2`, `exCore2`, `RunesOfAldur`, `AzmeriWisp`, `WellWise`, `RitualRollRanges`, `AutoExpedition`) identified 9 newly published or updated October–November 2026 repositories, 28 source/dataset files of which have been archived in `evidence/excore2` and integrated into `ForbiddenRitesSuite`:

1. **`bnc-anonymous/AutoExpedition` (`2026-10-29`, C#)**:
   - **Archived Files**: `evidence/excore2/autoexpedition-must-avoid-mods.cs`, `evidence/excore2/autoexpedition-tablet-mods.cs`, `evidence/excore2/autoexpedition-roll-recipes.cs`, `evidence/excore2/autoexpedition-weight-defaults.json`.
   - **Integrated into `ForbiddenRitesSuite`**:
     - `ExpeditionRuneshapeTask.MustAvoidExpeditionMods` & `HasMustAvoidExpeditionDownside` (blocking `ExpeditionRelicDownsideImmuneChaosDamage`, `ImmunePhysicalDamage`, `ImmuneToCurses`, `GrantNoFlaskCharges`, `RegenerateLifeEveryFourSeconds`).
     - Liquid Verisium rerolling (`remnant.CanReroll` + `remnant.Reroll()`) when a remnant has a build-bricking downside or low-tier recipe (`< 200`).
     - Multi-charge explosive chain planning via `LokiPoe.InstanceInfo.Expedition.TryCreatePlanner(out var planner)` + `planner.EvaluatePosition(pos)`.
     - Precursor Tablet scoring (`Poe2LootTriageEngine.EvaluatePrecursorTabletScore`) & 3-to-1 `ReforgingBenchUi` automation (`TownVendorAndStashTask.TryProcessReforgingBenchThreeToOneAsync`).
2. **`bnc-anonymous/RitualRollRanges` (`2026-11-05`, C#)**:
   - **Archived Files**: `evidence/excore2/ritualrollranges-Rolls.cs`, `evidence/excore2/ritualrollranges-RitualRolls.cs`, `evidence/excore2/ritualrollranges-RuleSet.cs`, `evidence/excore2/ritualrollranges-rules.json`.
   - **Integrated into `ForbiddenRitesSuite`**:
     - Zero-hover Unique Roll-Percentile Scorer (`Poe2LootTriageEngine.CalculateUniqueRollQualityPercent` & `EvaluateUniqueRollQualityFromRanges`) reading `ModAffix.Values` and `ModAffix.Stats[i].Min`/`Max` (with drawback inversion).
     - `TownVendorAndStashTask` automatically stashes (and never vendors) any Identified Unique rolling `>= 85%` (`isNearPerfect`).
     - `LootAndInteractTask.HandleRitualFavorsShopUiAsync` opens `ShowRitualRewardUi.OpenRitualRewardPannel()` when rituals are complete (`RitualsRemaining == 0 && Tributes >= 150`), inspects `RitualFavorsUi.InventoryControl`, and buys or defers high-value currency, Omens, `Audience with the King`, and `>= 85%` Uniques.
3. **`devklex/WellWise` (`2026-10-18`, C#)**:
   - **Archived Files**: `evidence/excore2/wellwise-WellOfSoulsTierResolver.cs`, `evidence/excore2/wellwise-WellWise.cs`, `evidence/excore2/wellwise-ItemClassMatcher.cs`.
   - **Integrated into `ForbiddenRitesSuite`**:
     - `Poe2LootTriageEngine.ScoreWellOfSoulsUnveilOption` scores unveiled/desecrated modifiers for Witch/Lich (`+Level of all Chaos/Spell/Minion Skills` > `Spirit` > `Movement Speed` > `Cast Speed / Chaos Damage / DoT` > `ES / Life / Chaos Res`) with numeric magnitude tie-breaking, and `LootAndInteractTask.HandleWellOfSoulsUnveilingUiAsync` handles `TheGenesisTreeUi` and `LokiPoe.ObjectManager.WellOfSouls`.
4. **`ParogDev/WhatsAnAzmeriWisp` (`2026-10-12`, C#) & `ParogDev/WhatsARoute` (`2026-10-08`)**:
   - **Archived Files**: `evidence/excore2/azmeriwisp-WispClassifier.cs`, `evidence/excore2/azmeriwisp-PossessionInfo.cs`, `evidence/excore2/azmeriwisp-DaemonInfo.cs`, `evidence/excore2/azmeriwisp-empower-stats.json`, `evidence/excore2/whatsaroute-route.json`.
   - **Integrated into `ForbiddenRitesSuite`**:
     - `ZoneExplorerTask.TryFindRoamingAzmeriWispEscortTarget` escorts free-roaming `TormentedSpiritofthe*` wisps within `65f` while ignoring riding possession daemons (`PossesedDaemon` / `PossessedDaemon`).
     - `ForbiddenRitesRoutine.GetAzmeriSpiritEmpowermentBonus` boosts target priority on `SpiritPossessed*` (`+55` + `+5` per `tormented_spirit_power` stack) and `SpiritTouched*` (`+25`) monsters while blacklisting `PossesedDaemon` from direct targeting.
5. **DPB2-Specific Repositories (`Nehludov76/DreamPoeBot_Wiki`, `SSJ4-dev/dpb-uiexplorer`, `afkhideout-cell/DreamPoeBot-Launcher`, `ets-public/ets-guide-dpb2`)**:
   - Archived the complete `1.7 MB` SDK documentation registry (`evidence/excore2/dpb2-wiki-registry.json`) from `Nehludov76/DreamPoeBot_Wiki`.
   - Replaced the paid/obfuscated `SSJ4-dev/dpb-uiexplorer` loader with a free, open C# `LocalUiAndEntityInspector` inside [`ForbiddenRitesBot.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/ForbiddenRitesBot.cs) (`DumpUiAndEntitySnapshotToJson` / `Message("DumpUiSnapshot")`), writing structured JSON snapshots of open UI panels and nearby entities to `Logs/UiSnapshots/`.





