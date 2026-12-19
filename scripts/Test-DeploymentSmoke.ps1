<#
.SYNOPSIS
    Startup, deployment layout, .NET 10 reflection, config/filter schema, and
    ephemeral Dpb2Supervisor HTTP smoke check for the DPB2 PoE2 production stack.

.PARAMETER DpbDirectory
    DPB2 runtime/SDK folder to validate against (default: DPB2_Live).

.PARAMETER NoDeploy
    Inspect compiled Release outputs under bin\Release instead of requiring
    deployed files under <DpbDirectory>\Plugins\.

.PARAMETER TimeoutSeconds
    Maximum seconds to wait for ephemeral Dpb2Supervisor.App --smoke-check HTTP /api/status.

.PARAMETER JsonOutput
    Emits a single JSON summary object to stdout instead of formatted text.

.PARAMETER SupervisorExePath
    Optional explicit path to a staged Dpb2Supervisor.App.exe for smoke checking.
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$DpbDirectory = "DPB2_Live",

    [Parameter(Mandatory = $false)]
    [switch]$NoDeploy,

    [Parameter(Mandatory = $false)]
    [int]$TimeoutSeconds = 20,

    [Parameter(Mandatory = $false)]
    [switch]$JsonOutput,

    [Parameter(Mandatory = $false)]
    [string]$SupervisorExePath = ""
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
$failures = [System.Collections.Generic.List[string]]::new()
$checks = [System.Collections.Generic.List[object]]::new()

function Record-Check([string]$Name, [bool]$Passed, [string]$Detail) {
    $checks.Add([pscustomobject]@{
        Name = $Name
        Passed = $Passed
        Detail = $Detail
    })
    if (-not $Passed) {
        $failures.Add("${Name}: $Detail")
    }
}

# 1. SDK presence check
$requiredSdkDlls = @("DreamPoeBot.dll", "SoftMagic.dll", "RecastManaged.dll", "log4net.dll", "Newtonsoft.Json.dll")
$missingSdk = @()
foreach ($dll in $requiredSdkDlls) {
    if (-not (Test-Path (Join-Path $dpbRoot $dll) -PathType Leaf)) {
        $missingSdk += $dll
    }
}
Record-Check "SdkBinaries" ($missingSdk.Count -eq 0) $(if ($missingSdk.Count -eq 0) { "All required DPB2 SDK binaries present in $dpbRoot" } else { "Missing in ${dpbRoot}: $($missingSdk -join ', ')" })

# 2. Extension layout & zero copied host DLLs
$forbiddenHostDlls = @("DreamPoeBot.dll", "SoftMagic.dll", "RecastManaged.dll", "log4net.dll", "Newtonsoft.Json.dll")
$extensions = @(
    @{ Name = "ForbiddenRitesBot"; Interface = "DreamPoeBot.Loki.Bot.IBot"; BinCandidates = @("ForbiddenRitesSuite\ForbiddenRitesBot\bin\Release\ForbiddenRitesBot.dll") },
    @{ Name = "ForbiddenRitesRoutine"; Interface = "DreamPoeBot.Loki.Bot.IRoutine"; BinCandidates = @("ForbiddenRitesSuite\ForbiddenRitesRoutine\bin\Release\ForbiddenRitesRoutine.dll") },
    @{ Name = "ForbiddenRitesMover"; Interface = "IPlayerMover"; BinCandidates = @("ForbiddenRitesSuite\ForbiddenRitesMover\bin\Release\ForbiddenRitesMover.dll") },
    @{ Name = "McpEval"; Interface = "DreamPoeBot.Loki.Bot.IPlugin"; BinCandidates = @("DPBMcpEval\bin\Release\McpEval.dll", "DPBMcpEval\bin\Release\net10.0-windows\McpEval.dll") }
)

