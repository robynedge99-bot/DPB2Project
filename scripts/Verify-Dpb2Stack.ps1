<#
.SYNOPSIS
    Canonical single-command verification runner for the DPB2 PoE2 production stack.

.DESCRIPTION
    Executes all R1-R5 verification gates sequentially and fails fast on any non-zero exit:
      1. R1 official SDK & exclusion boundary scan (scripts\Test-R1Boundary.ps1)
      2. Release builds for Dpb2Supervisor, ForbiddenRitesSuite, ForbiddenRitesMarketApp, DPBMcpEval
      3. Dual-SDK compile verification against extracted\DPB2_0.4.5.104 (when present)
      4. Dpb2Supervisor.Tests (xUnit, Release)
      5. ForbiddenRitesSuite.Tests (xUnit, Release)
      6. EmpiricalTests simulation/harness suite (Release)
      7. Watch-Dpb2Session.ps1 synthetic & AST suite
      8. Test-DeploymentSmoke.ps1 (layout, .NET 10 reflection, JSON/filter check, ephemeral Supervisor HTTP)

.PARAMETER DpbDirectory
    DPB2 SDK/runtime folder (default: DPB2_Live).

.PARAMETER NoDeploy
    Passes -p:SkipDeploy=true to MSBuild and -NoDeploy to Test-DeploymentSmoke.ps1
    so verification can run safely alongside a live DreamPoeBot session.

.PARAMETER ReportPath
    Optional file path to write a reproducible JSON verification summary.
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$DpbDirectory = "DPB2_Live",

    [Parameter(Mandatory = $false)]
    [switch]$NoDeploy,

    [Parameter(Mandatory = $false)]
    [string]$ReportPath = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

function Resolve-RepoPath([string]$PathValue) {
    if ([System.IO.Path]::IsPathRooted($PathValue)) {
        return [System.IO.Path]::GetFullPath($PathValue)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $RepoRoot $PathValue))
}

$dpbRoot = Resolve-RepoPath $DpbDirectory
$overallSw = [System.Diagnostics.Stopwatch]::StartNew()
$results = [System.Collections.Generic.List[object]]::new()

# Pre-flight: detect running DreamPoeBot process when deployment is active
$runningDpb = @(Get-Process -Name "DreamPoeBot" -ErrorAction SilentlyContinue)
if ($runningDpb.Count -gt 0 -and -not $NoDeploy) {
    $pids = ($runningDpb | ForEach-Object { $_.Id }) -join ", "
    Write-Error ("DreamPoeBot.exe is currently running (PID(s): $pids) and holds locks on deployed plugin DLLs. " +
        "Close DreamPoeBot (or stop via Dpb2Supervisor) before running deployment builds, or pass -NoDeploy to verify offline without deploying.")
    exit 1
}

function Invoke-Gate {
    param(
        [string]$Name,
        [scriptblock]$Action
    )
    Write-Host ""
    Write-Host ">>> [$($results.Count + 1)] $Name" -ForegroundColor Cyan
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $status = "PASSED"
    $exitCode = 0
    try {
        & $Action
        if ($LASTEXITCODE -ne 0) {
            $exitCode = $LASTEXITCODE
            $status = "FAILED"
        }
    } catch {
        $status = "FAILED"
        $exitCode = if ($LASTEXITCODE -ne 0) { $LASTEXITCODE } else { 1 }
        Write-Host "[ERROR] $Name threw exception: $($_.Exception.Message)" -ForegroundColor Red
    }
    $sw.Stop()

    $entry = [pscustomobject]@{
        Step = $results.Count + 1
        Gate = $Name
        Status = $status
        ExitCode = $exitCode
        DurationSeconds = [math]::Round($sw.Elapsed.TotalSeconds, 2)
    }
    $results.Add($entry)

    if ($status -eq "PASSED") {
        Write-Host "<<< [PASS] $Name ($($entry.DurationSeconds)s)" -ForegroundColor Green
    } else {
        Write-Host "<<< [FAIL] $Name (exit=$exitCode, $($entry.DurationSeconds)s)" -ForegroundColor Red
        Emit-Summary -OverallPassed $false
        exit $exitCode
    }
}

