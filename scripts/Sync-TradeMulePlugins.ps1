param(
    [string]$TradeMuleDpbAppDir = $env:MULTIABF_DPB_APP_DIR,
    [string]$SourcePluginsDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "DPB2_Live\Plugins"),
    [string[]]$Extensions = @("ForbiddenRitesBot", "ForbiddenRitesMover", "ForbiddenRitesRoutine", "SquirechairRoutine")
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($TradeMuleDpbAppDir)) {
    $profilesRoot = Join-Path $env:LOCALAPPDATA "MultiABF\data\profiles"
    if (Test-Path $profilesRoot) {
        $detected = Get-ChildItem -Path $profilesRoot -Directory -ErrorAction SilentlyContinue |
            ForEach-Object { Join-Path $_.FullName "dpb\application" } |
            Where-Object { Test-Path $_ } |
            Select-Object -First 1
        if ($detected) { $TradeMuleDpbAppDir = $detected }
    }
}

if ([string]::IsNullOrWhiteSpace($TradeMuleDpbAppDir) -or -not (Test-Path $TradeMuleDpbAppDir)) {
    throw "TradeMule DPB2 application dir not found. Pass -TradeMuleDpbAppDir or set `$env:MULTIABF_DPB_APP_DIR."
}

foreach ($ext in $Extensions) {
    $src = Join-Path $SourcePluginsDir $ext
    $dst = Join-Path $TradeMuleDpbAppDir "Plugins\$ext"
    if (-not (Test-Path $src)) {
        Write-Warning "Skipping missing source extension: $src"
        continue
    }
    New-Item -ItemType Directory -Force -Path $dst | Out-Null
    Copy-Item -Path (Join-Path $src "*") -Destination $dst -Recurse -Force -Exclude "*.pdb"
    Write-Host "[SYNC] $ext -> $dst"
}

# Never touch TradeMule Settings\ or remove Squirechair_Autobomber_1_0.json
Write-Host "[OK] Synced $($Extensions -join ', ') to TradeMule without modifying Settings\."
