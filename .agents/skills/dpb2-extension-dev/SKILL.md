---
name: dpb2-extension-dev
description: >-
  Develop, scaffold, compile, and validate C# extensions (IBot, IRoutine,
  IPlayerMover, IPlugin, ITask, JsonSettings, WPF UI) for DreamPoeBot2 (DPB2).
  Use when the user asks to create, edit, build, or debug a PoE2 bot, combat
  routine, player mover, plugin, or dpb2-academy-starter project.
---

# DPB2 C# Extension Development Skill (`dpb2-extension-dev`)

Use this skill whenever building or modifying DreamPoeBot2 (`DPB2`) extensions (`IBot`, `IRoutine`, `IPlayerMover`, `IPlugin`, `ITask`) in `<WORKSPACE_ROOT>`.

## 1. Zero-Dependency Compilation (`Compile-Dpb2Extension.ps1`)

Compile any `.csproj` or solution folder directly against `DPB2_Live/DreamPoeBot.dll` (`0.4.6.15+`) using `scripts/Compile-Dpb2Extension.ps1` (which uses the `.NET SDK` when installed or falls back to the bundled Roslyn `4.12.0` compiler):

```powershell
# Compile a single project (e.g., AcademyObserver)
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-extension-dev\scripts\Compile-Dpb2Extension.ps1" -ProjectPath "<WORKSPACE_ROOT>\dpb2-academy-starter\AcademyObserver"

# Compile all projects in ForbiddenRitesSuite
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-extension-dev\scripts\Compile-Dpb2Extension.ps1" -SolutionRoot "<WORKSPACE_ROOT>\ForbiddenRitesSuite"
```

- Default build target is `DPB2_Live` (`0.4.6.15+` native SDK baseline; legacy `extracted/DPB2_0.4.5.{104,106,107}` deploy targets are retired) and compiled `.dll`, `.cs`, and `.json` files are synced into `DPB2_Live/Plugins/<ExtensionName>/`.
- **Verified `0.4.6.15` SDK Signatures & Gotchas**:
  - `LokiPoe.InGameState.ReturnToShip()` and `ReturnToSurface()` return `bool` (no result enum).
  - `EncounterDisplayContainerElement.BreachChargeLevelPct` is `[Obsolete]` — use `BreachActiveBars[i].FillPct` (`decimal`/`double`) and `string BreachWaves`.
  - `LokiPoe.InGameState.EncounterDisplayUi` is a `static` class (cannot be stored in a local variable).
  - `LokiPoe.InstanceInfo.AtlasPassiveSkillIds` returns `List<uint>`; `PassiveSkillGraph` dictionary values are `ServerData.PassiveSkillGraphNode`.
  - `GameController.Instance?.Game?.IngameState` exposes `float CurFps`, `float CurFrameTime`, and `float CurLatency` (`LokiPoe.InstanceInfo` has no `IngameState` property).
  - `Inventory.CanFitItem(Vector2i)` takes `Vector2i` (no `(int, int)` overload).
  - Native convenience APIs: `Monster.IsMapBoss`, `DatWorldAreaWrapper.IsAbyssArea`, and `ObjectManager.TryGetObjects(out List<NetworkObject>)`.
- Use `-DpbDirectory` (not `-Dpb2Dir`) if overriding the DPB2 folder on `Compile-Dpb2Extension.ps1`.
- Pass `-p:SkipDeploy=true` to MSBuild (or `-NoDeploy` to `scripts/Verify-Dpb2Stack.ps1`) when compiling/verifying while `DreamPoeBot.exe` is running and locks `DPB2_Live/Plugins/`.
- **SDK & PowerShell 5.1 Gotchas**:
  - Use `LokiPoe.Me.EnergyShieldMax` (not `MaxEnergyShield`) and `using DreamPoeBot.Loki.Game.GameData;` for `Rarity`.
  - Use `LokiPoe.InstanceInfo.IsGamePaused` (public static wrapper around `IngameState.PausedGame`) and `LokiPoe.LocalData.WorldArea?.IsMyHideoutArea` (`0.4.5.107`) for pause/personal-hideout checks.
  - Windows PowerShell 5.1 lacks `ZLibStream`; use `System.IO.Compression.DeflateStream` (skipping the 2-byte `0x78` RFC 1950 zlib header) for PoB2 share-code scripts.
  - **Portable Workspace Paths**: Never hardcode `C:\Users\<user>\...` paths in C# or PowerShell. In `ForbiddenRitesBot`, use `WorkspacePathResolver.CombineWorkspace(...)` (checks `DPB2_WORKSPACE` env var or walks parent directories); in PowerShell scripts, derive paths from `$PSScriptRoot`.

## 2. Core DPB2 Extension Contracts & Templates