function Emit-Summary {
    param([bool]$OverallPassed)
    $overallSw.Stop()
    $summary = [pscustomobject]@{
        TimestampUtc = (Get-Date).ToUniversalTime().ToString("o")
        DpbDirectory = $dpbRoot
        NoDeploy = [bool]$NoDeploy
        Passed = $OverallPassed
        TotalDurationSeconds = [math]::Round($overallSw.Elapsed.TotalSeconds, 2)
        Gates = $results
    }

    Write-Host ""
    Write-Host "============================================================" -ForegroundColor Cyan
    Write-Host "DPB2 Stack Verification Summary ($(if ($OverallPassed) { 'PASSED' } else { 'FAILED' }))" -ForegroundColor $(if ($OverallPassed) { "Green" } else { "Red" })
    Write-Host "SDK Directory : $dpbRoot"
    Write-Host "NoDeploy Mode : $([bool]$NoDeploy)"
    Write-Host "Total Time    : $($summary.TotalDurationSeconds)s"
    Write-Host "------------------------------------------------------------" -ForegroundColor Cyan
    foreach ($g in $results) {
        $color = switch ($g.Status) {
            "PASSED" { "Green" }
            "SKIPPED" { "Yellow" }
            default { "Red" }
        }
        Write-Host ("  [{0,-7}] {1}. {2} ({3}s)" -f $g.Status, $g.Step, $g.Gate, $g.DurationSeconds) -ForegroundColor $color
    }
    Write-Host "============================================================" -ForegroundColor Cyan

    if (-not [string]::IsNullOrWhiteSpace($ReportPath)) {
        $resolvedReport = Resolve-RepoPath $ReportPath
        $reportDir = Split-Path -Parent $resolvedReport
        if (-not [string]::IsNullOrWhiteSpace($reportDir) -and -not (Test-Path $reportDir)) {
            New-Item -ItemType Directory -Force -Path $reportDir | Out-Null
        }
        $summary | ConvertTo-Json -Depth 6 | Set-Content -Path $resolvedReport -Encoding UTF8
        Write-Host "Verification JSON report written to: $resolvedReport" -ForegroundColor Gray
    }
}

$skipDeployArg = if ($NoDeploy) { "-p:SkipDeploy=true" } else { "-p:SkipDeploy=false" }

# Gate 1: R1 Boundary & Build Hygiene Scan
Invoke-Gate "R1 Boundary Scan (Test-R1Boundary.ps1)" {
    $r1Script = Join-Path $PSScriptRoot "Test-R1Boundary.ps1"
    & powershell -NoProfile -ExecutionPolicy Bypass -File $r1Script -DpbDirectory $dpbRoot
}

