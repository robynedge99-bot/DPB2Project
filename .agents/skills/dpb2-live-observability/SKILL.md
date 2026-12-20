---
name: dpb2-live-observability
description: >-
  Run full-fidelity direct live monitoring, screen capture, read-only manual-playthrough observation,
  and raw DPBMcpEval (:5100/mcp) diagnostics against running PoE2 + DPB2 + Dpb2Supervisor + MarketApp sessions.
  Use when the user asks to monitor directly without token limits, observe manual gameplay while the bot is paused,
  inspect live PoE2 UI/memory state, or capture and read live game screenshots.
---

# DPB2 Live Observability & Manual Playthrough Diagnostics

## Choose the Right Monitor Mode
1. **Unattended / Zero-Token Sentinel** (default while bot runs): `powershell -ExecutionPolicy Bypass -File "scripts/Watch-Dpb2Session.ps1"` (wakes agent only on anomaly or area change).
2. **Full-Fidelity Direct Flight Recorder** (active debugging / tuning): `scripts/Start-Dpb2FlightRecorder.ps1` — polls `:5100/health`, `:5150/api/status`, `:17889/api/session-stats`, `:17889/radar/live`, and incremental DPB2 logs every 2s into JSONL; summarize any window with `-SummarizeLastSeconds <N>`.
3. **Manual Playthrough Observer** (while `BotRunning == false`): `scripts/Watch-ManualPlaythrough.ps1` — read-only 1.5s loop logging UI opens/closes, `NpcDialogUi` (`Title` / `DialogEntries`), `StateMachineComponent` stage flips, and throttled PNG snapshots.
4. **Live PoE2 Screenshot**: `scripts/Capture-Poe2Screen.ps1 -OutputPath "<artifact_scratch>\poe2_live.png"` (Win32 `PrintWindow` with `CopyFromScreen` fallback), then inspect directly via `read_file`.

## Direct `DPBMcpEval` (`http://localhost:5100/mcp`) Cheat Sheet
- **Structured Read-Only MCP Tools (Preferred Over Roslyn `execute`):**
  - `get_health` — returns live `/health` telemetry JSON (`CurFps`, `CurFrameTime`, `CurLatency`, `EnergyShieldRegen`, `MonstersRemaining`, `DeliriumActive`, `MapPoiSummary`, `CoreAtlasPointsAllocated`, native `ResurrectPanel.DeathSummary`) with zero Roslyn compilation.
  - `list_open_uis` — returns open PoE2 UI panels from the cached tick snapshot.
  - `get_inventory` — marshals onto the bot tick thread (`PendingReadOnlyActions`) and returns main inventory items (`localId`, `name`, `itemClass`, `rarity`, `stack`, `x`, `y`).
  - `get_nearby_entities` — marshals onto the bot tick thread using `ObjectManager.TryGetObjects` (optional `radius` arg, default `80`).
  - Direct `@poe` stash tools (`get_stash_info`, `switch_stash_tab`, `stash_withdraw`, `stash_deposit`) — see `.agents/skills/poe-in-game-operator/SKILL.md` for `BotRunning == false` safety gates and usage.
- **Security, Tick Marshaling & Companion Launch:**
  - Both `:5100` (`DPBMcpEval`) and mutating `:5150` (`Dpb2Supervisor`) endpoints enforce loopback `Origin` checks (`403 Forbidden` on non-loopback origins).
  - `execute` marshals onto the bot tick thread via `PendingEvals` when `BotManager.IsRunning`.
  - `Dpb2Supervisor.App` launches `pob-redux.exe` automatically; `ForbiddenRitesMarketApp.exe` auto-launch is gated by `SupervisorConfig.AutoLaunchMarketApp` (default `false` to preserve GGG `/api/trade2` 3-hour search quota).
- **Tool Name (Dynamic Eval)**: JSON-RPC `tools/call` uses `"name": "execute"` (**NOT** `"eval_csharp"`).
- **Raw HTTP vs. `-CodeFile`**:
  - Raw `POST http://localhost:5100/mcp` requires full `using` directives + `public class Script { public static object Execute() { ... } }`.
  - Invoke inline PowerShell snippets with `& ".\scripts\Invoke-McpEval.ps1" -Code $code` (direct call operator — calling `powershell -File` breaks quoting on multi-line C# strings) or `-CodeFile <path.cs>`. Both wrap the snippet automatically (method-body only, no top-level `using`).
- **Paused Bot Read-Only Behavior**: `POST :5100/mcp` (`execute`) remains usable read-only while `BotRunning == false` (ideal for inspecting live UIs/objects during manual play), even though `/health` `LokiPoe.Me` fields report `0` when stopped.
- **Verified Reflection & SDK Members**:
  - `NpcDialogUi`: read `Title` and `DialogEntries` (NOT `DialogTitle` / `DialogText`).
  - `LokiPoe.InGameState.GetCurrentQuestStates()`: returns `Dictionary<string, KeyValuePair<DatQuestWrapper, DatQuestStateWrapper>>` (`kv.Key` is `string` quest ID; `kv.Value.Key` is quest wrapper, `kv.Value.Value` is state wrapper with `.Id` and `.QuestStateText`).
  - `LokiPoe.InstanceInfo.MinimapIcons`: use `mi.LastSeenPosition` (NOT `mi.Position` or `mi.IsHidden`).
  - `Npc`: use `HasNpcFloatingIcon` (NO `HasQuest`).
  - `Skill`: use `Supports` (NOT `LinkedSupportGems`).
  - `NPCBuyWindowUi`: use `InventoryControl` (NOT `PurchaseUi`).
  - `WorldItem`: use `HasVisibleHighlightLabel` (NOT `WorldItemLabel.IsVisible`).
  - `ExilePather`: namespace is `DreamPoeBot.Loki.Bot.Pathfinding`.
  - `TriggerableBlockage`: has `IsDoor`, `IsOpened`, `IsTargetable`, `Name`, `Metadata` (NO `IsLocked`).
  - `InventoryControl_FlasksLife` / `InventoryControl_FlasksMana`: inspect their `InventorySlotUiElement` bounds (`LocationTopLeft`, `Size`) separately even though `Inventory.Cols == 8`.
  - **Reflecting Bot Static Types**: `McpEval` does not import `ForbiddenRitesSuite`; resolve types via `AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ForbiddenRitesBot")?.GetType("ForbiddenRitesSuite.Bot.Poe2CampaignSpeedrunRouter")`.
- **Safety**: Keep read-only monitoring strictly non-mutating. For intentional direct in-game actions while `BotRunning == false`, follow `.agents/skills/poe-in-game-operator/SKILL.md` (guaranteed `ProcessHookManager.ClearAllKeyStates()` + `Disable()` in `finally`). Always stop background observers (`manage_task` `kill`) when finishing an investigation.
