<#
.SYNOPSIS
    Fast one-shot build, deploy, restart, and attach verification for ForbiddenRitesSuite.
.DESCRIPTION
    1. Compiles ForbiddenRitesSuite via Compile-Dpb2Extension.ps1 (aborts on any build error).
    2. Calls Dpb2Supervisor POST /api/control/restart-dpb2.
    3. Polls GET /api/status until DPB2 is attached and BotRunning is true (or reports failure).
#>
param(
    [string]$SupervisorUrl = "http://127.0.0.1:5150",
    [int]$WaitSeconds = 20
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
$compileScript = Join-Path $repoRoot ".agents\skills\dpb2-extension-dev\scripts\Compile-Dpb2Extension.ps1"

Write-Host "[1/3] Compiling ForbiddenRitesSuite (SkipDeploy to avoid live DLL locks)..." -ForegroundColor Cyan
dotnet build (Join-Path $repoRoot "ForbiddenRitesSuite\ForbiddenRitesSuite.sln") -c Release -p:SkipDeploy=true --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Compile failed with exit code $LASTEXITCODE. Aborting restart."
}

Write-Host "[1b/3] Stopping bot via Dpb2Supervisor before deploying updated DLLs..." -ForegroundColor Cyan
try { Invoke-RestMethod -Method Post -Uri "$SupervisorUrl/api/control/stop" -TimeoutSec 10 | Out-Null } catch { }
Start-Sleep -Milliseconds 600
& $compileScript -SolutionRoot "ForbiddenRitesSuite"
if ($LASTEXITCODE -ne 0) {
    throw "Deploy failed with exit code $LASTEXITCODE. Aborting restart."
}

Write-Host "[2/3] Restarting DPB2 via Dpb2Supervisor..." -ForegroundColor Cyan
$restartRes = Invoke-RestMethod -Method Post -Uri "$SupervisorUrl/api/control/restart-dpb2" -TimeoutSec 30
Write-Host "  -> $($restartRes.message)"

Write-Host "[3/3] Waiting for DPB2 attach & BotRunning..." -ForegroundColor Cyan
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt $WaitSeconds) {
    Start-Sleep -Seconds 2
    try {
        $st = Invoke-RestMethod -Uri "$SupervisorUrl/api/status" -TimeoutSec 3
        if ($st.dpbRunning -and $st.snapshot -and $st.snapshot.processHookEnabled -and $st.snapshot.botRunning) {
            [PSCustomObject]@{
                Status = "READY"
                ElapsedSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)
                AreaName = $st.snapshot.areaName
                Position = $st.snapshot.position
                ProcessHookEnabled = $st.snapshot.processHookEnabled
                BotRunning = $st.snapshot.botRunning
                ActiveLogFile = $st.activeLogFile
            } | ConvertTo-Json -Depth 3
            exit 0
        }
    } catch { }
}

Write-Warning "Timed out waiting for full BotRunning state after ${WaitSeconds}s."
Invoke-RestMethod -Uri "$SupervisorUrl/api/status" -TimeoutSec 3 | ConvertTo-Json -Depth 4
exit 1