$resolvedExtensionDlls = @{}
foreach ($ext in $extensions) {
    $extName = $ext.Name
    $targetDll = $null
    $inspectDir = $null

    if ($NoDeploy) {
        foreach ($cand in $ext.BinCandidates) {
            $fullCand = Join-Path $RepoRoot $cand
            if (Test-Path $fullCand -PathType Leaf) {
                $targetDll = $fullCand
                $inspectDir = Split-Path -Parent $fullCand
                break
            }
        }
        if (-not $targetDll) {
            Record-Check "Layout:$extName" $false "Compiled Release DLL not found (checked $($ext.BinCandidates -join ', '))"
            continue
        }
    } else {
        $pluginDir = Join-Path $dpbRoot "Plugins\$extName"
        $targetDll = Join-Path $pluginDir "$extName.dll"
        $inspectDir = $pluginDir
        if (-not (Test-Path $targetDll -PathType Leaf)) {
            Record-Check "Layout:$extName" $false "Deployed plugin DLL missing: $targetDll"
            continue
        }
        $csCount = @(Get-ChildItem -Path $pluginDir -Filter "*.cs" -File -ErrorAction SilentlyContinue).Count
        if ($csCount -eq 0) {
            Record-Check "Layout:$extName" $false "No .cs source files deployed in $pluginDir"
            continue
        }
    }

    $copiedHost = @()
    foreach ($hostDll in $forbiddenHostDlls) {
        if (Test-Path (Join-Path $inspectDir $hostDll) -PathType Leaf) {
            $copiedHost += $hostDll
        }
    }
    if ($copiedHost.Count -gt 0) {
        Record-Check "Layout:$extName" $false "Forbidden host DLL copies in ${inspectDir}: $($copiedHost -join ', ')"
        continue
    }

    $resolvedExtensionDlls[$extName] = $targetDll
    Record-Check "Layout:$extName" $true "Verified $targetDll (0 copied host DLLs)"
}

if (-not $NoDeploy) {
    $requiredDeployedData = @(
        (Join-Path $dpbRoot "Plugins\ForbiddenRitesBot\poe2_1_0_campaign_hooks.json"),
        (Join-Path $dpbRoot "Plugins\ForbiddenRitesBot\CustomLandmarks.json"),
        (Join-Path $dpbRoot "Plugins\ForbiddenRitesRoutine\LichDecayRoutineConfig.json")
    )
    $missingData = $requiredDeployedData | Where-Object { -not (Test-Path $_ -PathType Leaf) }
    $srcProfiles = @(Get-ChildItem -Path (Join-Path $RepoRoot "BuildProfiles") -Filter "*.json" -File -ErrorAction SilentlyContinue)
    $dstProfilesDir = Join-Path $dpbRoot "Plugins\ForbiddenRitesBot\BuildProfiles"
    $dstProfiles = @(Get-ChildItem -Path $dstProfilesDir -Filter "*.json" -File -ErrorAction SilentlyContinue)
    $profilesOk = ($srcProfiles.Count -gt 0 -and $dstProfiles.Count -ge $srcProfiles.Count)
    Record-Check "DeployedDataFiles" ($missingData.Count -eq 0 -and $profilesOk) $(
        if ($missingData.Count -eq 0 -and $profilesOk) {
            "Deployed plugin JSON configs and $($dstProfiles.Count) BuildProfiles verified."
        } else {
            "Missing data: $($missingData -join ', '); BuildProfiles deployed=$($dstProfiles.Count)/$($srcProfiles.Count)"
        }
    )
}

