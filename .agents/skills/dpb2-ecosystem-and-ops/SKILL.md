---
name: dpb2-ecosystem-and-ops
description: >-
  Orchestrate DreamPoeBot2 (DPB2) CLI launches (27 flags and 12 exit codes),
  multi-client sandboxing (MultiABF / Sandboxie Plus), anti-cheat humanized
  input math, live MCP evaluation bridges (DPBMcpEval), and third-party PoE2
  tools (POE2Radar, POE2GPS, exiledb, poe2-datconverter, ExPlugins,
  Philtomation). Use when configuring bot launches, watchdogs, external PoE2
  tools, opsec, or tracking upstream PoE2 repositories.
---

# DPB2 Ecosystem, CLI Orchestration & Operational Security Skill (`dpb2-ecosystem-and-ops`)

Use this skill whenever configuring `DreamPoeBot.exe` command-line launches, building process watchdogs, integrating third-party Path of Exile 2 (`PoE2`) tools/radars/MCP bridges, or auditing upstream PoE2 repositories.

## 1. Automated Ecosystem & Upstream Repository Tracker (`Verify-Dpb2Ecosystem.ps1`)

Run [`scripts/Verify-Dpb2Ecosystem.ps1`](./scripts/Verify-Dpb2Ecosystem.ps1) to check the latest commits/releases across tracked PoE2 GitHub repositories (`Sikaka/POE2Radar`, `rushtothesun/DPBMcpEval`, `jchantrell/exiledb`, `LocalIdentity/poe2-datconverter`, `Gordin/GameHelper2`, `firerister-ops/MultiABF-Releases`), verify documented URLs, or validate a `DreamPoeBot.exe` CLI command line against the 27 supported flags:

```powershell
# Check upstream GitHub repositories for latest PoE2 commits & releases
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-ecosystem-and-ops\scripts\Verify-Dpb2Ecosystem.ps1" -CheckUpstreamRepos

# Run zero-token session watchdog during testing (exits only on exception, stuck, or area milestone)
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\scripts\Watch-Dpb2Session.ps1" -TimeoutSeconds 300

# Validate a DreamPoeBot.exe CLI launch string against the 27 official flags
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-ecosystem-and-ops\scripts\Verify-Dpb2Ecosystem.ps1" -ValidateCli "--pid:4512 --global_override:Profile1.json --bot:AcademyBot --routine:AcademyRoutine --mover:AcademyMover --autostart --silent --softwarerendering"

# Audit all URLs in knowledgebase/04-dpb2-poe2-tools-and-ecosystem.md
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-ecosystem-and-ops\scripts\Verify-Dpb2Ecosystem.ps1" -AuditKnowledgebaseUrls
```

## 2. Reference Documentation & Runbooks

