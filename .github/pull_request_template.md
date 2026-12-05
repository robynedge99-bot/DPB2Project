## Summary
<!-- Briefly describe what this PR changes or fixes -->

## Checklist
- [ ] **No proprietary binaries** (`DreamPoeBot.dll`, `DreamPoeBot.exe`, `SoftMagic.dll`, etc.) are included.
- [ ] **No secrets or personal paths** (`POESESSID`, auth keys, webhooks, `C:\Users\<Name>\...`) are included.
- [ ] **DPB2 Engineering Rules (`AGENTS.md`)** followed:
  - No blocking `Thread.Sleep` or `Task.Run` in bot/routine/mover/task loops (`await Coroutine.Yield()` / `Coroutine.Sleep(...)` used).
  - `LokiPoe.IsInGame && LokiPoe.Me != null` and `ProcessHookManager.IsEnabled` guards in place.
  - `Stopwatch` used instead of `Environment.TickCount64` for input cooldowns.
- [ ] `dotnet test Dpb2Supervisor\Dpb2Supervisor.Tests\Dpb2Supervisor.Tests.csproj -c Release` passes.