Read [`references/extension-contracts.md`](./references/extension-contracts.md) for complete copy-pasteable C# templates and lifecycle rules covering:
- **`IBot`** (`Coroutine` loop + `PluginManager.EnabledPlugins` / `RoutineManager.Current` / `PlayerMoverManager.Current` forwarding, or `TaskManager` pipeline)
- **`IRoutine`** (`Logic("hook_combat", ...)` and `SkillBarHud.Slot(slot)` / `UseAt`)
- **`IPlayerMover`** (`ExilePather.FindPath(ref PathCommand)` and `PlayerMoverInstance.MoveTowards(Vector2i)`)
- **`IPlugin`** (explicit implementation of `IPlugin`, `ITickEvents`, `IStartStopEvents`, `IEnableable`, `IUrlProvider`)
- **`ITask`** (`TaskManager` ordered async/coroutine tasks returning `true` when handled or `false` to pass to next task)
- **`JsonSettings`** (`GetConfigurationPath` persistence in `Settings/<Profile>/<Name>.json` + WPF `UserControl` binding)

## 3. Path of Exile 2 Native `InGameState` UI Surfaces

Always use PoE2-native UI wrappers under `LokiPoe.InGameState` (never legacy PoE1 patterns):
- **`CheckPointUi`**: Intra-area checkpoint fast-travel (`IsOpened`, `Checkpoints`, `TakeCheckpoint`).
- **`SkillGemPanelUi`**: Equipped active/support gem sockets in the `'G'` menu.
- **`SkillGemcuttingUi` & `RewardUi`**: For `RewardUi.InventoryControls`, inspect `ctrl.Inventory?.Items` first and guard `ctrl.HasCustomTabOverride` before touching `ctrl.CustomTabItem` to avoid `NullReferenceException`. For `Uncut Skill Gem` / `Uncut Support Gem` / `Uncut Spirit Gem`, open `InventoryUi`, right-click the uncut gem to open `SkillGemcuttingUi`, call `SelectDisplayFilter("All Gems")` if needed, call `SelectGem(entry)` + `EngraveSelectedGem()`, pick up the cut gem (`Class == "Active Skill Gem"`), and call `SkillGemPanelUi.InventoryControl.PlaceCursorInto(false, true)` followed by `SkillBarHud.SetSlot(slot, skill)`.
- **Campaign `AreaTransition` & In-Zone NPC Interaction**: Always filter town NPCs and `AreaTransition`s by `IsTargetable == true`, and pass `holdCtrl: false` (`await Coroutines.InteractWith(transition, false)`) so `InstanceManagerUi` never blocks zone entry. In combat zones, approach `FarrowEncounterMarker2` / `Expedition2EncounterQuest` and interact with targetable in-zone NPCs (`Farrow`, `Una`, `Alva`).
- **Permanent Campaign Quest Consumables (`/us/Passive_skill#QuestStats` — 104 Rewards)**: Automatically right-click (`InventoryControl_Main.UseItem`) permanent stat/book quest items in inventory (`Book of Specialisation` for `+2` Weapon Set Passive Points, `SpiritDraught` / `Gemcrust Skull` for `+30/+40 Spirit`, `Beira's/Blackjaw's/Candlemass` organs for permanent Resistances/Life, and `Act 4 Tattoos`), and handle choice altars (`Valley of the Titans` Medallion `+1 Charm Slot`, `The Venom Crypts` Servi Draughts, `Act 4` Kaom/Rakiata Totems, `Interlude` 7 Sekhema Boons).
- **Endgame Pinnacle & Trial Matrices (`/us/The_Burning_Monolith`, `/us/Trial_of_the_Sekhemas`, `/us/The_Trial_of_Chaos`)**: Reference [`knowledgebase/07-poe2db-complete-encyclopedia-deep-dive.md`]() for the 3 Citadel Crisis/Calamity fragments (`Count Geonor` Blue, `Jamanra` Orange, `Doryani` Red), Sekhema 4-floor bosses & 12 Relic Inventory `(PosX, PosY)` unlock coordinates, and Trial of Chaos room lengths (`Level 1=4`, `60=7`, `75=10`).
- **Multi-Origin Breadcrumb Exploration & Raycast-Gated Movers**: In `IPlayerMover.MoveTowards`, only skip `Path[0]` to `Path[1]` when `ExilePather.Raycast(myPos, Path[1], out _)` is clear. In `ZoneExplorerTask`, record visited breadcrumbs (`_visitedPositions`), exclude backward town transitions, and pivot grid generation across outermost frontier breadcrumbs when local rings around `myPos` have `0` unvisited nodes.
- **`CurrencyExchangeUi`**: Faustus automated currency exchange (`MarketRatio`, gold fees, buy/sell orders).
- **`StashUi.FragmentTab.Tablets` & `Trials`**: Waystone Precursor Tablets and Trial keys.
- **`StashUi.RelicTab` & `GuildStashUi.RelicTab`**: Personal & guild Relic tabs (always reacquire `InventoryControl` after tab/category/page changes; treat `ItemCount == null` as unavailable).
- **`TrialOfSeckhemasMapUi`, `RelicAltarUi`, `VaalTempleConsoleUi`, `ReforgingBenchUi`, `DisenchantUi`**: Endgame trial and crafting interfaces.
- **`RuneshapeConbinationsUi.Recipes`**: Always score enabled recipes (`r.IsEnabled`) by `r.Reward` / `r.RewardInfo?.GenericItem` / `r.RewardInfo?.GemLevel` (`OrderByDescending(ScoreRuneshapeRecipe).FirstOrDefault()`) rather than picking `FirstOrDefault(r => r.IsEnabled)`.
- **Multi-Archetype Combat & Ultrawide Support**: `ForbiddenRitesRoutine` supports `Melee`, `Bow`, `Crossbow`, `Quarterstaff`, `Caster`, and `Minion` via `GenericBuildRotationPlan` / `SelectGenericRotationAction` (with `BuildProfiles/Ranger_LightningArrow_Deadeye.json`, `Monk_TempestFlurry_Invoker.json`, `Warrior_Sunder_Titan.json`, and `Mercenary_Crossbow_Witchhunter.json`). `ForbiddenRitesMover` / `Humanizer` include `ViewportClickNormalizer` for `21:9`/`32:9` click-offset clamping, and `WaystoneManager` enforces `EnableLethalWaystoneModGuard = true` by default.

