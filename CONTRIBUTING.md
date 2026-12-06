# Contributing to DPB2Project

Thank you for helping grow **DPB2Project** for the DreamPoeBot2 (DPB2) Path of Exile 2 community! Every bug report, test result, `BuildProfile`, doc fix, and PR helps.

---

## How to Participate

| What you want to do | Where to go |
| :--- | :--- |
| **Report a bug** | Open a [**Bug Report**](https://github.com/robynedge99-bot/DPB2Project/issues/new?template=bug_report.yml). If using `Dpb2Supervisor`, you can paste the sanitized `.md` snippet from **Incidents & Antigravity Reports** (`ReportsDir`). |
| **Request a feature or share a PoE2 finding** | Open a [**Feature Request**](https://github.com/robynedge99-bot/DPB2Project/issues/new?template=feature_request.yml) describing the PoE2 mechanic, data source, or workflow. |
| **Report test results** | Use [**Testing Feedback**](https://github.com/robynedge99-bot/DPB2Project/issues/new?template=testing_feedback.yml) or comment on [Issue #1](https://github.com/robynedge99-bot/DPB2Project/issues/1). |
| **Submit code, fixes, or `BuildProfiles`** | Fork the repo → create a branch (`feat/...` or `fix/...`) → test locally → open a Pull Request! |

Contributors are credited in GitHub Release notes (`v1.0.0+`). Please follow our [Code of Conduct](CODE_OF_CONDUCT.md).

---

## Rules Before Opening a Pull Request

1. **Never commit proprietary binaries**: Do not include `DreamPoeBot.exe`, `DreamPoeBot.dll`, `SoftMagic.dll`, `log4net.dll`, `Newtonsoft.Json.dll`, or PoE2 game files.
2. **Never commit personal data or secrets**: Do not commit `POESESSID` cookies, auth keys, Discord webhooks, `DPB2_Live/Settings/`, `Logs/`, or hardcoded `C:\Users\<YourName>\...` paths.
3. **Follow DPB2 engineering guardrails** (see [`AGENTS.md`](AGENTS.md)):
   - Never use blocking `Thread.Sleep` or `Task.Run` inside `IBot`, `IRoutine`, `IPlayerMover`, `IPlugin`, or `ITask` loops — always use `await Coroutine.Yield()` or `await Coroutine.Sleep(...)`.
   - Guard all `LokiPoe.Me` accesses with `LokiPoe.IsInGame && LokiPoe.Me != null`.
   - Use `Stopwatch` instead of `Environment.TickCount64` for input cooldowns.
   - Use `WorkspacePathResolver` (or relative paths) instead of hardcoded absolute paths.

---

## Building & Testing Locally

1. Place your DPB2 `0.4.5.104+` files in `DPB2_Live\` (or pass `-p:DpbDirectory="C:\Path\To\DPB2"`).
2. Build `ForbiddenRitesSuite`:
   ```powershell
   dotnet build ForbiddenRitesSuite\ForbiddenRitesSuite.sln -c Release
   ```
3. Run `Dpb2Supervisor` unit tests:
   ```powershell
   dotnet test Dpb2Supervisor\Dpb2Supervisor.Tests\Dpb2Supervisor.Tests.csproj -c Release
   ```
4. Build `ForbiddenRitesMarketApp` (if modified):
   ```powershell
   dotnet build ForbiddenRitesMarketApp\ForbiddenRitesMarketApp.csproj -c Release
   ```
