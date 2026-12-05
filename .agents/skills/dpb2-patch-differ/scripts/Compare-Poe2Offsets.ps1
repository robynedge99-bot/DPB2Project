<#
.SYNOPSIS
    Compares two poe2-explicit-field-offsets.json files and reports added/removed structs
    and shifted [FieldOffset(0x...)] values across DreamPoeBot2 / PoE2 patches.

.PARAMETER BaselineJson
    Path to the baseline poe2-explicit-field-offsets.json file.

.PARAMETER TargetJson
    Path to the new/target poe2-explicit-field-offsets.json file.
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$BaselineJson,

    [Parameter(Mandatory = $true)]
    [string]$TargetJson
)

$ErrorActionPreference = "Stop"
$base = Get-Content $BaselineJson -Raw | ConvertFrom-Json
$targ = Get-Content $TargetJson -Raw | ConvertFrom-Json

Write-Host "[DIFF] Comparing PoE2 Explicit Field Offsets:" -ForegroundColor Cyan
Write-Host "   Baseline: $($base.artifact_sha256) ($($base.class_layout_count) ClassLayouts, $($base.field_layout_count) FieldLayouts)"
Write-Host "   Target  : $($targ.artifact_sha256) ($($targ.class_layout_count) ClassLayouts, $($targ.field_layout_count) FieldLayouts)"

$baseMap = @{}
foreach ($f in $base.field_layouts) {
    $key = "$($f.TypePath)::$($f.FieldName)"
    $baseMap[$key] = $f
}

$targMap = @{}
foreach ($f in $targ.field_layouts) {
    $key = "$($f.TypePath)::$($f.FieldName)"
    $targMap[$key] = $f
}

$shifted = @()
$added = @()
$removed = @()

foreach ($k in $targMap.Keys) {
    if ($baseMap.ContainsKey($k)) {
        $bf = $baseMap[$k]
        $tf = $targMap[$k]
        if ($bf.FieldOffsetDec -ne $tf.FieldOffsetDec) {
            $shifted += [PSCustomObject]@{
                Field     = $k
                OldOffset = $bf.FieldOffsetHex
                NewOffset = $tf.FieldOffsetHex
                Delta     = $tf.FieldOffsetDec - $bf.FieldOffsetDec
            }
        }
    } else {
        $added += $targMap[$k]
    }
}

foreach ($k in $baseMap.Keys) {
    if (-not $targMap.ContainsKey($k)) {
        $removed += $baseMap[$k]
    }
}

Write-Host "`n[SHIFTED] Shifted Field Offsets ($($shifted.Count)):" -ForegroundColor Yellow
$shifted | Format-Table -AutoSize

Write-Host "[ADDED] Added Explicit Fields ($($added.Count)):" -ForegroundColor Green
$added | Select-Object TypePath, FieldName, FieldOffsetHex | Format-Table -AutoSize

Write-Host "[REMOVED] Removed Explicit Fields ($($removed.Count)):" -ForegroundColor Red
$removed | Select-Object TypePath, FieldName, FieldOffsetHex | Format-Table -AutoSize
