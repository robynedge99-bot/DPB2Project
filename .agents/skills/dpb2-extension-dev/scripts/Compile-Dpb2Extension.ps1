<#
.SYNOPSIS
    Compiles DPB2 C# Extensions (IBot, IRoutine, IPlayerMover, IPlugin, ITask) against DreamPoeBot.dll.
    Automatically uses "C:\Program Files\dotnet\dotnet.exe build" when an SDK is present, with a direct
    Roslyn (csc.dll) fallback against DPB2_Live\DreamPoeBot.dll (0.4.5.107).

.PARAMETER ProjectPath
    Path to a single .csproj file or project directory (e.g., dpb2-academy-starter\AcademyObserver).

.PARAMETER SolutionRoot
    Path to a folder containing multiple extension projects (e.g., dpb2-academy-starter).

.PARAMETER DpbDirectory
    Path to the DPB2 folder containing DreamPoeBot.dll, log4net.dll, and Newtonsoft.Json.dll.
    Defaults to <WORKSPACE_ROOT>\DPB2_Live.
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$ProjectPath = "",

    [Parameter(Mandatory = $false)]
    [string]$SolutionRoot = "",

    [Parameter(Mandatory = $false)]
    [string]$DpbDirectory = "",

    [Parameter(Mandatory = $false)]
    [string]$Configuration = "Release",

    [Parameter(Mandatory = $false)]
    [string]$LivePluginsDirectory = "",

    [Parameter(Mandatory = $false)]
    [string]$ExtractedPluginsDirectory = ""
)

$ScriptRepoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
if ([string]::IsNullOrWhiteSpace($DpbDirectory)) {
    $DpbDirectory = if (Test-Path "$ScriptRepoRoot\DPB2_Live\DreamPoeBot.dll") { "$ScriptRepoRoot\DPB2_Live" } elseif (Test-Path "$ScriptRepoRoot\extracted\DPB2_0.4.5.107\DreamPoeBot.dll") { "$ScriptRepoRoot\extracted\DPB2_0.4.5.107" } elseif (Test-Path "$ScriptRepoRoot\extracted\DPB2_0.4.5.106\DreamPoeBot.dll") { "$ScriptRepoRoot\extracted\DPB2_0.4.5.106" } else { "$ScriptRepoRoot\extracted\DPB2_0.4.5.104" }
}
if ([string]::IsNullOrWhiteSpace($LivePluginsDirectory)) {
    $LivePluginsDirectory = "$ScriptRepoRoot\DPB2_Live\Plugins"
}
if ([string]::IsNullOrWhiteSpace($ExtractedPluginsDirectory)) {
    $ExtractedPluginsDirectory = if (Test-Path "$ScriptRepoRoot\extracted\DPB2_0.4.5.107\Plugins") { "$ScriptRepoRoot\extracted\DPB2_0.4.5.107\Plugins" } elseif (Test-Path "$ScriptRepoRoot\extracted\DPB2_0.4.5.106\Plugins") { "$ScriptRepoRoot\extracted\DPB2_0.4.5.106\Plugins" } elseif (Test-Path "$ScriptRepoRoot\extracted\DPB2_0.4.5.104\Plugins") { "$ScriptRepoRoot\extracted\DPB2_0.4.5.104\Plugins" } else { "$ScriptRepoRoot\DPB2_Live\Plugins" }
}

$ErrorActionPreference = "Stop"
$dotnetExe = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $dotnetExe)) {
    $dotnetExe = "dotnet"
}

if (-not (Test-Path (Join-Path $DpbDirectory "DreamPoeBot.dll"))) {
    throw "DreamPoeBot.dll not found in DpbDirectory: $DpbDirectory"
}

$projects = @()
if (-not [string]::IsNullOrWhiteSpace($ProjectPath)) {
    if (Test-Path $ProjectPath -PathType Container) {
        $projects += Get-ChildItem -Path $ProjectPath -Filter "*.csproj" | Select-Object -ExpandProperty FullName
    } else {
        $projects += (Resolve-Path $ProjectPath).Path
    }
} elseif (-not [string]::IsNullOrWhiteSpace($SolutionRoot)) {
    $projects += Get-ChildItem -Path $SolutionRoot -Filter "*.csproj" -Recurse | Select-Object -ExpandProperty FullName
} else {
    $defaultStarter = Join-Path $ScriptRepoRoot "dpb2-academy-starter"
    $projects += Get-ChildItem -Path $defaultStarter -Filter "*.csproj" -Recurse | Select-Object -ExpandProperty FullName
}

if ($projects.Count -eq 0) {
    throw "No .csproj files found to compile."
}

$sdks = & $dotnetExe --list-sdks 2>$null
$hasSdk = -not [string]::IsNullOrWhiteSpace(($sdks -join ""))