## 3.1 Spatial & Tactical Awareness (`POE2Radar` Integration Patterns)

- **Full-Map Pre-Exploration Tile Landmarks (`LokiPoe.TerrainData.TdtEntries` / `TgtEntries`)**:
  - Each terrain tile is `23 x 23` grid cells (`myPos.X / 23, myPos.Y / 23`).
  - Inspect `entry.TgtName` and `entry.TgtDetail` across `LokiPoe.TerrainData.TdtEntries` and `TgtEntries` once per `AreaHash`, normalize `.tdtx` -> `.tdt` and strip `:x-y:y` suffixes, match against `CustomLandmarks.json` (`evidence/poe2radar/CustomLandmarks.json`), group matching `(tx, ty)` cells with Chebyshev BFS (`gap = 2`), and convert cluster centroids (`avgTx * 23, avgTy * 23`) to walkable `Vector2i` waypoints via `ExilePather.FastWalkablePositionFor`.
- **Out-of-Bubble `SleepingObjects` POI Tracking**:
  - Query `LokiPoe.ObjectManager.SleepingObjects` for static encounters outside the ~150-unit network bubble (`AbyssCrack`, `AbyssFinalNodeBase`, `StrongBoxes`, `Expedition2Encounter`, `AreaTransition`) and skip completed POIs where `Components.StateMachineComponent.StageStates` has `activated`, `is_activated`, `used`, `completed`, or `opened >= 1`.
- **Combat Immunity & Daemon Filtering (`ForbiddenRitesRoutine`)**:
  - In addition to `m.CannotDie`, `m.IsHidden`, and `m.IsImprisoned`, check `m.GetStat((StatTypeGGG)136) > 0` (`base_cannot_be_damaged`), `m.GetStat((StatTypeGGG)871) > 0`, `m.GetStat((StatTypeGGG)18186) > 0`, and `m.GetStat((StatTypeGGG)18189) > 0` (`cannot_be_damaged`), plus the 22 `POE2Radar` `JunkFilter.cs` metadata substrings (`monstermods`, `essencemoddaemons`, `tormentedspirits`, `/daemon/`, `/clone/`, `playersummoned`, `bossroomminimapicon`, `/runemarked`).
- **REA `inspect_managed_members` Nested Type Lookup Note**:
  - When inspecting nested types inside `DreamPoeBot.dll` (e.g. `LokiPoe.TerrainDataEntry`, `LokiPoe.InGameState.RuneshapeConbinationsUi.RuneshapeRecipe`), pass the bare nested type name (`"TerrainDataEntry"`, `"RuneshapeRecipe"`, `"RewardDettails"`) in `type_names` rather than `+` or `.` qualified enclosing paths.

## 3.2 Official DPB2 Developer Tools & Expedition Solver Architecture

The full source code for the 4 official DPB2 developer tools is maintained in `discord-debug-plugins/sources/`:
- **Build Command**:
  ```powershell
  dotnet build "discord-debug-plugins/sources/<PluginName>/plg_<PluginName>.csproj" -c Release "-p:Dpb2Dir=extracted/DPB2_0.4.5.105"
  ```
