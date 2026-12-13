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
Run when `DreamPoeBot.exe` is **not** running (performs full Release builds, dual-SDK `0.4.5.104` check, xUnit, EmpiricalTests, PowerShell watcher checks, and isolated `--smoke-check`):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\Verify-Dpb2Stack.ps1"
```

## 2. Live-Session Verification (`-NoDeploy` Mode)
When `DreamPoeBot.exe` is already running and holds file locks on `DPB2_Live/Plugins/`, pass `-NoDeploy` (passes `-p:SkipDeploy=true` to MSBuild) so builds and tests run without colliding with live plugin DLLs:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\Verify-Dpb2Stack.ps1" -NoDeploy
```

## 3. Individual Gate Scripts
- **SDK & Clean-Room Boundary Scan** (0.4.5.103+ SDKs, `<Private>false</Private>`, no `Thread.Sleep`/`Task.Run`, no `0.4.5.94`/`DreamPoeBot_Slayed`/DRM bypass references):
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\Test-R1Boundary.ps1"
  ```
- **Deployment & `--smoke-check` Verification** (plugin folder layout, `.NET 10` reflection load of `IBot`/`IRoutine`/`IPlayerMover`/`IPlugin`, JSON/profile/filter checks, isolated HTTP `200`):
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\Test-DeploymentSmoke.ps1"
  ```
- **Feature Coverage Lookup:** Check `docs/FEATURE_PARITY_MATRIX.md` before adding new PoE2 mechanics or testing a specific subsystem.
