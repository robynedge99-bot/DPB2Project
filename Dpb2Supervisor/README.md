# Dpb2Supervisor

Autonomous `.NET 10` WPF + Tray supervisor and HTTP control plane for **Path of Exile 2** and **DreamPoeBot2**.

## Architecture

| Project | Purpose |
| :--- | :--- |
| **`Dpb2Supervisor.App/`** | WPF dashboard, system tray host, `SupervisorHostedService`, and local HTTP control API (`http://localhost:5150`). |
| **`Dpb2Supervisor.Core/`** | Log tailing, stall/freeze/crash/death classifiers, loop-breaker backoff policy, process lifecycle manager, and incident reporting. |
| **`Dpb2Supervisor.Tests/`** | xUnit test suite covering classifiers, log tailing, recovery policies, play schedules, and process lifecycle. |

## Configuration

1. Copy [`Dpb2Supervisor.App/appsettings.example.json`](Dpb2Supervisor.App/appsettings.example.json) to `Dpb2Supervisor.App/appsettings.json`.
2. Update:
   - **`Poe2ExePath`**: Full path to your `PathOfExile.exe`.
   - **`Dpb2Dir`**: Folder containing `DreamPoeBot.exe`.
   - **`ReportsDir`**: Output directory for incident reports.
   - **`Dpb2CliArguments`**: Default `--autostart --bot:ForbiddenRitesBot --routine:ForbiddenRitesRoutine --mover:ForbiddenRitesMover` (use `--routine:SquirechairRoutine` for Duelist Squirechair builds).

## Humanized Play / Sleep Scheduler & TimeZone

`PlayScheduler` simulates natural human play/break/sleep cycles (instead of 24/7 bot uptime) using your configured timezone and randomized jitter (`±20–45 min` + random seconds, never `:00` exact):

- **Weekdays / Normal Days**: ~`08:30` wake → midday break (`~12:45`, 35–55m) → evening break (`~18:15`, 40–65m) → sleep (`~23:00`).
- **Extended Days (Fri/Sat)**: ~`08:00` wake → breaks (`~13:00`, `~18:30`) → sleep (`~01:15`).

Edit `PlaySchedule` in `appsettings.json` to match your local timezone:

```json
"PlaySchedule": {
  "Enabled": true,
  "Mode": "Auto",
  "TimeZoneId": "GMT Standard Time",
  "MinJitterMinutes": 20,
  "MaxJitterMinutes": 45
}
```

- **`TimeZoneId`**: Any Windows or IANA timezone ID (e.g. `"GMT Standard Time"`, `"Eastern Standard Time"`, `"Pacific Standard Time"`, `"W. Europe Standard Time"`, `"AUS Eastern Standard Time"`, or `"America/New_York"`).
- **`Mode`**: `"Auto"` (follow schedule), `"ForcePlay"` (override 24/7), or `"ForceSleep"`.
- **`Enabled`**: Set to `false` to disable scheduling entirely.

## Web Dashboard & HTTP Control API (`:5150`)

When `Dpb2Supervisor.App` is running, open **`http://localhost:5150`** in your browser for the live status dashboard, or call its local REST endpoints:

| Method & Path | Purpose |
| :--- | :--- |
| `GET /api/status` | Live PoE2/DPB2 process health, state, and uptime |
| `GET /api/incidents` / `POST /api/incidents/clear` | View or clear detected stall/crash/death incidents |
| `GET /api/incidents/{id}/prompt` | Get a ready-to-paste AI diagnostic prompt for a specific incident |
| `GET /api/logs/tail` | Recent DPB2 log lines |
| `POST /api/control/{action}` | Control stack (e.g., `restart-dpb2`, `restart-all`) |
| `GET /api/schedule` / `POST /api/schedule/override` / `POST /api/schedule/reroll` | Inspect, override (`Auto`/`ForcePlay`/`ForceSleep`), or reroll today's play schedule |

## Incidents & Antigravity Reports (AI Debugging Loop)

Whenever `Dpb2Supervisor` detects a stall, freeze, crash, death loop, or stuck cursor item, `IncidentReportService` automatically writes two files into your configured `ReportsDir`:
- `incident_<timestamp>_<Kind>_<Id>.md` — A pre-formatted AI debugging prompt with live telemetry (`AreaName`, `Position`, `IsDead`, `BotRunning`, `ProcessHookEnabled`, `CursorItem`, `OpenUIs`) and recent DPB2 log lines.
- `incident_<timestamp>_<Kind>_<Id>.json` — Full structured incident snapshot.

**How to use it:**
1. Open **`http://localhost:5150`** and scroll to **Incidents & Antigravity Reports** (or fetch `GET /api/incidents/{id}/prompt`).
2. Copy the incident prompt (or open the `.md` file in `ReportsDir`) and paste it into **Antigravity** (or Cursor / Claude / ChatGPT).
3. Let your AI diagnose and patch `ForbiddenRitesSuite` or `Dpb2Supervisor`, rebuild, and hot-reload DPB2 via `POST http://localhost:5150/api/control/restart-dpb2`.
4. Click **Clear Auto-Handled** or **Clear All** in the dashboard when resolved.

## Build & Test

```powershell
dotnet test Dpb2Supervisor.Tests\Dpb2Supervisor.Tests.csproj -c Release
dotnet build Dpb2Supervisor.App\Dpb2Supervisor.App.csproj -c Release
```
