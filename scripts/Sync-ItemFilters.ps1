<#
.SYNOPSIS
    Syncs staged PoE2 .filter files from ItemFilters/ to the Windows Path of Exile 2 filter directory
    and verifies byte-for-byte SHA-256 parity while preserving existing user filters.
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$SourceDir = "",

    [Parameter(Mandatory = $false)]
    [string]$TargetDir = "",

    [Parameter(Mandatory = $false)]
    [switch]$SkipMultiAbf
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($SourceDir)) {
    $SourceDir = Join-Path $repoRoot "ItemFilters"
}
$explicitTarget = -not [string]::IsNullOrWhiteSpace($TargetDir)
if (-not $explicitTarget) {
    $TargetDir = Join-Path $env:USERPROFILE "Documents\My Games\Path of Exile 2"
}

$targetDirs = @($TargetDir)
if (-not $explicitTarget -and -not $SkipMultiAbf -and -not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
    $directRoot = Join-Path $env:LOCALAPPDATA "MultiABF\data\direct-profiles"
    if (Test-Path $directRoot) {
        Get-ChildItem -Path $directRoot -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $slotDoc = Join-Path $_.FullName "Documents\My Games\Path of Exile 2"
            if ((Test-Path $slotDoc) -and ($targetDirs -notcontains $slotDoc)) {
                $targetDirs += $slotDoc
            }
        }
    }
}

if (-not (Test-Path $SourceDir)) {
    throw "Source filter directory not found: $SourceDir"
}

$filters = Get-ChildItem -Path $SourceDir -Filter "*.filter" -File | Sort-Object Name
if ($filters.Count -eq 0) {
    throw "No .filter files found in $SourceDir"
}

$allVerified = $true
foreach ($dir in $targetDirs) {
    if (-not (Test-Path $dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    foreach ($src in $filters) {
        $dstPath = Join-Path $dir $src.Name
        Copy-Item -Path $src.FullName -Destination $dstPath -Force

        if (-not (Test-Path $dstPath)) {
            Write-Error "Failed to copy '$($src.Name)' to '$dstPath'."
            $allVerified = $false
            continue
        }

        $srcBytes = [System.IO.File]::ReadAllBytes($src.FullName)
        $dstBytes = [System.IO.File]::ReadAllBytes($dstPath)
        $srcHash = (Get-FileHash -Path $src.FullName -Algorithm SHA256).Hash
        $dstHash = (Get-FileHash -Path $dstPath -Algorithm SHA256).Hash

        $byteMatch = ($srcBytes.Length -eq $dstBytes.Length) -and ($srcHash -eq $dstHash)
        if ($byteMatch) {
            for ($i = 0; $i -lt $srcBytes.Length; $i++) {
                if ($srcBytes[$i] -ne $dstBytes[$i]) {
                    $byteMatch = $false
                    break
                }
            }
        }

        if (-not $byteMatch) {
            Write-Error "Verification FAILED for '$($src.Name)' (SHA256 src=$srcHash dst=$dstHash)."
            $allVerified = $false
        } else {
            Write-Host "[SYNC OK] $($src.Name) ($($srcBytes.Length) bytes, SHA256=$srcHash) -> $dstPath" -ForegroundColor Green
        }
    }
}

if (-not $allVerified) {
    exit 1
}

Write-Host "[OK] Synced and verified $($filters.Count) PoE2 item filter(s) across $($targetDirs.Count) director(ies) (existing user filters preserved)." -ForegroundColor Cyan
exit 0
