# Utility Scripts (`scripts/`)

Helper PowerShell and Python scripts for building, launching, verifying, and monitoring **DPB2Project**.

## Setup, Build & Sync
| Script | Purpose |
| :--- | :--- |
| [`Sync-ItemFilters.ps1`](Sync-ItemFilters.ps1) | Copies staged PoE2 `.filter` files from `ItemFilters/` to `Documents\My Games\Path of Exile 2\` (and detected MultiABF profiles). |
| [`Export-Pob2BuildProfile.ps1`](Export-Pob2BuildProfile.ps1) | Decodes any Path of Building 2 (`PoB2`) share code or XML file into a stage-ready `BuildProfiles/*.json`. |
| [`Sync-PobReduxLive.ps1`](Sync-PobReduxLive.ps1) | Syncs live DPB2 character level into local PoB Redux MCP (`127.0.0.1:7315`). |
| [`Sync-ExileData.ps1`](Sync-ExileData.ps1) | Syncs local PoE2 data tables/snapshots. |

## Launch, Reload & Monitoring
| Script | Purpose |
| :--- | :--- |
| [`Start-Supervisor.ps1`](Start-Supervisor.ps1) | Builds and launches `Dpb2Supervisor.App` in the interactive desktop session. |
| [`Launch-DPB2.ps1`](Launch-DPB2.ps1) | Launches `DreamPoeBot.exe` with `--autostart` against a running `PathOfExile.exe` (`-DpbDir` configurable). |
| [`Invoke-Dpb2RebuildRestart.ps1`](Invoke-Dpb2RebuildRestart.ps1) | Rebuilds `ForbiddenRitesSuite` and triggers a hot-reload via `Dpb2Supervisor` (`POST /api/control/restart-dpb2`). |
| [`Watch-Dpb2Session.ps1`](Watch-Dpb2Session.ps1) | Zero-token local session monitor: polls `McpEval` (`:5100`) + tails DPB2 logs and exits with a diagnostic snapshot if a stall or crash occurs. |
| [`Tail-LatestLog.ps1`](Tail-LatestLog.ps1) | Tails the newest DPB2 log file in `DPB2_Live\Logs`. |
| [`Wait-BotStart.ps1`](Wait-BotStart.ps1) | Waits for DPB2 + `McpEval` to finish initializing. |
| [`Show-DpbWindow.ps1`](Show-DpbWindow.ps1) | Brings the DPB2 or PoE2 window to the foreground. |
| [`Watch-TradeProfit.py`](Watch-TradeProfit.py) | Monitors Trade2 / flip profit logs. |

## `@poe` MCP & MultiABF Helpers
| Script | Purpose |
| :--- | :--- |
| [`Invoke-McpTool.ps1`](Invoke-McpTool.ps1) | Calls structured `DPBMcpEval` tools (`get_health`, `get_stash_info`, `stash_withdraw`, `stash_deposit`, etc.) on `http://localhost:5100/mcp`. |
| [`Invoke-McpEval.ps1`](Invoke-McpEval.ps1) | Fallback helper for running one-off C# snippets against `DPBMcpEval`. |
| [`Invoke-MultiAbfApi.ps1`](Invoke-MultiAbfApi.ps1) | Queries or controls MultiABF's local HTTP API (`127.0.0.1:17841/api/v1`). |
| [`Sync-TradeMulePlugins.ps1`](Sync-TradeMulePlugins.ps1) | Syncs compiled `ForbiddenRitesSuite` plugins into a MultiABF profile's DPB2 folder. |

## Verification & Tests
| Script | Purpose |
| :--- | :--- |
| [`Verify-Dpb2Stack.ps1`](Verify-Dpb2Stack.ps1) | Canonical end-to-end verification suite (R1 scan, Release builds, unit tests, `EmpiricalTests`, and smoke checks; supports `-NoDeploy`). |
| [`Test-R1Boundary.ps1`](Test-R1Boundary.ps1) | Verifies DPB2 SDK boundaries, `<Private>false</Private>`, and coroutine rules (supports `-SourceOnly` for CI). |
| [`Test-DeploymentSmoke.ps1`](Test-DeploymentSmoke.ps1) | Runs `.NET 10` reflection, JSON/filter, and ephemeral Supervisor smoke checks. |
| [`Test-WatchDpb2Session.ps1`](Test-WatchDpb2Session.ps1) | Synthetic test harness for `Watch-Dpb2Session.ps1`. |