# 3. .NET 10 Reflection check for public concrete types + parameterless constructors
if ($missingSdk.Count -eq 0 -and $resolvedExtensionDlls.Count -eq $extensions.Count) {
    $probeDir = Join-Path $env:TEMP ("dpb2-smoke-probe-" + [guid]::NewGuid().ToString("N"))
    try {
        New-Item -ItemType Directory -Force -Path $probeDir | Out-Null
        $csprojContent = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <PlatformTarget>x64</PlatformTarget>
    <UseWPF>true</UseWPF>
    <UseWindowsForms>true</UseWindowsForms>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Program.cs" />
  </ItemGroup>
</Project>
'@
        $programContent = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

if (args.Length < 5)
{
    Console.Error.WriteLine("Usage: SmokeProbe <dpbRoot> <botDll> <routineDll> <moverDll> <mcpEvalDll>");
    return 2;
}

string dpbRoot = args[0];
var targets = new (string Label, string DllPath, string InterfaceName)[]
{
    ("ForbiddenRitesBot", args[1], "DreamPoeBot.Loki.Bot.IBot"),
    ("ForbiddenRitesRoutine", args[2], "DreamPoeBot.Loki.Bot.IRoutine"),
    ("ForbiddenRitesMover", args[3], "IPlayerMover"),
    ("McpEval", args[4], "DreamPoeBot.Loki.Bot.IPlugin")
};

var searchDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { dpbRoot };
foreach (var t in targets)
{
    string? dir = Path.GetDirectoryName(t.DllPath);
    if (!string.IsNullOrWhiteSpace(dir)) searchDirs.Add(dir);
}

AssemblyLoadContext.Default.Resolving += (alc, name) =>
{
    foreach (var dir in searchDirs)
    {
        string candidate = Path.Combine(dir, name.Name + ".dll");
        if (File.Exists(candidate))
        {
            return alc.LoadFromAssemblyPath(candidate);
        }
    }
    return null;
};

var dpbAsm = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dpbRoot, "DreamPoeBot.dll"));
Type[] dpbTypes;
try
{
    dpbTypes = dpbAsm.GetTypes();
}
catch (ReflectionTypeLoadException rtle)
{
    dpbTypes = rtle.Types.Where(t => t != null).Cast<Type>().ToArray();
}

