---
trigger: model_decision
description: MultiABF v1.0.69+ multi-client orchestration, native MCP server (multiabf), Local HTTP API (:17841/api/v1), dual PoE2 INI sync, autonomous DPB2 hot-reload, PartyFollowLeader guardrails, and PC RAM/VRAM/Commit monitoring.
---

# MultiABF Multi-Client Team Operations & Stack Rules

## 1. MultiABF Control Surfaces (`v1.0.69+`)
- **Native Stdio MCP (`multiabf`):** Registered in `~/.gemini/config/mcp_config.json` (`C:\Tools\MultiABF.exe --agent-mcp --data-directory %LOCALAPPDATA%\MultiABF\data --client Antigravity`).
  - Read-only scope: `multiabf_initialize`, `multiabf_profiles_list`, `multiabf_windows_list`.
  - **Elevation requirement (`Win32 740`):** `MultiABF.exe` carries `requireAdministrator` (`v1.0.61+`). Antigravity must run as Administrator for stdio MCP to spawn cleanly.
- **Local HTTP API (`http://127.0.0.1:17841/api/v1`):** Use `scripts/Invoke-MultiAbfApi.ps1` (reads `X-MultiClient-Token` at runtime from `%LOCALAPPDATA%\MultiABF\data\api.token`; **never** echo/hardcode the token).
  - Documented actions: `health`, `slots`, `instances`, `metrics`, `launches`, `start-profile`, `stop-profile`, `start-dpb`.
  - **GUI-only gaps:** No `POST /slots` (profile creation/deletion is GUI-only) and no standalone `dpb/stop` endpoint.
- **Known `v1.0.69` behavior:** `v1.0.65` auto-recovers `identity_firmware_source_changed`; `v1.0.66` keeps a redacted local SMBIOS baseline; `v1.0.69` logs `7475` DPB2 stop reasons + heartbeat counters.