1. **`knowledgebase/04-dpb2-poe2-tools-and-ecosystem.md`** — Fast lookup for all 27 CLI flags, 12 `ApplicationExitCodes`, `ProcessHookManager` lease protocol, `POE2Radar` AOB pointer chain, commercial plugins (`ExPlugins`, `Philtomation`, `Auto Merchant`), and `PoE1`-quarantined exclusions.
2. **`knowledgebase/06-poe2-data-portals-crafting-and-economy-tools.md`** — Live endpoints and architectures for **`poe.ninja` PoE2 Exchange API**, **`PathOfTrading` (`data.aurecueil.uk`)**, **`exiledwealth-scanner`**, **`RePoE PoE2`**, **`PoE2DB`**, **`Craft of Exile PoE2`**, **`poe2.re`**, and **`renlys.tools`**.
3. **`reports/04-dpb2-poe2-external-ecosystem-and-tools.md`** — Full 33-tool master matrix, architectural deep-dive, and developer ecosystem taxonomy.
4. **[`references/multi-client-and-opsec.md`](./references/multi-client-and-opsec.md)** — Operational runbook for headless VPS/multi-client CLI profiles, watchdog exit-code state machines, cubic Bézier + Fitts' law mouse trajectory math, Currency Exchange guardrails, and `DPBMcpEval` (`http://localhost:5100/mcp`) live REPL integration.
5. **`evidence/excore2`** — Curated open-source PoE2 C#/JSON datasets extracted from `exCore2` (`radar-targets.json`, `exilecampaigns2-route.json`, `threatsense-effect-rules.json`, `reagent-custom-ailments.json`, `runes-of-aldur-recipes.json`, `mapmodhelper-waystone-data.json`), `ExileCore2-freepreview1.0` (`excore2-freepreview1.0-stat_descriptions.json`, `atlas_stat_descriptions.json`, `expedition_relic_stat_descriptions.json`, `mechanics-cil.json`, `offsets-and-patterns.json`), `bnc-anonymous/AutoExpedition` (`autoexpedition-*.cs`), `bnc-anonymous/RitualRollRanges` (`ritualrollranges-*.cs`), `devklex/WellWise` (`wellwise-*.cs`), `ParogDev/WhatsAnAzmeriWisp` (`azmeriwisp-*.cs`), `ParogDev/WhatsARoute` (`whatsaroute-*.json`), and `Nehludov76/DreamPoeBot_Wiki` (`dpb2-wiki-registry.json`).
6. **Built-in Local UI & Entity Inspector (`LocalUiAndEntityInspector`)**: Replaces the paid `SSJ4-dev/dpb-uiexplorer` loader by dumping open UI panels and nearby entities (with `StateMachineComponent.StageStates`) to `Logs/UiSnapshots/` via `LocalUiAndEntityInspector.DumpUiAndEntitySnapshotToJson(reason)` or `BotManager.Current.Message(new Message("DumpUiSnapshot", null, "reason"))`.
7. **ExileData Keyless Static CDN (`https://data.exiledata.dev`)**: Prefer the unauthenticated static CDN (`index.json`, `{game}/{patch}/manifest.json`, `poe2/latest/<file>.min.json`, `pob_tree/`) over `api.exiledata.dev` (`/v1` requires a manual key and only serves `bases` in `0.2.0` preview). Use `manifest.json` SHA-256 hashes and `x-exiledata-patch` headers to detect and pin PoE2 patch data updates.

## 3. `.NET 10` `McpEval` Live Execution & Hook Rules (`DPB2 0.4.5.104+`)

- **Roslyn `.NET 10` Bridge (`DPBMcpEval`)**: `DPBMcpEval` is compiled against `net10.0-windows` using `Microsoft.CodeAnalysis.CSharp.CSharpCompilation` (replacing `.NET 4.8` `CSharpCodeGenerator`) and deployed to `DPB2_Live\Plugins\McpEval\McpEval.dll`. Invoke via JSON-RPC `POST http://localhost:5100/mcp` with `method: "tools/call"`, `params.name: "execute"`, and `params.arguments.code` containing `public class Script { public static object Execute() { ... } }`.
- **`McpEval.dll` Sync & `LocalPlayer` Vitals/XP Properties**: `Compile-Dpb2Extension.ps1 -ProjectPath "DPBMcpEval\McpEval.csproj"` outputs to `DPBMcpEval\bin\Release\net10.0-windows\McpEval.dll` without auto-syncing; copy `McpEval.dll` and `McpHttpServer.cs` to `DPB2_Live\Plugins\McpEval\` before restarting DPB2. Note that `LocalPlayer` exposes `EnergyShieldMax` (never `MaxEnergyShield`), `MaxHealth`, `MaxMana`, `Level`, `Experience`, `ExperienceGainedThisLevel`, `ExperienceLeftThisLevel`, and `ExperiencePercent`.
- **Interactive Hook Constraint (`InjectionFailed (10)`)**: `SoftMagic.dll` requires an interactive desktop session token to inject into `PathOfExile.exe`; never launch `DreamPoeBot.exe` from a headless background shell. If `DreamPoeBot.exe` crashes abruptly while attached, `PathOfExile.exe` must be restarted before re-attaching.
- **Live Economy, Currency Exchange & Trade Rate-Limit Integrations**:
  - **`poe.ninja` PoE2 Exchange API**: `GET https://poe.ninja/poe2/api/economy/exchange/current/overview?league={League}&type={Type}` across 13 active categories (`Currency`, `Fragments`, `Runes`, `SoulCores`, `Idols`, `UncutGems`, `LineageSupportGems`, `Essences`, `Ritual`, `Delirium`, `Breach`, `Expedition`, `Abyss`).
  - **`PathOfTrading` Public R2 Currency Matrix**: `GET https://data.aurecueil.uk/index.json` and `GET https://data.aurecueil.uk/poe2/current.json` (hourly 10-tuple `[have, want, via, tsIdx, buyH, buyW, sellH, sellW, volH, volW]` providing bid/ask spreads and volume for `CurrencyExchangeUi`).
  - **GGG `/api/trade2` 5-Window Rate Limiter**: Enforce `Account (8:5s)` and `IP (12:4s, 16:12s, 50:300s, 1000:21600s)` sliding token buckets with phantom-hit detection (`Aurecueil/PathOfTrading` `limiter.rs`) on all automated trade queries.

