<#
.SYNOPSIS
    Verifies R1 official DreamPoeBot2 (DPB2) SDK foundation, exclusion boundaries,
    build hygiene (<Private>false</Private>, zero copied host DLLs), and coroutine rules
    (zero Thread.Sleep / Task.Run inside ForbiddenRitesSuite).

.PARAMETER DpbDirectory
    Optional explicit DPB2 SDK directory to verify. When omitted, verifies DPB2_Live
    and extracted\DPB2_0.4.5.104 (when present).

.PARAMETER JsonOutput
    Emits a single JSON summary object to stdout instead of formatted text.
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$DpbDirectory = "",

    [Parameter(Mandatory = $false)]
    [switch]$JsonOutput,

    [Parameter(Mandatory = $false)]
    [switch]$SourceOnly
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$SelfPath = [System.IO.Path]::GetFullPath($PSCommandPath)
$MinSdkVersion = [version]"0.4.5.103"
$LegacyExcludedVersion = [version]"0.4.5.94"

$violations = [System.Collections.Generic.List[string]]::new()
$sdkChecks = [System.Collections.Generic.List[object]]::new()

function Add-Violation([string]$Message) {
    $violations.Add($Message)
}

function Get-RelPath([string]$Root, [string]$Target) {
    $normRoot = [System.IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $normTarget = [System.IO.Path]::GetFullPath($Target)
    if ($normTarget.StartsWith($normRoot + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $normTarget.Substring($normRoot.Length + 1)
    }
    return $normTarget
}

# 1. Verify official DPB2 SDK binaries and versions
if (-not $SourceOnly) {
$candidateDirs = [System.Collections.Generic.List[string]]::new()
if (-not [string]::IsNullOrWhiteSpace($DpbDirectory)) {
    $resolved = if ([System.IO.Path]::IsPathRooted($DpbDirectory)) {
        $DpbDirectory
    } else {
        Join-Path $RepoRoot $DpbDirectory
    }
    $candidateDirs.Add([System.IO.Path]::GetFullPath($resolved))
} else {
    $liveDir = Join-Path $RepoRoot "DPB2_Live"
    $ext104Dir = Join-Path $RepoRoot "extracted\DPB2_0.4.5.104"
    if (Test-Path $liveDir) { $candidateDirs.Add([System.IO.Path]::GetFullPath($liveDir)) }
    if (Test-Path $ext104Dir) { $candidateDirs.Add([System.IO.Path]::GetFullPath($ext104Dir)) }
}

if ($candidateDirs.Count -eq 0) {
    Add-Violation "No official DPB2 SDK directory found (checked DPB2_Live and extracted\DPB2_0.4.5.104)."
}

foreach ($dir in $candidateDirs) {
    if (-not (Test-Path $dir -PathType Container)) {
        Add-Violation "Specified DpbDirectory does not exist: $dir"
        continue
    }

    $requiredDlls = @("DreamPoeBot.dll", "SoftMagic.dll", "RecastManaged.dll", "log4net.dll", "Newtonsoft.Json.dll")
    $missing = @()
    foreach ($dll in $requiredDlls) {
        $dllPath = Join-Path $dir $dll
        if (-not (Test-Path $dllPath -PathType Leaf)) {
            $missing += $dll
        }
    }

    $dpbDllPath = Join-Path $dir "DreamPoeBot.dll"
    $parsedVersion = $null
    if (Test-Path $dpbDllPath -PathType Leaf) {
        $vi = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dpbDllPath)
        $rawVer = if ($null -ne $vi.FileVersion) { $vi.FileVersion.Trim() } else { "" }
        if ([version]::TryParse($rawVer, [ref]$parsedVersion)) {
            if ($parsedVersion -eq $LegacyExcludedVersion) {
                Add-Violation "Excluded legacy DPB2 version 0.4.5.94 detected at $dpbDllPath"
            } elseif ($parsedVersion -lt $MinSdkVersion) {
                Add-Violation "DPB2 SDK version $parsedVersion at $dpbDllPath is below minimum $MinSdkVersion"
            }
        } else {
            Add-Violation "Could not parse FileVersion '$rawVer' from $dpbDllPath"
        }
    }

    if ($missing.Count -gt 0) {
        Add-Violation "SDK directory '$dir' is missing required binaries: $($missing -join ', ')"
    }

    $sdkChecks.Add([pscustomobject]@{
        Directory = $dir
        DreamPoeBotVersion = if ($parsedVersion) { $parsedVersion.ToString() } else { "missing" }
        MissingBinaries = $missing
        Passed = ($missing.Count -eq 0 -and $parsedVersion -ne $null -and $parsedVersion -ge $MinSdkVersion -and $parsedVersion -ne $LegacyExcludedVersion)
    })
}
}

# 2. Scan active source, project, script, and config files for forbidden R1 patterns & coroutine violations
$scanDirs = @(
    "ForbiddenRitesSuite",
    "Dpb2Supervisor",
    "ForbiddenRitesMarketApp",
    "DPBMcpEval",
    "scripts",
    "tests",
    "dpb2-academy-starter"
)
$scanExtensions = @(".cs", ".csproj", ".props", ".sln", ".slnx", ".ps1", ".py", ".json")
$forbiddenRegex = [regex]::new('DreamPoeBot_Slayed|0\.4\.5\.94|AuthBypass|LicenseBypass|DrmBypass|BypassDrm', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
$blockingCallRegex = [regex]::new('\b(?:Thread\.Sleep|Task\.Run)\s*\(')
$csTokenRegex = [regex]::new('@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|''(?:\\.|[^''\\])*''|//.*|/\*')
$filesScanned = 0

function Get-CSharpCodeWithoutComments([string]$Line, [ref]$InBlockComment) {
    $sb = [System.Text.StringBuilder]::new()
    $pos = 0
    $len = $Line.Length

    while ($pos -lt $len) {
        if ($InBlockComment.Value) {
            $closeIdx = $Line.IndexOf("*/", $pos, [System.StringComparison]::Ordinal)
            if ($closeIdx -lt 0) {
                return $sb.ToString()
            }
            $InBlockComment.Value = $false
            $pos = $closeIdx + 2
            continue
        }

        $m = $csTokenRegex.Match($Line, $pos)
        if (-not $m.Success) {
            [void]$sb.Append($Line.Substring($pos))
            break
        }

        if ($m.Index -gt $pos) {
            [void]$sb.Append($Line.Substring($pos, $m.Index - $pos))
        }

        $tok = $m.Value
        if ($tok.StartsWith("//", [System.StringComparison]::Ordinal)) {
            break
        } elseif ($tok -eq "/*") {
            $InBlockComment.Value = $true
            $pos = $m.Index + 2
        } else {
            [void]$sb.Append($tok)
            $pos = $m.Index + $m.Length
        }
    }

    return $sb.ToString()
}

foreach ($relDir in $scanDirs) {
    $fullDir = Join-Path $RepoRoot $relDir
    if (-not (Test-Path $fullDir -PathType Container)) { continue }

    $files = Get-ChildItem -Path $fullDir -Recurse -File | Where-Object {
        ($scanExtensions -contains $_.Extension.ToLowerInvariant()) -and
        ($_.FullName -notmatch '\\(bin|obj|node_modules)\\')
    }

    foreach ($file in $files) {
        $filesScanned++
        $fullPath = [System.IO.Path]::GetFullPath($file.FullName)
        $relPath = Get-RelPath $RepoRoot $fullPath
        try {
            $lines = @(Get-Content -Path $fullPath -ErrorAction Stop)
        } catch {
            Add-Violation "Failed to read file ${relPath}: $($_.Exception.Message)"
            continue
        }

        $isSelf = ($fullPath -eq $SelfPath)
        $isTestFile = ($relDir -eq "tests")
        $isForbiddenRitesCs = ($relDir -eq "ForbiddenRitesSuite" -and $file.Extension.Equals(".cs", [System.StringComparison]::OrdinalIgnoreCase))
        $inBlockComment = $false

        for ($i = 0; $i -lt $lines.Count; $i++) {
            $line = [string]$lines[$i]
            $lineNum = $i + 1

            # Check forbidden R1 boundary patterns (skip self-definition lines and explicit test exclusion assertions)
            if (-not $isSelf -and $forbiddenRegex.IsMatch($line)) {
                $isAllowedTestExclusion = $isTestFile -and (
                    $line -match 'Assert\.|DoesNotContain|NotContains|Forbidden|Excluded|Boundary|ShouldNotContain|R1Boundary|Test-R1Boundary|forbiddenPatterns|disallowedPatterns'
                )
                if (-not $isAllowedTestExclusion) {
                    Add-Violation "R1 forbidden reference in ${relPath}:${lineNum}: $($line.Trim())"
                }
            }

            # Check Thread.Sleep / Task.Run inside ForbiddenRitesSuite C# files (stripping // and /* ... */ comments)
            if ($isForbiddenRitesCs) {
                $codeOnly = Get-CSharpCodeWithoutComments -Line $line -InBlockComment ([ref]$inBlockComment)
                if (-not [string]::IsNullOrWhiteSpace($codeOnly) -and $blockingCallRegex.IsMatch($codeOnly)) {
                    Add-Violation "Blocking call (Thread.Sleep/Task.Run) in ${relPath}:${lineNum}: $($line.Trim())"
                }
            }
        }
    }
}

# 3. Verify <Private>false</Private> on DreamPoeBot, log4net, Newtonsoft.Json across ForbiddenRitesSuite & DPBMcpEval
$hostAssemblies = @("DreamPoeBot", "log4net", "Newtonsoft.Json")
$xmlTargets = [System.Collections.Generic.List[string]]::new()
$suiteProps = Join-Path $RepoRoot "ForbiddenRitesSuite\Directory.Build.props"
if (Test-Path $suiteProps) { $xmlTargets.Add($suiteProps) }
foreach ($projDir in @("ForbiddenRitesSuite", "DPBMcpEval")) {
    $p = Join-Path $RepoRoot $projDir
    if (Test-Path $p) {
        Get-ChildItem -Path $p -Recurse -Filter "*.csproj" | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } | ForEach-Object {
            $xmlTargets.Add($_.FullName)
        }
    }
}

$sawDpbPrivateFalse = $false
foreach ($xmlPath in $xmlTargets) {
    $relXml = Get-RelPath $RepoRoot $xmlPath
    try {
        [xml]$doc = Get-Content -Path $xmlPath -Raw
        $refs = $doc.SelectNodes("//Reference")
        foreach ($ref in $refs) {
            $incRaw = $ref.GetAttribute("Include")
            $inc = if ($null -ne $incRaw) { $incRaw.Split(',')[0].Trim() } else { "" }
            if ($hostAssemblies -contains $inc) {
                $privNode = $ref.SelectSingleNode("Private")
                $privVal = if ($privNode) { $privNode.InnerText.Trim().ToLowerInvariant() } else { "" }
                if ($privVal -ne "false") {
                    Add-Violation "Missing <Private>false</Private> for host reference '$inc' in $relXml"
                } elseif ($inc -eq "DreamPoeBot") {
                    $sawDpbPrivateFalse = $true
                }
            }
        }
    } catch {
        Add-Violation "Failed to parse XML project file ${relXml}: $($_.Exception.Message)"
    }
}

if (-not $sawDpbPrivateFalse) {
    Add-Violation "No <Reference Include='DreamPoeBot'><Private>false</Private> declaration found in ForbiddenRitesSuite or DPBMcpEval."
}

# 4. Verify Plugins\* across DPB2_Live, extracted SDKs, and explicit -DpbDirectory contains no copied host DLLs
$hostDllNames = @("DreamPoeBot.dll", "SoftMagic.dll", "RecastManaged.dll", "log4net.dll", "Newtonsoft.Json.dll")
$pluginRootsToCheck = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($sdkDir in $candidateDirs) {
    [void]$pluginRootsToCheck.Add([System.IO.Path]::GetFullPath((Join-Path $sdkDir "Plugins")))
}
foreach ($relSdk in @("DPB2_Live", "extracted\DPB2_0.4.5.104", "extracted\DPB2_0.4.5.106", "extracted\DPB2_0.4.5.107")) {
    [void]$pluginRootsToCheck.Add([System.IO.Path]::GetFullPath((Join-Path $RepoRoot (Join-Path $relSdk "Plugins"))))
}

foreach ($pluginsDir in $pluginRootsToCheck) {
    if (Test-Path $pluginsDir -PathType Container) {
        $pluginDlls = Get-ChildItem -Path $pluginsDir -Recurse -Filter "*.dll" -File -ErrorAction SilentlyContinue
        foreach ($dll in $pluginDlls) {
            if ($hostDllNames -contains $dll.Name) {
                $relDll = Get-RelPath $RepoRoot $dll.FullName
                Add-Violation "Copied DPB2 host DLL found inside plugin folder: $relDll"
            }
        }
    }
}

$passed = ($violations.Count -eq 0)
$summary = [pscustomobject]@{
    Passed = $passed
    FilesScanned = $filesScanned
    SdkChecks = $sdkChecks
    ViolationCount = $violations.Count
    Violations = $violations
}

if ($JsonOutput) {
    $summary | ConvertTo-Json -Depth 5
} else {
    Write-Host "=== R1 Boundary & Build Hygiene Scan ===" -ForegroundColor Cyan
    foreach ($s in $sdkChecks) {
        $status = if ($s.Passed) { "PASS" } else { "FAIL" }
        Write-Host "[$status] SDK: $($s.Directory) (DreamPoeBot.dll=$($s.DreamPoeBotVersion))"
    }
    Write-Host "Scanned $filesScanned source/config files; checked $($xmlTargets.Count) project/props XML files."
    if ($passed) {
        Write-Host "[PASS] R1 boundary check passed with 0 violations." -ForegroundColor Green
    } else {
        Write-Host "[FAIL] R1 boundary check found $($violations.Count) violation(s):" -ForegroundColor Red
        foreach ($v in $violations) {
            Write-Host "  - $v" -ForegroundColor Red
        }
    }
}

if (-not $passed) {
    exit 1
}
exit 0
