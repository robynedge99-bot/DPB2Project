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
  - Slot 1 (`88cf1147-...`): `McpEvalPort: 5100`, `MarketBridgePort: 17889`.
  - Slot 2 (`TradeMule`, `65502026-...`): `McpEvalPort: 5101`, `MarketBridgePort: 17892`.
  - Additional slots: `McpEvalPort: 5102+`, `MarketBridgePort: 17893+`.
- **Direct-Profile Item Filters (`Sync-ItemFilters.ps1`):** MultiABF Direct slots redirect PoE2's Documents folder to `%LOCALAPPDATA%\MultiABF\data\direct-profiles\<slotIdNoDashes>\Documents\My Games\Path of Exile 2\`. `scripts/Sync-ItemFilters.ps1` automatically syncs `ItemFilters/*.filter` to both `%USERPROFILE%\Documents\My Games\Path of Exile 2` and all existing MultiABF `direct-profiles` (pass `-SkipMultiAbf` to skip).
- **JsonSettings Flush-on-Exit Trap:** When changing `Settings\<Profile>\ForbiddenRitesBot.json` (e.g., `MarketBridgePort`) or `McpEval.json`, **fully exit `DreamPoeBot.exe`** (not just clicking Stop/Restart inside DPB2); otherwise DPB2 keeps its cached in-memory `JsonSettings` and overwrites the file on stop/exit.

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

## 5. Hardware Ceiling & OpSec (`i9-13900K`, `31.69 GiB` RAM, `RTX 3070 8 GiB VRAM`)
- Monitor MultiABF `/metrics/current` alongside `:5100`/`:5101` (`VRAM > 7.4 GiB` or `Commit > 45 GiB` → flag warning; drop `Texture Quality` to `Low` or `1024×576` before crashes).
- 2 clients run comfortably; do not scale past 3–4 without raising NVMe pagefile (and 6+1 requires `64–128 GiB` RAM + `16–24 GiB` VRAM GPU).
- Keep continuous account sessions `<= 12h`.