## 4. `Dpb2Supervisor.App` (`http://localhost:5150`) Interactive Restart & Telemetry

When `Dpb2Supervisor.App` is running in the user's interactive Desktop session, use its REST API to inspect state and restart `DreamPoeBot.exe` cleanly after compiling new `ForbiddenRitesSuite` DLLs (preserving the interactive `SoftMagic.dll` session token):

```powershell
# Check supervisor, PoE2, DPB2, active log file, and live bot snapshot
Invoke-RestMethod -Uri "http://localhost:5150/api/status" | ConvertTo-Json -Depth 3

# Restart DreamPoeBot.exe to load newly compiled plugin/routine/mover DLLs
Invoke-RestMethod -Method Post -Uri "http://localhost:5150/api/control/restart-dpb2"

# Other lifecycle actions: start | stop | restart-all | pause | resume
```

- **Session Tracker Endpoints**: `Dpb2Supervisor.App` aggregates `/health` (`DPBMcpEval`) and `http://127.0.0.1:17889/api/session-stats` (`MarketBridgeService`) into `SessionTracker` (XP/h, Farming/Market/Combined Profit/h, Gold/h, Zones/h, Recent Drops). Reset via `POST http://localhost:5150/api/session/reset`.
- **Live Build Lock & `wwwroot` Cache-Busting**: While `Dpb2Supervisor.App.exe` is running, `-c Release` fails with `MSB3027` (`Dpb2Supervisor.Core.dll` locked). Verify edits with `-c Debug`, and ask the user to exit the tray app before `-c Release` (preserving the interactive desktop session token). When editing `wwwroot/app.js` or `styles.css`, always bump `?v=...` in `wwwroot/index.html` and copy `wwwroot/` to `bin\Release\net10.0-windows\wwwroot\` for immediate browser refresh.

## 5. Anti-Loop Watchdog, Fast Rebuild-Restart & Spacebar Sprint

- **In-Bot Circuit Breaker (`LoopWatchdog.cs`)**: Auto-stops `BotManager` on `ZONE_PINGPONG` (`>=4` transitions in `45s`), `ACTION_SPAM` (`>=4–5` repeats in `15–18s`), `EXPLORE_STUCK` (`>=6` timeouts), or `STATIONARY_STALL` (`>=28s` with no hostile within `120f`).
- **Zero-Token Sentinel (`scripts/Watch-Dpb2Session.ps1`)**: Wakes immediately on `[LOOP_BREAKER]`, `FailedUiOp` repeats, `>=4` explore timeouts, `18s` position stall, death, or area change.
- **One-Command Rebuild & Restart (`scripts/Invoke-Dpb2RebuildRestart.ps1`)**: Compiles `ForbiddenRitesSuite` (`0` errors), calls `POST http://127.0.0.1:5150/api/control/restart-dpb2`, and waits for `processHookEnabled && botRunning`.
- **PoE2 Spacebar Sprint (`ForbiddenRitesMover.cs`)**: Must send **both** `ProcessHookManager.SetKeyState(Keys.Space, -32768)` and `LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, false)` (`WM_KEYDOWN`), gated by `_currentCmd.End` distance (`25f..55f` hysteresis), and release with `SetKeyState(0)` + `SimulateKeyEvent(..., false, false, true)`.

## 6. PoE2 Radar Visibility Boundaries & `GameHelper2 v2.9.0` / `POE2GPS` Reference

- **Client-Visible Zone-Wide (On Zone Entry):**
  - `TerrainStruct` (`TotalTiles`, `TileDetailsPtr` -> `.tdt` `TgtPath`, 4-layer nibble-packed `GridWalkableData`) exposes 100% of walkable terrain and static boss/exit/room landmarks immediately on zone load.
  - `AreaLoadedFilesDictionary` (`PreloadAlert`) reveals preloaded boss/league assets on zone entry without coordinates.
  - `AtlasMapNode.Stats` and `Influence` persist in memory on fogged/off-screen Atlas nodes even when UI badge children are culled.
  - `RenderItemComponent.ResourcePath` (`RenderArt`) identifies Unidentified Uniques within the bubble without hovering.
