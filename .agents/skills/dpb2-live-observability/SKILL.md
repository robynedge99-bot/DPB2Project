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
- **Tool Name**: JSON-RPC `tools/call` uses `"name": "execute"` (**NOT** `"eval_csharp"`).
- **Raw HTTP vs. `-CodeFile`**:
  - Raw `POST http://localhost:5100/mcp` requires full `using` directives + `public class Script { public static object Execute() { ... } }`.
  - `scripts/Invoke-McpEval.ps1 -CodeFile <path.cs>` wraps the snippet automatically (method-body only, no top-level `using`).
- **Paused Bot Read-Only Behavior**: `POST :5100/mcp` (`execute`) remains usable read-only while `BotRunning == false` (ideal for inspecting live UIs/objects during manual play), even though `/health` `LokiPoe.Me` fields report `0` when stopped.
- **Verified Reflection Members**:
  - `NpcDialogUi`: read `Title` and `DialogEntries` (NOT `DialogTitle` / `DialogText`).
  - `TriggerableBlockage`: has `IsDoor`, `IsOpened`, `IsTargetable`, `Name`, `Metadata` (NO `IsLocked`).
  - `InventoryControl_FlasksLife` / `InventoryControl_FlasksMana`: inspect their `InventorySlotUiElement` bounds (`LocationTopLeft`, `Size`) separately even though `Inventory.Cols == 8`.
- **Safety**: Never call `BotManager.Stop()`, `Coroutines.InteractWith`, or game inputs from `McpEval`. Always stop background observers (`manage_task` `kill`) when finishing an investigation.
