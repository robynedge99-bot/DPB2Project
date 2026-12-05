# Contributing to DPB2Project

Thank you for helping improve **DPB2Project** for the DreamPoeBot2 (DPB2) Path of Exile 2 community!

## Rules Before Opening a Pull Request

1. **Never commit proprietary binaries**: Do not include `DreamPoeBot.exe`, `DreamPoeBot.dll`, `SoftMagic.dll`, `log4net.dll`, `Newtonsoft.Json.dll`, or PoE2 game files.
2. **Never commit personal data or secrets**: Do not commit `POESESSID` cookies, auth keys, Discord webhooks, `DPB2_Live/Settings/`, `Logs/`, or hardcoded `C:\Users\<YourName>\...` paths.
3. **Follow DPB2 engineering guardrails** (see [`AGENTS.md`](AGENTS.md)):
   - Never use blocking `Thread.Sleep` or `Task.Run` inside `IBot`, `IRoutine`, `IPlayerMover`, `IPlugin`, or `ITask` loops — always use `await Coroutine.Yield()` or `await Coroutine.Sleep(...)`.
   - Guard all `LokiPoe.Me` accesses with `LokiPoe.IsInGame && LokiPoe.Me != null`.
   - Use `Stopwatch` instead of `Environment.TickCount64` for input cooldowns.
   - Use `WorkspacePathResolver` (or relative paths) instead of hardcoded absolute paths.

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