- **Server-Restricted (Cannot Be Seen Across Full Map):**
  - Unvisited live entities (`AwakeEntities`/`SleepingEntities`: monsters, rare mods, chests, shrines, ground drops, Runeshape monoliths, Azmeri wisps, Wildwood fuel/bombs) do **not** exist in client memory outside the server's `~150`-grid Network Bubble (`~1,630` world units).
  - Unrevealed Trial of the Sekhemas node-to-room links (under *Burden of Leadership* / Smoke afflictions) and unrevealed Ritual `HiddenItem` slots remain server-side until unlocked.
- **Upstream References (Never Co-Run with `DreamPoeBot.exe`):**
  - **`Gordin/GameHelper2` (`v2.9.0`, `0.5.5g`):** Open-source `.NET 10` reference for `Atlas2` Rite of the Nameless (`Mesa`, `Bluff`, `Alpine Ridge`, `Sinking Spire` tower exclusions), `PlayerBuffBar` `Actor` deployed-entity tracking, and `LootValue` (`10s` timeout + `poe2scout`↔`poe.ninja` failover).
  - **`POE2GPS` (`v0.19.6`, MIT):** Strictly read-only fork of `POE2Radar` (`PROCESS_VM_READ` only, `L3`/`R3` controller nav, `/map` LAN view).
  - **`IgorBabayan/exile-lens` (`MIT`, `.NET 10`):** Numeric `WarnAt`/`DangerAt` Waystone danger thresholds (ported to `WaystoneDangerThresholds.cs`) and versioned `RewardRules` (Gold vs. Disenchant vs. Salvage).
  - **`poe2scout/poe2scout` (`MIT`, C#):** Official backend & API schemas for `poe2scout.com`.
  - **`meloman766/poe2-campaign-helper-regex` (C#):** Verified `BonusTable.cs` checklist of Acts 1–4 permanent campaign rewards.
  - **`juddisjudd/ggpk-explorer` (Rust):** Patch-day GGPK & PoE2 Bundle extractor for refreshing `.datc64` tables locally.
  - **`firerister-ops/PoE2Quest` (`beta` branch, C#):** 6-act PoE2 1.0 campaign quest-routing overlay built on `POE2Radar.Core`, featuring declarative `campaign.csv` / `objectives.csv` selectors (including Acts 5–6 `G5_*`/`G6_*` `.tdt` tiles & entities) and an offline `tests/Replay/` terrain-snapshot harness.
  - **`firerister-ops/POE2Radar` (`v0.19.2`, C#):** PoE2 1.0 fork of `Sikaka/POE2Radar` with updated `Poe2Offsets.cs`, `Poe2Atlas.cs`, `Poe2Runeforge.cs`, and 91-area `CustomLandmarks.json` (including `P1_*`–`P3_*` Interludes).
  - **`firerister-ops/MultiABF-Releases` (`v1.0.69`):** Direct-mode multi-client isolator with private per-profile DPB2 folders, Local HTTP API (`:17841/api/v1` via `scripts/Invoke-MultiAbfApi.ps1`), and native read-only stdio MCP (`multiabf_initialize`, `multiabf_profiles_list`, `multiabf_windows_list`; requires elevated host due to `v1.0.61` `requireAdministrator` manifest). See `.agents/rules/multiabf-team-ops.md`.


## UK Play/Sleep Scheduler (`Dpb2Supervisor`)
- `Dpb2Supervisor.Core.Scheduling.PlayScheduler` uses `GMT Standard Time` (`Europe/London`) with randomized non-exact boundaries, weekday vs. Friday/weekend extended hours, mid-session breaks, and overnight sleep.
- `SupervisorHostedService` gates bot lifecycle on `PlayScheduler` (`StopBotAsync` on `Break`, `StopAllAsync` on `Sleeping`, `StartBotAsync`/`RestartAllAsync` on `Playing`, suppressing auto-healing during `Break`/`Sleeping`).
- HTTP API endpoints on `http://localhost:5150`:
  - `GET /api/schedule`
  - `POST /api/schedule/override` (`Auto` / `ForcePlay` / `ForceSleep`)
  - `POST /api/schedule/reroll`
