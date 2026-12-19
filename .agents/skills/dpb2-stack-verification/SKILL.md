---
name: dpb2-stack-verification
description: >-
  Run the canonical DPB2 PoE2 stack verification pipeline (Verify-Dpb2Stack.ps1,
  Test-R1Boundary.ps1, Test-DeploymentSmoke.ps1, xUnit suites, and EmpiricalTests)
  before or during live testing, including -NoDeploy mode alongside a running DPB2 session.
---

# DPB2 Stack Verification & Pre-Test Runbook

Use this skill before starting live PoE2 testing or after editing `ForbiddenRitesSuite`, `Dpb2Supervisor`, `ForbiddenRitesMarketApp`, or `DPBMcpEval`.

## 1. Canonical Full Verification (Offline / Pre-Launch)
Run when `DreamPoeBot.exe` and `Dpb2Supervisor.App.exe` are **not** running (12-gate `0.4.6.15+` pipeline; legacy `0.4.5.104` dual-SDK check is skipped on `DPB2_Live >= 0.4.6.15`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\Verify-Dpb2Stack.ps1"
```

Current verified gates and baseline counts:
- **R1 Boundary Scan (`Test-R1Boundary.ps1`)** — `219` files scanned (includes `DPBMcpEval` & `tests`), `0` violations
- **Release Builds** — `Dpb2Supervisor.slnx`, `ForbiddenRitesSuite.sln`, `ForbiddenRitesMarketApp.csproj`, `DPBMcpEval\McpEval.csproj`
- **xUnit & Harness Suites** — `Dpb2Supervisor.Tests` (`125`), `ForbiddenRitesSuite.Tests` (`262`), `ForbiddenRitesMarketApp.Tests` (`5`), `EmpiricalTests` (`152` assertions)
- **Scripts & Smoke** — `Test-WatchDpb2Session.ps1` (`17` synthetic tests + AST check), `Test-DeploymentSmoke.ps1` (`15` checks deploy / `14` `-NoDeploy`, including 8 `BuildProfiles` and HTTP `200` on `/api/status`)

## 2. Live-Session Verification (`-NoDeploy` Mode)
When `DreamPoeBot.exe` or `Dpb2Supervisor.App.exe` is already running and holds file locks on `DPB2_Live/Plugins/` or `Dpb2Supervisor.App/bin/Release/`, pass `-NoDeploy` (uses `-p:SkipDeploy=true` and stages `Dpb2Supervisor.App`, `Dpb2Supervisor.Tests`, and `ForbiddenRitesMarketApp` into a temp directory to avoid `MSB3027` locks, passing `-SupervisorExePath` into `Test-DeploymentSmoke.ps1`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\Verify-Dpb2Stack.ps1" -NoDeploy
```

For fast plugin-only hot-reload while `Dpb2Supervisor.App` is running, use `scripts\Invoke-Dpb2RebuildRestart.ps1` (compiles `-p:SkipDeploy=true`, stops the bot before deploying DLLs, then triggers `restart-dpb2`).

## 3. Individual Gate Scripts
- **SDK & Clean-Room Boundary Scan** (`0.4.6.15+` native SDK baseline, `<Private>false</Private>`, no `Thread.Sleep`/`Task.Run`, no `0.4.5.94`/`DreamPoeBot_Slayed`/DRM bypass references):
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\Test-R1Boundary.ps1"
  ```
- **Deployment & `--smoke-check` Verification** (plugin folder layout, `.NET 10` reflection load of `IBot`/`IRoutine`/`IPlayerMover`/`IPlugin`, JSON/profile/filter checks, isolated HTTP `200`; supports `-SupervisorExePath`):
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\Test-DeploymentSmoke.ps1"
  ```
- **Feature Coverage Lookup:** Check `docs/FEATURE_PARITY_MATRIX.md` before adding new PoE2 mechanics or testing a specific subsystem.