foreach ($proj in $projects) {
    $projName = [System.IO.Path]::GetFileNameWithoutExtension($proj)
    $projDir = Split-Path -Parent $proj
    Write-Host "[BUILD] Compiling DPB2 Extension: $projName ($proj)" -ForegroundColor Cyan

    if ($hasSdk) {
        & $dotnetExe build $proj -c $Configuration -nologo "-p:DpbDirectory=$DpbDirectory"
        if ($LASTEXITCODE -ne 0) {
            throw "Build failed for $projName (exit code $LASTEXITCODE)"
        }
        $builtDll = Join-Path $projDir "bin\$Configuration\$projName.dll"
        if (-not (Test-Path $builtDll)) {
            $builtDll = Join-Path $projDir "bin\$Configuration\net10.0-windows\$projName.dll"
        }
        if (-not (Test-Path $builtDll)) {
            $builtDll = Join-Path $projDir "bin\$projName.dll"
        }
        $legacyExtractedPlugins = "$ScriptRepoRoot\extracted\DPB2_0.4.5.104\Plugins"
        $destBases = @()
        if (Test-Path $LivePluginsDirectory) { $destBases += $LivePluginsDirectory }
        if ((Test-Path $ExtractedPluginsDirectory) -and ($destBases -notcontains $ExtractedPluginsDirectory)) { $destBases += $ExtractedPluginsDirectory }
        if ((Test-Path $legacyExtractedPlugins) -and ($destBases -notcontains $legacyExtractedPlugins)) { $destBases += $legacyExtractedPlugins }

        if ((Test-Path $builtDll) -and ($destBases.Count -gt 0)) {
            foreach ($destBase in $destBases) {
                $targetDest = Join-Path $destBase $projName
                New-Item -ItemType Directory -Force -Path $targetDest | Out-Null
                Copy-Item -Path $builtDll -Destination (Join-Path $targetDest "$projName.dll") -Force
                Get-ChildItem -Path $projDir -File | Where-Object { $_.Extension -in @(".cs", ".json") } | ForEach-Object {
                    Copy-Item -Path $_.FullName -Destination (Join-Path $targetDest $_.Name) -Force
                }
                Write-Host "   [SYNC] Deployed $projName (.dll, .cs, .json) -> $targetDest" -ForegroundColor DarkGreen
            }
        }
    } else {
        $cscDll = Get-ChildItem -Path "C:\Program Files\dotnet\sdk" -Filter "csc.dll" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
        if (-not $cscDll) {
            throw "Neither dotnet SDK nor Roslyn csc.dll was found."
        }
        $outDir = Join-Path (Split-Path -Parent $projDir) "artifacts\Plugins\$projName"
        New-Item -ItemType Directory -Force $outDir | Out-Null
        $outDll = Join-Path $outDir "$projName.dll"
        $csFiles = Get-ChildItem -Path $projDir -Filter "*.cs" -Recurse | Where-Object { $_.FullName -notmatch '\\obj\\|\\bin\\' } | Select-Object -ExpandProperty FullName
        $netCoreDir = Get-ChildItem -Path "C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.*", "C:\Program Files\dotnet\shared\Microsoft.NETCore.App\8.*" -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
        $wpfDir = Get-ChildItem -Path "C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\10.*", "C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\8.*" -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
        $refs = @()
        $refs += Get-ChildItem -Path $netCoreDir -Filter "System.*.dll" | ForEach-Object { "-r:$($_.FullName)" }
        $refs += "-r:$(Join-Path $netCoreDir 'mscorlib.dll')"
        $refs += "-r:$(Join-Path $netCoreDir 'netstandard.dll')"
        $refs += "-r:$(Join-Path $wpfDir 'PresentationFramework.dll')"
        $refs += "-r:$(Join-Path $wpfDir 'PresentationCore.dll')"
        $refs += "-r:$(Join-Path $wpfDir 'WindowsBase.dll')"
        $refs += "-r:$(Join-Path $wpfDir 'System.Xaml.dll')"
        $refs += "-r:$(Join-Path $DpbDirectory 'DreamPoeBot.dll')"
        $refs += "-r:$(Join-Path $DpbDirectory 'log4net.dll')"
        $refs += "-r:$(Join-Path $DpbDirectory 'Newtonsoft.Json.dll')"
        & $dotnetExe exec $cscDll -target:library -platform:x64 -out:$outDll -deterministic -optimize+ @refs @csFiles
        if ($LASTEXITCODE -ne 0) {
            throw "Roslyn fallback compilation failed for $projName"
        }
        Write-Host "   -> $outDll" -ForegroundColor Green

        $legacyExtractedPlugins = "$ScriptRepoRoot\extracted\DPB2_0.4.5.104\Plugins"
        $destBases = @()
        if (Test-Path $LivePluginsDirectory) { $destBases += $LivePluginsDirectory }
        if ((Test-Path $ExtractedPluginsDirectory) -and ($destBases -notcontains $ExtractedPluginsDirectory)) { $destBases += $ExtractedPluginsDirectory }
        if ((Test-Path $legacyExtractedPlugins) -and ($destBases -notcontains $legacyExtractedPlugins)) { $destBases += $legacyExtractedPlugins }
        if ((Test-Path $outDll) -and ($destBases.Count -gt 0)) {
            foreach ($destBase in $destBases) {
                $targetDest = Join-Path $destBase $projName
                New-Item -ItemType Directory -Force -Path $targetDest | Out-Null
                Copy-Item -Path $outDll -Destination (Join-Path $targetDest "$projName.dll") -Force
                Get-ChildItem -Path $projDir -File | Where-Object { $_.Extension -in @(".cs", ".json") } | ForEach-Object {
                    Copy-Item -Path $_.FullName -Destination (Join-Path $targetDest $_.Name) -Force
                }
                Write-Host "   [SYNC] Deployed $projName (.dll, .cs, .json) -> $targetDest" -ForegroundColor DarkGreen
            }
        }
    }
}

Write-Host "[OK] Successfully compiled $($projects.Count) DPB2 extension project(s)." -ForegroundColor Green