int failures = 0;
foreach (var target in targets)
{
    try
    {
        Type? iface = dpbTypes.FirstOrDefault(t =>
            t.IsInterface &&
            (string.Equals(t.FullName, target.InterfaceName, StringComparison.Ordinal) ||
             string.Equals(t.Name, target.InterfaceName, StringComparison.Ordinal)));

        if (iface == null)
        {
            Console.Error.WriteLine($"[FAIL] Could not resolve interface '{target.InterfaceName}' in DreamPoeBot.dll");
            failures++;
            continue;
        }

        var asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(target.DllPath);
        Type[] asmTypes;
        try
        {
            asmTypes = asm.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException rtle)
        {
            asmTypes = rtle.Types.Where(t => t != null && t.IsPublic).Cast<Type>().ToArray();
        }

        var concrete = asmTypes.Where(t =>
            t.IsPublic &&
            !t.IsAbstract &&
            !t.IsInterface &&
            iface.IsAssignableFrom(t) &&
            t.GetConstructor(Type.EmptyTypes) != null).ToList();

        if (concrete.Count == 0)
        {
            Console.Error.WriteLine($"[FAIL] {target.Label}: No public concrete {iface.FullName} type with parameterless ctor in {target.DllPath}");
            failures++;
        }
        else
        {
            Console.WriteLine($"[PASS] {target.Label}: {string.Join(", ", concrete.Select(c => c.FullName))} implements {iface.FullName} (public + parameterless ctor)");
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[FAIL] {target.Label}: {ex.GetType().Name}: {ex.Message}");
        failures++;
    }
}

return failures == 0 ? 0 : 1;
'@

        $probeCsproj = Join-Path $probeDir "SmokeProbe.csproj"
        Set-Content -Path $probeCsproj -Value $csprojContent -Encoding UTF8
        Set-Content -Path (Join-Path $probeDir "Program.cs") -Value $programContent -Encoding UTF8

        $prevEap = $ErrorActionPreference
        $probeLines = @()
        $probeExit = 1
        try {
            $ErrorActionPreference = "Continue"
            $probeRaw = & dotnet run --project $probeCsproj -c Release -- `
                $dpbRoot `
                $resolvedExtensionDlls["ForbiddenRitesBot"] `
                $resolvedExtensionDlls["ForbiddenRitesRoutine"] `
                $resolvedExtensionDlls["ForbiddenRitesMover"] `
                $resolvedExtensionDlls["McpEval"] 2>&1
            $probeExit = $LASTEXITCODE
            $probeLines = @($probeRaw | ForEach-Object {
                if ($_ -is [System.Management.Automation.ErrorRecord]) { $_.ToString() } else { "$_" }
            })
        } catch {
            $probeExit = 1
            $probeLines += $_.Exception.Message
        } finally {
            $ErrorActionPreference = $prevEap
        }
        $probeText = ($probeLines -join [Environment]::NewLine).Trim()
        Record-Check "DotNet10Reflection" ($probeExit -eq 0) $probeText
    } finally {
        Remove-Item -Path $probeDir -Recurse -Force -ErrorAction SilentlyContinue
    }
} else {
    Record-Check "DotNet10Reflection" $false "Skipped due to missing SDK binaries or extension DLLs."
}

# 4. JSON configuration & ItemFilter integrity check
$jsonChecks = @(
    @{ Path = "Dpb2Supervisor\Dpb2Supervisor.App\appsettings.example.json"; Validator = { param($j) $j.Supervisor -and $j.Supervisor.SupervisorPort -ge 1024 -and $j.Supervisor.SupervisorPort -le 65535 -and $j.Supervisor.PollIntervalSeconds -gt 0 -and $j.Supervisor.StuckThresholdSeconds -ge 10 } },
    @{ Path = "ForbiddenRitesSuite\ForbiddenRitesRoutine\LichDecayRoutineConfig.json"; Validator = { param($j) $j.SoulExtractionMinCharLevel -ge 41 -and $j.BeamHazardAuras.Count -ge 1 } },
    @{ Path = "ForbiddenRitesSuite\ForbiddenRitesBot\poe2_1_0_campaign_hooks.json"; Validator = { param($j) -not [string]::IsNullOrWhiteSpace($j.SchemaVersion) -and $j.TransitionKeywordsAfterG4.Count -ge 1 } },
    @{ Path = "ForbiddenRitesSuite\ForbiddenRitesBot\CustomLandmarks.json"; Validator = { param($j) ($j.PSObject.Properties | Measure-Object).Count -ge 1 } },
    @{ Path = "ForbiddenRitesMarketApp\Data\CurrencyExchangeGoldFees.json"; Validator = { param($j) ($j.PSObject.Properties | Measure-Object).Count -ge 100 } }
)

foreach ($jc in $jsonChecks) {
    $full = Join-Path $RepoRoot $jc.Path
    if (-not (Test-Path $full -PathType Leaf)) {
        Record-Check "Config:$($jc.Path)" $false "File missing"
        continue
    }
    try {
        $parsed = Get-Content -Path $full -Raw | ConvertFrom-Json
        $ok = [bool](& $jc.Validator $parsed)
        Record-Check "Config:$($jc.Path)" $ok $(if ($ok) { "Valid JSON schema" } else { "Failed structural validation" })
    } catch {
        Record-Check "Config:$($jc.Path)" $false "JSON parse error: $($_.Exception.Message)"
    }
}

$profileFiles = @(Get-ChildItem -Path (Join-Path $RepoRoot "BuildProfiles") -Filter "*.json" -File -ErrorAction SilentlyContinue)
if ($profileFiles.Count -lt 4) {
    Record-Check "BuildProfiles" $false "Expected at least 4 BuildProfiles/*.json, found $($profileFiles.Count)"
} else {
    $badProfiles = @()
    foreach ($pf in $profileFiles) {
        try {
            $pj = Get-Content -Path $pf.FullName -Raw | ConvertFrom-Json
            if ([string]::IsNullOrWhiteSpace($pj.ProfileName) -or [string]::IsNullOrWhiteSpace($pj.Class) -or $null -eq $pj.Stages -or $pj.Stages.Count -lt 1) {
                $badProfiles += "$($pf.Name) (missing ProfileName/Class/Stages)"
            }
        } catch {
            $badProfiles += "$($pf.Name) ($($_.Exception.Message))"
        }
    }
    Record-Check "BuildProfiles" ($badProfiles.Count -eq 0) $(if ($badProfiles.Count -eq 0) { "Validated $($profileFiles.Count) BuildProfiles/*.json" } else { "Invalid: $($badProfiles -join '; ')" })
}

$filterFiles = @(Get-ChildItem -Path (Join-Path $RepoRoot "ItemFilters") -Filter "*.filter" -File -ErrorAction SilentlyContinue)
if ($filterFiles.Count -lt 3) {
    Record-Check "ItemFilters" $false "Expected at least 3 ItemFilters/*.filter files, found $($filterFiles.Count)"
} else {
    $badFilters = @()
    foreach ($ff in $filterFiles) {
        $raw = Get-Content -Path $ff.FullName -Raw
        if ([string]::IsNullOrWhiteSpace($raw) -or $raw -notmatch '(?m)^\s*Show\b' -or $raw -notmatch '(?m)^\s*Hide\b') {
            $badFilters += "$($ff.Name) (missing Show/Hide rules)"
            continue
        }
        $lines = Get-Content -Path $ff.FullName
        foreach ($line in $lines) {
            $trimmed = $line.Trim()
            if ($trimmed.StartsWith("#") -or [string]::IsNullOrWhiteSpace($trimmed)) { continue }
            $quoteCount = ([regex]::Matches($trimmed, '"')).Count
            if (($quoteCount % 2) -ne 0) {
                $badFilters += "$($ff.Name) (unbalanced quote in: $trimmed)"
                break
            }
            if ($trimmed -match '"Bounty II"') {
                $badFilters += "$($ff.Name) (contains removed PoE2 1.0.0 Bounty II rule)"
                break
            }
        }
    }
    Record-Check "ItemFilters" ($badFilters.Count -eq 0) $(if ($badFilters.Count -eq 0) { "Validated $($filterFiles.Count) ItemFilters/*.filter files" } else { "Invalid: $($badFilters -join '; ')" })
}

# 5. Ephemeral Dpb2Supervisor.App --smoke-check HTTP probe
$supExeCandidates = @()
if (-not [string]::IsNullOrWhiteSpace($SupervisorExePath)) {
    $supExeCandidates += (Resolve-RepoPath $SupervisorExePath)
}
$supExeCandidates += @(
    (Join-Path $RepoRoot "Dpb2Supervisor\Dpb2Supervisor.App\bin\Release\net10.0-windows\Dpb2Supervisor.App.exe"),
    (Join-Path $RepoRoot "Dpb2Supervisor\Dpb2Supervisor.App\bin\Release\net10.0-windows\win-x64\Dpb2Supervisor.App.exe")
)
$supExe = $supExeCandidates | Where-Object { Test-Path $_ -PathType Leaf } | Select-Object -First 1

if (-not $supExe) {
    Record-Check "SupervisorSmokeHttp" $false "Dpb2Supervisor.App.exe (Release) not found."
} else {
    $tcp = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $tcp.Start()
    $ephemeralPort = ([System.Net.IPEndPoint]$tcp.LocalEndpoint).Port
    $tcp.Stop()

    $smokeTempDir = Join-Path $env:TEMP ("dpb2-smoke-sup-" + [guid]::NewGuid().ToString("N"))
    $smokeReportsDir = Join-Path $smokeTempDir "reports"
    $smokeConfigPath = Join-Path $smokeTempDir "appsettings.smoke.json"
    New-Item -ItemType Directory -Force -Path $smokeReportsDir | Out-Null

    $smokeConfigObj = @{
        Supervisor = @{
            Poe2ExePath = "C:\NonExistent\PathOfExile.exe"
            Poe2ProcessName = "PathOfExile_SmokeUnused"
            Dpb2Dir = $dpbRoot
            Dpb2ExeName = "DreamPoeBot_SmokeUnused.exe"
            Dpb2CliArguments = "--autostart --bot:ForbiddenRitesBot --routine:ForbiddenRitesRoutine --mover:ForbiddenRitesMover"
            McpEvalBaseUrl = "http://127.0.0.1:59999"
            SupervisorPort = $ephemeralPort
            ReportsDir = $smokeReportsDir
            PollIntervalSeconds = 2
            StuckThresholdSeconds = 40
            TownIdleStallSeconds = 60
            CombatStallSeconds = 90
            CursorStuckThresholdSeconds = 8
            LoopBreakerWindowMinutes = 10
            MaxCrashesInWindow = 3
            MaxDeathsInWindow = 5
            BackoffSeconds = @(10, 30, 60, 300)
            PlaySchedule = @{
                Enabled = $false
                Mode = "ForcePlay"
                TimeZoneId = "GMT Standard Time"
                MinJitterMinutes = 20
                MaxJitterMinutes = 45
            }
        }
    }
    $smokeConfigObj | ConvertTo-Json -Depth 6 | Set-Content -Path $smokeConfigPath -Encoding UTF8

    $smokeProc = $null
    $smokePassed = $false
    $smokeDetail = ""
    try {
        $argList = @(
            "--smoke-check",
            "--config=$smokeConfigPath",
            "--Supervisor:SupervisorPort=$ephemeralPort",
            "--Supervisor:ReportsDir=$smokeReportsDir",
            "--Supervisor:Dpb2Dir=$dpbRoot",
            "--Supervisor:PlaySchedule:Enabled=false"
        )
        $quotedArgs = $argList | ForEach-Object {
            if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
        }
        $psi = [System.Diagnostics.ProcessStartInfo]::new()
        $psi.FileName = $supExe
        $psi.Arguments = ($quotedArgs -join ' ')
        $psi.WorkingDirectory = Split-Path -Parent $supExe
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true

        $smokeProc = [System.Diagnostics.Process]::Start($psi)
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $statusUrl = "http://127.0.0.1:$ephemeralPort/api/status"
        while ($sw.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
            if ($smokeProc.HasExited) {
                $stderr = $smokeProc.StandardError.ReadToEnd()
                $stdout = $smokeProc.StandardOutput.ReadToEnd()
                throw "Dpb2Supervisor.App exited early (code $($smokeProc.ExitCode)): $stderr $stdout"
            }
            try {
                $resp = Invoke-RestMethod -Uri $statusUrl -TimeoutSec 2
                if ($null -ne $resp -and $null -ne $resp.lastPollUtc -and $null -ne $resp.session) {
                    $smokePassed = $true
                    $smokeDetail = "GET $statusUrl returned HTTP 200 JSON in $([math]::Round($sw.Elapsed.TotalSeconds, 2))s (dpbRunning=$($resp.dpbRunning), autoHealingPaused=$($resp.autoHealingPaused))"
                    break
                }
            } catch {
                Start-Sleep -Milliseconds 300
            }
        }
        if (-not $smokePassed) {
            $smokeDetail = "Timed out after ${TimeoutSeconds}s polling $statusUrl"
        }
    } catch {
        $smokeDetail = $_.Exception.Message
    } finally {
        if ($null -ne $smokeProc) {
            try {
                if (-not $smokeProc.HasExited) {
                    $smokeProc.Kill()
                    $smokeProc.WaitForExit(5000) | Out-Null
                }
            } catch { }
            $smokeProc.Dispose()
        }
        Remove-Item -Path $smokeTempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
    Record-Check "SupervisorSmokeHttp" $smokePassed $smokeDetail
}

$allPassed = ($failures.Count -eq 0)
$summary = [pscustomobject]@{
    Passed = $allPassed
    DpbDirectory = $dpbRoot
    NoDeploy = [bool]$NoDeploy
    CheckCount = $checks.Count
    FailureCount = $failures.Count
    Checks = $checks
    Failures = $failures
}

if ($JsonOutput) {
    $summary | ConvertTo-Json -Depth 6
} else {
    Write-Host "=== Deployment & Configuration Smoke Check ===" -ForegroundColor Cyan
    foreach ($c in $checks) {
        $tag = if ($c.Passed) { "PASS" } else { "FAIL" }
        $color = if ($c.Passed) { "Green" } else { "Red" }
        Write-Host "[$tag] $($c.Name): $($c.Detail)" -ForegroundColor $color
    }
    if ($allPassed) {
        Write-Host "[PASS] All $($checks.Count) smoke checks passed." -ForegroundColor Green
    } else {
        Write-Host "[FAIL] $($failures.Count) smoke check(s) failed." -ForegroundColor Red
    }
}

if (-not $allPassed) {
    exit 1
}
exit 0