- **Automated Expedition Solver (`RenderExpedition.cs` & `ExpeditionFiveCharges.cs`)**:
  - `LokiPoe.InstanceInfo.Expedition.TryGetSnapshot(out var snapshot)`: Inspects `CurrentEncounter`, `MaxPlacementDistance`, `ChainStartPosition`, and `PlacedExplosives`.
  - `LokiPoe.InstanceInfo.Expedition.TryCreatePlanner(out var planner)`: Validates proposed positions with `planner.EvaluatePosition(target)` (`CanPlace`, `Failure`, `Path`, `PathLength`).
  - **Placement Input Loop**:
    1. Verify `ExplosivePlacementUi.IsPlacementActive` (toggle with `ExplosivePlacementUi.TogglePlacement()`).
    2. Move cursor with `LokiPoe.Input.MoveMouseToWorldPos("Expedition", target)`.
    3. Verify indicator preview: `var ind = LokiPoe.ObjectManager.GetExpeditionPlacementIndicator();` and check `ind != null && ind.IsMarkerEnabled && planner.EvaluatePosition(ind.Position).CanPlace`.
    4. Send click via `LokiPoe.Input.ClickLMB()`.
    5. Await increment in `snapshot.CurrentEncounter.PlacedExplosives.Count` before progressing.
- **UI Property Discovery (`UIScrapperPlugin`)**:
  - Use `UIScrapperPlugin.FindCorrespondingProperty(address)` to reflect over `LokiPoe.InGameState.IngameUi` properties and identify the exact property name corresponding to any onscreen element address.
- **In-Memory Roslyn Execution (`DevTab`)**:
  - Use the `Dev_ExecuteDN8` pattern (`CSharpCompilation.Create` + `compilation.Emit(ms)` + `Assembly.Load`) to compile and execute dynamic C# logic without restarting DPB2.
- **Production Architecture References (ExPlugins Suite Specs)**:
  - Reference `evidence/explugins/explugins-poe2-complete-specs.json` for 15 production-tested PoE2 plugin architectures, including 3-tier merchant repricing ladders (`60m -> -25%`, `120m -> -10%`, `240m -> -10%`), stash stock-cap limits for 8 tablet types and 16 waystone tiers, ritual altar totem sustain loops, and 6-mode atlas navigation (`CleansedFocus`, `Exploration`, `BiomeFocus`, `BossRush`, `GrandExpeditionFocus`, `UberRitualFocus`).

## 4. Mandatory Verification Checklist Before Delivering Code

1. **No Blocking Waits**: Verify there are zero calls to `Thread.Sleep` or `Task.Run` in bot/routine/mover/plugin ticks. Use `await Coroutine.Yield()` or `WaitTimer`.
2. **State Guards**: Verify `LokiPoe.IsInGame && LokiPoe.Me != null` is checked before reading `LokiPoe.Me` or `LokiPoe.InGameState` properties.
3. **Hook Ownership & Key Cleanup**: Only `IBot` calls `LokiPoe.ProcessHookManager.Enable()` / `Disable()`. Verify `LokiPoe.ProcessHookManager.IsEnabled` is checked before sending skill or movement inputs, and always call `LokiPoe.ProcessHookManager.ClearAllKeyStates()` (and `LokiPoe.Input.ReleaseAllKeys()`) inside `Stop()` / `finally` blocks before `Disable()`.
4. **Compile Verification**: Always run [`scripts/Compile-Dpb2Extension.ps1`](./scripts/Compile-Dpb2Extension.ps1) to prove zero compiler errors against `DreamPoeBot.dll`.


## Humanization Helper (`ForbiddenRitesBot.Humanizer`)
- Use `ForbiddenRitesBot.Humanizer` (`ForbiddenRitesSuite/ForbiddenRitesBot/Humanizer.cs`) instead of fixed `Coroutine.Sleep(...)` constants or instant `MouseManager` center-clicks:
  - `GaussianSleepAsync` / `SleepRangeAsync` (cooperative `Coroutine.Sleep`, never `Thread.Sleep`).
  - `HumanClickLmbAsync(x, y, jitterPx)` (4–8 step curved WindMouse/Bezier glide + pixel jitter + post-click hold).
  - `JitterFloat` / `JitterInt` (for flask, `ThreatSense`, and combat distance thresholds).
  - `HideoutMicroBreakTracker` (5–20s hideout micro-breaks every 15–30 minutes).
- `ForbiddenRitesRoutine` and `ForbiddenRitesMover` do not reference `ForbiddenRitesBot` and use `LokiPoe.Random` + `Stopwatch` directly.
