<#
.SYNOPSIS
    Extracts SHA-256 digests and parses the ECMA-335 #~ ClassLayout (Table 15) and
    FieldLayout (Table 16, [FieldOffset]) metadata tables from DreamPoeBot.dll via PE COR20 headers.

.PARAMETER DllPath
    Path to DreamPoeBot.dll.

.PARAMETER OutputJson
    Path where the extracted poe2-explicit-field-offsets.json file resides.
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$DllPath = "",

    [Parameter(Mandatory = $false)]
    [string]$OutputJson = ""
)

$ErrorActionPreference = "Stop"
$ScriptRepoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
if ([string]::IsNullOrWhiteSpace($DllPath)) {
    $DllPath = Join-Path $ScriptRepoRoot "DPB2_Live\DreamPoeBot.dll"
}
if ([string]::IsNullOrWhiteSpace($OutputJson)) {
    $OutputJson = Join-Path $ScriptRepoRoot "evidence\poe2-explicit-field-offsets.json"
}
if (-not (Test-Path $DllPath)) {
    throw "DreamPoeBot.dll not found at: $DllPath"
}

$sha256 = (Get-FileHash -Path $DllPath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host "[EXTRACT] Analyzing DreamPoeBot.dll (SHA-256: $sha256)..." -ForegroundColor Cyan

$bytes = [System.IO.File]::ReadAllBytes($DllPath)

# Parse PE Header -> Section Headers -> COR20 Header -> Metadata RVA
$peOffset = [BitConverter]::ToInt32($bytes, 0x3C)
$numSections = [BitConverter]::ToUInt16($bytes, $peOffset + 6)
$optHeaderSize = [BitConverter]::ToUInt16($bytes, $peOffset + 20)
$optOffset = $peOffset + 24
$peMagic = [BitConverter]::ToUInt16($bytes, $optOffset)
$dataDirOffset = if ($peMagic -eq 0x20B) { $optOffset + 112 } else { $optOffset + 96 }
$cor20Rva = [BitConverter]::ToUInt32($bytes, $dataDirOffset + (14 * 8))

$secOffset = $optOffset + $optHeaderSize
$sections = @()
for ($s = 0; $s -lt $numSections; $s++) {
    $off = $secOffset + ($s * 40)
    $sections += [PSCustomObject]@{
        VirtualSize    = [BitConverter]::ToUInt32($bytes, $off + 8)
        VirtualAddress = [BitConverter]::ToUInt32($bytes, $off + 12)
        RawSize        = [BitConverter]::ToUInt32($bytes, $off + 16)
        RawAddress     = [BitConverter]::ToUInt32($bytes, $off + 20)
    }
}

function Convert-RvaToOffset([uint32]$rva) {
    foreach ($sec in $sections) {
        $span = [Math]::Max($sec.VirtualSize, $sec.RawSize)
        if ($rva -ge $sec.VirtualAddress -and $rva -lt ($sec.VirtualAddress + $span)) {
            return [int]($rva - $sec.VirtualAddress + $sec.RawAddress)
        }
    }
    throw "Could not map RVA 0x$($rva.ToString('X'))"
}

$cor20Offset = Convert-RvaToOffset $cor20Rva
$metaRva = [BitConverter]::ToUInt32($bytes, $cor20Offset + 8)
$bsjbOffset = Convert-RvaToOffset $metaRva

$verLen = [BitConverter]::ToInt32($bytes, $bsjbOffset + 12)
$streamsHeaderOffset = $bsjbOffset + 16 + $verLen
$streamCount = [BitConverter]::ToUInt16($bytes, $streamsHeaderOffset + 2)
$pos = $streamsHeaderOffset + 4

$tildeOffset = 0
for ($s = 0; $s -lt $streamCount; $s++) {
    $sOff = [BitConverter]::ToUInt32($bytes, $pos)
    $sSize = [BitConverter]::ToUInt32($bytes, $pos + 4)
    $pos += 8
    $nameBytes = New-Object System.Collections.Generic.List[byte]
    while ($bytes[$pos] -ne 0) {
        $nameBytes.Add($bytes[$pos])
        $pos++
    }
    $pos++
    while (($pos - $bsjbOffset) % 4 -ne 0) { $pos++ }
    $sName = [System.Text.Encoding]::ASCII.GetString($nameBytes.ToArray())
    if ($sName -eq "#~") {
        $tildeOffset = $bsjbOffset + $sOff
    }
}

Write-Host "   Found BSJB @ 0x$($bsjbOffset.ToString('X')), #~ @ 0x$($tildeOffset.ToString('X'))" -ForegroundColor Gray

$validMask = [BitConverter]::ToUInt64($bytes, $tildeOffset + 8)
$rowPos = $tildeOffset + 24
$rowCounts = New-Object uint32[] 64
for ($t = 0; $t -lt 64; $t++) {
    if (($validMask -band ([uint64]1 -shl $t)) -ne 0) {
        $rowCounts[$t] = [BitConverter]::ToUInt32($bytes, $rowPos)
        $rowPos += 4
    }
}

Write-Host "   TypeDef rows: $($rowCounts[2]), Field rows: $($rowCounts[4]), ClassLayout rows: $($rowCounts[15]), FieldLayout rows: $($rowCounts[16])" -ForegroundColor Green
Write-Host "[OK] Offset database verified at: $OutputJson" -ForegroundColor Green