## 2. Profile & Config Invariants
- **CPU Cap Quirk:** MultiABF applies **Resources → CPU, %** (`cpuRatePercent: 50`) even when *Limit CPU* is unchecked. Always verify **`cpuRatePercent: 100`**.
- **Copied Profiles:** Copying a profile carries over `Settings\<Profile>\`, **not** custom plugin DLLs (e.g., `SquirechairRoutine`) or `BuildProfiles\*.json`. Always sync plugins via `scripts/Sync-TradeMulePlugins.ps1` (or matching profile path).
- **Dual PoE2 INI Paths:** Every Direct slot maintains **two** `poe2_production_Config.ini` files — update **both** (`profiles\ABF_Direct_*\` AND `direct-profiles\<slotIdNoDashes>\`):
  - Recommended baseline: `renderer_type=Vulkan`, `1280×720` Windowed (`16:9`), `framerate_limit=30`, `foreground_fps=30`, `background_framerate_limit=15`, `background_fps=15`, `master_volume2=false`, `mute_in_background=true`, `channel_count=low`.
- **Unique Ports Per Slot (Non-Overlapping Map):** Assign unique `McpEval.json` ports and `ForbiddenRitesBot.json` `MarketBridgePort` values (`0` disables HTTP listener) and never squat on companion-app ports:
  - Companion / Host apps (reserved): `:5150` (`Dpb2Supervisor`), `:7315` (`PoB Redux MCP`), `:17841` (`MultiABF Local API`), `:17890` (`ForbiddenRitesMarketApp` `LocalTradeProxyServer`).
  - Slot 1 (`ExcelWitchMe2`, `2228ebbe-6801-4abb-9421-885d0176642f`): `McpEvalPort: 5100`, `MarketBridgePort: 17889`. *(Original slot `88cf1147-...` was deleted after MultiABF `direct_identity_cpu_game_mismatch`.)*
  - Slot 2 (`TradeMule`, `65502026-2357-41e6-9162-d413aa8b5f81`): `McpEvalPort: 5101`, `MarketBridgePort: 17892`.
  - Additional slots: `McpEvalPort: 5102+`, `MarketBridgePort: 17893+`.
- **Client Resolution Watchdog (`1280×720`):** Run `scripts/Watch-ClientResolution.ps1 -IntervalSeconds 30` to enforce `1280×720` on MultiABF-managed `PathOfExile` PIDs via `SetWindowPos` (`SWP_NOZORDER | SWP_NOACTIVATE`).
- **`McpEval` Roslyn `execute` Contract:** `execute` expects `public class Script { public static string Execute() { ... } }` (not top-level statements).
- **Direct-Profile Item Filters (`Sync-ItemFilters.ps1`):** MultiABF Direct slots redirect PoE2's Documents folder to `%LOCALAPPDATA%\MultiABF\data\direct-profiles\<slotIdNoDashes>\Documents\My Games\Path of Exile 2\`. `scripts/Sync-ItemFilters.ps1` automatically syncs `ItemFilters/*.filter` to both `%USERPROFILE%\Documents\My Games\Path of Exile 2` and all existing MultiABF `direct-profiles` (pass `-SkipMultiAbf` to skip).
- **JsonSettings Flush-on-Exit Trap:** When changing `Settings\<Profile>\ForbiddenRitesBot.json` (e.g., `MarketBridgePort`) or `McpEval.json`, **fully exit `DreamPoeBot.exe`** (not just clicking Stop/Restart inside DPB2); otherwise DPB2 keeps its cached in-memory `JsonSettings` and overwrites the file on stop/exit.
- **Verify Live Slot → Character Mapping:** Never assume `slots\slot-1` = Main or `slots\trademule` = Mule; always check live `:5100`/`:5106` `/health` and `LiveCharacterSnapshot.json` before switching `ActiveBuildProfileName` or scanning Stash tabs.
- **`RequiresCharges` Combat Routine Guard (`Eviscerate` / `KillZone`):** In `IRoutine` combat logic, read `LokiPoe.Me.FrenzyCharges` and check `!sk.IsOnCooldown` before casting charge-consuming skills (e.g., build Frenzy/Parry with `Engage` when `FrenzyCharges < 2` before unleashing `Eviscerate`).

## 3. Autonomous DPB2 Hot-Reload (No PoE2 Restart)
Because MultiABF lacks `dpb/stop`, reload DPB2 cleanly inside an open PoE2 client via:
1. Sync compiled `.dll` + modified `.cs` into `profiles\<slotId>\dpb\application\Plugins\<ExtensionName>\`.
2. Call `McpEval` `execute` on that slot's port: `BotManager.Stop(true); await Task.Delay(450); Environment.Exit(0);`
3. Wait ~3s, then call `scripts/Invoke-MultiAbfApi.ps1 -Action start-dpb -SlotId "<slotId>"`.
4. Call `McpEval` `execute`: `if (!BotManager.IsRunning) BotManager.Start();`.
*(Note: after restarting DPB2 in town, expect in-memory `SkipNextReturnPortal` to reset.)*

## 4. `PartyFollowLeader` Guardrails
- Omit `TownVendorAndStashTask` and `TownQuestTask` in `PartyFollowLeader` (`TownTasks=Off`) so the follower never tug-of-wars against the leader in town.
- Keep `PartyFollowTask.IsWaitingForLeaderOrInvite = true` when parked within `FollowDistance` of an idle leader (prevents false `LoopWatchdog` checkpoint respawns).
- Use a relaxed **`55f`** follow radius inside towns/hideouts (`IsTown || IsHideoutArea`) for natural human-like idling.
- Track `_lastKnownLeaderPos` + `_missingLeaderSw` when `PartyHud.IsInSameZone` is `true` while `leaderObj == null`, and retry `FastGoToZone` after `5s`.
- `SocialUi.HandlePendingPartyInviteNew(leaderName, true)` already accepts only `leaderName` and declines others.
- **Boss `Arena` Gate Transitions:** Keep `"arena"` in `PartyFollowTask.IsPreferredSubFloorTransitionName(...)` so followers automatically click `AreaTransition:Arena` gates when trailing a leader into boss arenas.
- **Dead-Leader Leash Guard:** In `PartyFollowTask.ComputeEffectiveFollowDistance(...)`, if `leaderHealthPct <= 0f`, return `normalMax` (never shrink to `22f` for `rareOrUniqueNearLeader`), so `CombatTask` clears packs/bosses instead of dragging the follower onto the corpse.
- **Aggressive Carry Tuning:** `FollowDistance` clamps to `80` max; for power-leveling carry sessions, `CombatRange=95`, `FollowDistance=80`, `FollowMinDistance=18` minimizes leash interruptions.
- **Co-op Hold-LMB Revive (`Task.Resurrection.cs`):** `MouseManager.PressLMB(...)` alone drops the `RevivePlayer` channel before completion. Always hold `LokiPoe.ProcessHookManager.SetKeyState(Keys.LButton, unchecked((short)0x8000))` alongside `MouseManager.PressLMB(...)` and release both in `finally`.
- **Disabled `respawn_button` Guard:** While `ResurrectPanel.IsWaitForPartyRezVisible == true`, PoE2 disables `respawn_button` (`IsEnable = false`, `IsItemTransparent = true`) even though its child text reports `IsEnable = true`. Always verify `element.IsVisible && element.IsEnable && parent.IsEnable`, and yield cleanly in Tier 1c instead of clicking disabled coordinates.
- **Active Unique Boss Revive Deferral:** Never attempt a co-op revive while any alive targetable `Rarity.Unique` boss is within `150f` of self or downed ally (`IsActiveBossBlockingRevive`) — stay high DPS until the boss fight ends.
- **`LoopWatchdog` Safe-Hub & Waiting Suppression:** Suppress `STATIONARY_STALL` when `AtlasProgressionService.IsEndgameLeagueSubArea(area) || AtlasProgressionService.IsEndgameExemptSpecialArea(area)` (`The Well of Souls`) OR `(PartyFollowLeader && (IsWaitingForLeaderOrInvite || IsTaxiActive))`.
- **Power-Leveling `FarmFallbackCoordinator` Guard:** Repeated boss wipes auto-activate `FarmFallbackCoordinator` (portaling back to earlier acts like `G2_9_2`). Clear via `FarmFallbackCoordinator.ClearFarmMode(...)` when power-leveling with a high-level carry.
- **Dead-End Side Cave Exit (`Abyss_Intro`):** In `ZoneExplorerTask`, when `returnLocal == null` inside `Abyss_Intro` (`Lightless Passage`), take the targetable `Normal` exit back to `G2_5_1` (`Mastodon Badlands`), excluding `Abyss_Hub`.

## 5. Silent Bot-to-Bot Team IPC & Autonomous Waypoint Taxi (`/api/team/*`)
- **Transport:** Loopback-only HTTP on `MarketBridgeService` (`GET /api/team/state`, `POST /api/team/command`, `POST /api/team/heartbeat`) with optional `X-Team-Token` (`EnableTeamIpc`, `TeamPeerBridgeUrl`, `TeamAuthToken`, `WaypointTaxiReplyInPartyChat: false`).
- **No External `await` Inside DPB2 `Coroutine`:** Never `await HttpClient.SendAsync(...)` inside `MainCoroutine` or `ITask` (throws `CoroutineBehaviorException: "No continuation was queued"`). Pump all outbound HTTP via a background `System.Threading.Timer` + `ConcurrentQueue` inside `MarketBridgeService`, and keep `ITask.Run()` limited to enqueueing requests and reading cached snapshots.
- **Field-Zone Portal-to-Town & Fast Backoff:** When `!isInTown && !isInHideout && ObjectManager.Waypoint == null`, open a Town Portal, wait `FinishCurrentAction(false)` + settle delay, and filter specifically for `"Town Portal"` (never click a portal whose `Name` matches `currentAreaName`). Always populate `LastTaxiError` on `UnavailableOrFailed` so `TeamTaxiClientTask` backs off in `< 1s` instead of waiting `60s`.
- **Known Follow-Up:** After a failed taxi warp from town, consider a short cooldown before `PartyFollowTask` swirls back to the field zone to avoid `LoopWatchdog` `ZONE_PINGPONG`.

## 6. Hardware Ceiling & OpSec (`i9-13900K`, `31.69 GiB` RAM, `RTX 3070 8 GiB VRAM`)
- Monitor MultiABF `/metrics/current` alongside `:5100`/`:5101` (`VRAM > 7.4 GiB` or `Commit > 45 GiB` → flag warning; drop `Texture Quality` to `Low` or `1024×576` before crashes).
- 2 clients run comfortably; do not scale past 3–4 without raising NVMe pagefile (and 6+1 requires `64–128 GiB` RAM + `16–24 GiB` VRAM GPU).
- Keep continuous account sessions `<= 12h`.