# Gate 2: Release Builds
$noDeployStageRoot = $null
$stagedSupervisorExe = ""
try {
if ($NoDeploy) {
    $noDeployStageRoot = Join-Path $env:TEMP ("dpb2-nodeploy-stage-" + [guid]::NewGuid().ToString("N").Substring(0, 8))

    Invoke-Gate "Build Dpb2Supervisor.Core (Release, NoDeploy)" {
        $coreProj = Join-Path $RepoRoot "Dpb2Supervisor\Dpb2Supervisor.Core\Dpb2Supervisor.Core.csproj"
        & dotnet build $coreProj -c Release
    }

    Invoke-Gate "Build Dpb2Supervisor.App (Release, isolated OutDir)" {
        $appProj = Join-Path $RepoRoot "Dpb2Supervisor\Dpb2Supervisor.App\Dpb2Supervisor.App.csproj"
        $appOut = Join-Path $noDeployStageRoot "Dpb2Supervisor.App\"
        & dotnet build $appProj -c Release "-p:OutDir=$appOut"
        $script:stagedSupervisorExe = Join-Path $appOut "Dpb2Supervisor.App.exe"
    }

    Invoke-Gate "Build Dpb2Supervisor.Tests (Release, isolated OutDir)" {
        $testsProj = Join-Path $RepoRoot "Dpb2Supervisor\Dpb2Supervisor.Tests\Dpb2Supervisor.Tests.csproj"
        $testsOut = Join-Path $noDeployStageRoot "Dpb2Supervisor.Tests\"
        & dotnet build $testsProj -c Release "-p:OutDir=$testsOut"
    }

    Invoke-Gate "Build ForbiddenRitesSuite.sln (Release, SkipDeploy)" {
        $sln = Join-Path $RepoRoot "ForbiddenRitesSuite\ForbiddenRitesSuite.sln"
        & dotnet build $sln -c Release "-p:DpbDirectory=$dpbRoot" $skipDeployArg
    }

    Invoke-Gate "Build ForbiddenRitesMarketApp.csproj (Release, isolated OutDir)" {
        $proj = Join-Path $RepoRoot "ForbiddenRitesMarketApp\ForbiddenRitesMarketApp.csproj"
        $marketOut = Join-Path $noDeployStageRoot "ForbiddenRitesMarketApp\"
        & dotnet build $proj -c Release "-p:OutDir=$marketOut"
    }

    Invoke-Gate "Build DPBMcpEval\McpEval.csproj (Release, SkipDeploy)" {
        $proj = Join-Path $RepoRoot "DPBMcpEval\McpEval.csproj"
        & dotnet build $proj -c Release "-p:DpbDirectory=$dpbRoot" $skipDeployArg
    }
} else {
    Invoke-Gate "Build Dpb2Supervisor.slnx (Release)" {
        $sln = Join-Path $RepoRoot "Dpb2Supervisor\Dpb2Supervisor.slnx"
        & dotnet build $sln -c Release
    }

    Invoke-Gate "Build ForbiddenRitesSuite.sln (Release)" {
        $sln = Join-Path $RepoRoot "ForbiddenRitesSuite\ForbiddenRitesSuite.sln"
        & dotnet build $sln -c Release "-p:DpbDirectory=$dpbRoot" $skipDeployArg
    }

    Invoke-Gate "Build ForbiddenRitesMarketApp.csproj (Release)" {
        $proj = Join-Path $RepoRoot "ForbiddenRitesMarketApp\ForbiddenRitesMarketApp.csproj"
        & dotnet build $proj -c Release
    }

    Invoke-Gate "Build DPBMcpEval\McpEval.csproj (Release)" {
        $proj = Join-Path $RepoRoot "DPBMcpEval\McpEval.csproj"
        & dotnet build $proj -c Release "-p:DpbDirectory=$dpbRoot" $skipDeployArg
    }
}

# Gate 3: DPB2 0.4.6.15+ Native SDK Baseline Check (legacy 0.4.5.104 superseded by Option A)
$liveDllPath = Join-Path $dpbRoot "DreamPoeBot.dll"
$liveSdkVer = if (Test-Path $liveDllPath -PathType Leaf) {
    $fv = (Get-Item $liveDllPath).VersionInfo.FileVersion
    $parsedVer = $null
    if ([version]::TryParse($fv, [ref]$parsedVer)) { $parsedVer } else { $null }
} else { $null }

if ($liveSdkVer -and $liveSdkVer -ge [version]"0.4.6.15") {
    $results.Add([pscustomobject]@{
        Step = $results.Count + 1
        Gate = "DPB2 0.4.6.15+ Native Baseline (legacy 0.4.5.104 superseded)"
        Status = "SKIPPED"
        ExitCode = 0
        DurationSeconds = 0
    })
} else {
    Invoke-Gate "Dual-SDK Build ForbiddenRitesSuite vs extracted\DPB2_0.4.5.104" {
        $ext104 = Join-Path $RepoRoot "extracted\DPB2_0.4.5.104"
        $sln = Join-Path $RepoRoot "ForbiddenRitesSuite\ForbiddenRitesSuite.sln"
        & dotnet build $sln -c Release "-p:DpbDirectory=$ext104" "-p:SkipDeploy=true"
    }
}

# Gate 4: Dpb2Supervisor.Tests
Invoke-Gate "Test Dpb2Supervisor.Tests (xUnit Release)" {
    if ($NoDeploy -and $noDeployStageRoot) {
        $stagedTestDll = Join-Path $noDeployStageRoot "Dpb2Supervisor.Tests\Dpb2Supervisor.Tests.dll"
        & dotnet test $stagedTestDll
    } else {
        $testProj = Join-Path $RepoRoot "Dpb2Supervisor\Dpb2Supervisor.Tests\Dpb2Supervisor.Tests.csproj"
        & dotnet test $testProj -c Release --no-restore
    }
}

# Gate 5: ForbiddenRitesSuite.Tests
Invoke-Gate "Test ForbiddenRitesSuite.Tests (xUnit Release)" {
    $testProj = Join-Path $RepoRoot "tests\ForbiddenRitesSuite.Tests\ForbiddenRitesSuite.Tests.csproj"
    if (-not (Test-Path $testProj -PathType Leaf)) {
        throw "Missing xUnit test project: $testProj"
    }
    $testArgs = @("test", $testProj, "-c", "Release", "-p:DpbDirectory=$dpbRoot", "-p:SkipDeploy=true")
    if ($NoDeploy) {
        $testArgs += "-p:BuildProjectReferences=false"
    }
    & dotnet @testArgs
}

# Gate 5b: ForbiddenRitesMarketApp.Tests
Invoke-Gate "Test ForbiddenRitesMarketApp.Tests (xUnit Release)" {
    $mktTestProj = Join-Path $RepoRoot "tests\ForbiddenRitesMarketApp.Tests\ForbiddenRitesMarketApp.Tests.csproj"
    if (-not (Test-Path $mktTestProj -PathType Leaf)) {
        throw "Missing xUnit test project: $mktTestProj"
    }
    $mktArgs = @("test", $mktTestProj, "-c", "Release")
    if ($NoDeploy -and -not [string]::IsNullOrWhiteSpace($noDeployStageRoot)) {
        $mktOutDir = Join-Path $noDeployStageRoot "ForbiddenRitesMarketApp.Tests\"
        $mktArgs += "-p:OutDir=$mktOutDir"
    }
    & dotnet @mktArgs
}

# Gate 6: EmpiricalTests
Invoke-Gate "Run EmpiricalTests (Release)" {
    $empProj = Join-Path $RepoRoot "tests\EmpiricalTests\EmpiricalTests.csproj"
    $empArgs = @("run", "--project", $empProj, "-c", "Release", "-p:DpbDirectory=$dpbRoot", "-p:SkipDeploy=true")
    if ($NoDeploy) {
        $empArgs += "-p:BuildProjectReferences=false"
    }
    & dotnet @empArgs
}

# Gate 7: Watch-Dpb2Session synthetic & AST tests
Invoke-Gate "Run Test-WatchDpb2Session.ps1" {
    $watchTest = Join-Path $PSScriptRoot "Test-WatchDpb2Session.ps1"
    & powershell -NoProfile -ExecutionPolicy Bypass -File $watchTest
}

# Gate 8: Deployment, Reflection, Config & Supervisor HTTP Smoke Check
Invoke-Gate "Run Test-DeploymentSmoke.ps1" {
    $smokeScript = Join-Path $PSScriptRoot "Test-DeploymentSmoke.ps1"
    $smokeArgs = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $smokeScript, "-DpbDirectory", $dpbRoot)
    if ($NoDeploy) {
        $smokeArgs += "-NoDeploy"
        if (-not [string]::IsNullOrWhiteSpace($stagedSupervisorExe) -and (Test-Path $stagedSupervisorExe -PathType Leaf)) {
            $smokeArgs += @("-SupervisorExePath", $stagedSupervisorExe)
        }
    }
    & powershell @smokeArgs
}
} finally {
    if ($noDeployStageRoot -and (Test-Path $noDeployStageRoot)) {
        Remove-Item -Path $noDeployStageRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Emit-Summary -OverallPassed $true
exit 0
