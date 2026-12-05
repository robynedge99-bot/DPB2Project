# Utility Scripts (`scripts/`)

Helper PowerShell and Python scripts for building, launching, monitoring, and syncing **DPB2Project**.

| Script | Purpose |
| :--- | :--- |
| [`Start-Supervisor.ps1`](Start-Supervisor.ps1) | Builds and launches `Dpb2Supervisor.App` in the interactive desktop session. |
| [`Launch-DPB2.ps1`](Launch-DPB2.ps1) | Launches `DreamPoeBot.exe` with `--autostart` against a running `PathOfExile.exe` (`-DpbDir` configurable). |
| [`Invoke-Dpb2RebuildRestart.ps1`](Invoke-Dpb2RebuildRestart.ps1) | Rebuilds `ForbiddenRitesSuite` and triggers a hot-reload via `Dpb2Supervisor` (`POST /api/control/restart-dpb2`). |
| [`Watch-Dpb2Session.ps1`](Watch-Dpb2Session.ps1) | Zero-token local session monitor: polls `McpEval` (`:5100`) + tails DPB2 logs and exits with a diagnostic snapshot if a stall or crash occurs. |
| [`Test-WatchDpb2Session.ps1`](Test-WatchDpb2Session.ps1) | Test harness for `Watch-Dpb2Session.ps1`. |
| [`Tail-LatestLog.ps1`](Tail-LatestLog.ps1) | Tails the newest DPB2 log file in `DPB2_Live\Logs`. |
| [`Wait-BotStart.ps1`](Wait-BotStart.ps1) | Waits for DPB2 + `McpEval` to finish initializing. |
| [`Show-DpbWindow.ps1`](Show-DpbWindow.ps1) | Brings the DPB2 or PoE2 window to the foreground. |
| [`Invoke-McpEval.ps1`](Invoke-McpEval.ps1) | Helper for querying the local `DPBMcpEval` bridge (`http://localhost:5100/mcp`). |
| [`Export-Pob2BuildProfile.ps1`](Export-Pob2BuildProfile.ps1) | Decodes any Path of Building 2 (`PoB2`) share code or XML file into a stage-ready `BuildProfiles/*.json`. |
| [`Sync-PobReduxLive.ps1`](Sync-PobReduxLive.ps1) | Syncs live DPB2 character level into local PoB Redux MCP (`127.0.0.1:7315`). |
| [`Sync-ExileData.ps1`](Sync-ExileData.ps1) | Syncs local PoE2 data tables/snapshots. |
| [`Watch-TradeProfit.py`](Watch-TradeProfit.py) | Monitors Trade2 / flip profit logs. |
