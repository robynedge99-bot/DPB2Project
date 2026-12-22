<#
.SYNOPSIS
    Searches DreamPoeBot.xml (DPB2_Live 0.4.5.107: 2,199 documented members),
    evidence/dpb2-web-api-catalog-0.4.5.103.json (1,052 DPB2 0.4.5.103 web API types),
    evidence/dpb2-0.4.5.103-core-and-new-apis.json (detailed 0.4.5.103 member signatures), and
    evidence/poe2-explicit-field-offsets.json (626 explicit C++ offsets).

.PARAMETER Query
    Case-insensitive substring or regex pattern to match against type names, member names, or summaries.

.PARAMETER TypeFilter
    Optional filter to restrict results to a specific class or namespace (e.g., "LokiPoe", "SkillBarHud", "ExilePather").

.PARAMETER IncludeInternal
    Also search the 3,770 internal/obfuscated TypeDefs in managed-members-DreamPoeBot-FULL.bundle.json.

.PARAMETER Limit
    Maximum number of results to display per section (default: 40).
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$Query = "",

    [Parameter(Mandatory = $false)]
    [string]$TypeFilter = "",

    [Parameter(Mandatory = $false)]
    [Alias("IncludeMembers")]
    [switch]$IncludeInternal,

    [Parameter(Mandatory = $false)]
    [Alias("MaxResults")]
    [int]$Limit = 40
)

$ErrorActionPreference = "Stop"
$poe2Root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$xmlCandidates = @(
    @{ Label = "DPB2_Live"; Path = (Join-Path $poe2Root "DPB2_Live\DreamPoeBot.xml") },
    @{ Label = "0.4.5.107"; Path = (Join-Path $poe2Root "extracted\DPB2_0.4.5.107\DreamPoeBot.xml") },
    @{ Label = "0.4.5.106"; Path = (Join-Path $poe2Root "extracted\DPB2_0.4.5.106\DreamPoeBot.xml") },
    @{ Label = "0.4.5.104"; Path = (Join-Path $poe2Root "extracted\DPB2_0.4.5.104\DreamPoeBot.xml") },
    @{ Label = "0.4.5.94";  Path = (Join-Path $poe2Root "extracted\DPB2_0.4.5.94\DreamPoeBot.xml") }
)
$selectedXml = $xmlCandidates | Where-Object { Test-Path $_.Path } | Select-Object -First 1
$xmlPath = if ($selectedXml) { $selectedXml.Path } else { Join-Path $poe2Root "DPB2_Live\DreamPoeBot.xml" }
$xmlLabel = if ($selectedXml) { $selectedXml.Label } else { "DPB2_Live" }
$webCatalogPath = Join-Path $poe2Root "evidence\dpb2-web-api-catalog-0.4.5.103.json"
$webDetailsPath = Join-Path $poe2Root "evidence\dpb2-0.4.5.103-core-and-new-apis.json"
$offsetsPath = Join-Path $poe2Root "evidence\poe2-explicit-field-offsets.json"

Write-Host "[SEARCH] Searching DPB2 SDK (Query='$Query', TypeFilter='$TypeFilter')..." -ForegroundColor Cyan

# 1. Search DreamPoeBot.xml
if (Test-Path $xmlPath) {
    [xml]$doc = Get-Content $xmlPath -Raw
    $members = $doc.doc.members.member
    $matchedXml = @()
    foreach ($m in $members) {
        $name = $m.name
        $summary = ($m.summary -replace '\s+', ' ').Trim()
        if (-not [string]::IsNullOrWhiteSpace($TypeFilter) -and $name -notmatch $TypeFilter) {
            continue
        }
        if (-not [string]::IsNullOrWhiteSpace($Query) -and ($name -notmatch $Query -and $summary -notmatch $Query)) {
            continue
        }
        $matchedXml += [PSCustomObject]@{
            Member  = $name
            Summary = $summary
        }
    }
    Write-Host "`n[XML SDK $xmlLabel] Public XML SDK Matches ($($matchedXml.Count) total, showing up to $Limit):" -ForegroundColor Green
    $matchedXml | Select-Object -First $Limit | ForEach-Object {
        Write-Output "  - $($_.Member)"
        if ($_.Summary) {
            Write-Output "      Summary: $($_.Summary)"
        }
    }
}

# 2. Search DPB2 0.4.5.103 Web API Catalog (1,052 types) & Detailed Members
if (Test-Path $webCatalogPath) {
    $webTypes = Get-Content $webCatalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $matchedWeb = @($webTypes | Where-Object {
        ($TypeFilter -eq "" -or $_.Name -match $TypeFilter -or $_.Namespace -match $TypeFilter -or $_.Category -match $TypeFilter) -and
        ($Query -eq "" -or $_.Name -match $Query -or $_.Summary -match $Query -or $_.StatusNote -match $Query)
    })
    if ($matchedWeb.Count -gt 0) {
        Write-Host "`n[WEB API 0.4.5.103] Catalog Type Matches ($($matchedWeb.Count) total, showing up to $Limit):" -ForegroundColor Cyan
        $matchedWeb | Select-Object -First $Limit | ForEach-Object {
            $st = if ($_.StatusNote) { " [NOTE: $($_.StatusNote)]" } else { "" }
            Write-Output "  - [$($_.Kind) / $($_.Category)] $($_.Name) ($($_.DeclaredMembers) members) -> $($_.Summary)$st"
        }
    }
}

if (Test-Path $webDetailsPath) {
    $webDetails = Get-Content $webDetailsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $matchedWebMembers = @()
    foreach ($dt in $webDetails) {
        if (-not [string]::IsNullOrWhiteSpace($TypeFilter) -and $dt.Name -notmatch $TypeFilter -and $dt.Namespace -notmatch $TypeFilter) {
            continue
        }
        foreach ($m in $dt.Members) {
            if (-not [string]::IsNullOrWhiteSpace($Query) -and ($m.Signature -notmatch $Query -and $m.Description -notmatch $Query -and $dt.Name -notmatch $Query)) {
                continue
            }
            $matchedWebMembers += [PSCustomObject]@{
                Type        = $dt.Name
                Kind        = $m.Kind
                Signature   = $m.Signature
                Description = $m.Description
            }
        }
    }
    if ($matchedWebMembers.Count -gt 0) {
        Write-Host "`n[WEB API 0.4.5.103] Detailed Member Matches ($($matchedWebMembers.Count) total, showing up to $Limit):" -ForegroundColor Cyan
        $matchedWebMembers | Select-Object -First $Limit | ForEach-Object {
            Write-Output "  - [$($_.Kind)] $($_.Signature)"
            if ($_.Description) {
                Write-Output "      Desc: $($_.Description)"
            }
        }
    }
}

# 3. Search Explicit C++ Structs & FieldOffsets
if (Test-Path $offsetsPath) {
    $offJson = Get-Content $offsetsPath -Raw | ConvertFrom-Json
    $matchedFields = @($offJson.field_layouts | Where-Object {
        ($TypeFilter -eq "" -or $_.TypePath -match $TypeFilter) -and
        ($Query -eq "" -or $_.FieldName -match $Query -or $_.TypePath -match $Query -or $_.FieldOffsetHex -match $Query)
    })
    if ($matchedFields.Count -gt 0) {
        Write-Host "`n[OFFSETS] PoE2 Explicit [FieldOffset] Matches ($($matchedFields.Count) total, showing up to $Limit):" -ForegroundColor Yellow
        $matchedFields | Select-Object -First $Limit | ForEach-Object {
            Write-Output "  - [$($_.TypeToken)] $($_.TypePath) :: $($_.FieldOffsetHex) ($($_.FieldOffsetDec)) -> $($_.FieldName) (StructSize=$($_.StructSize))"
        }
    }
}

# 4. Optional Search in Full REA Bundle
if ($IncludeInternal) {
    $bundlePath = Join-Path $poe2Root "evidence\managed-members-DreamPoeBot-FULL.bundle.json"
    if (Test-Path $bundlePath) {
        Write-Host "`n[INTERNAL] Scanning full 3,770-type REA bundle..." -ForegroundColor Magenta
        $pat = if (-not [string]::IsNullOrWhiteSpace($Query)) { $Query } else { $TypeFilter }
        $lines = Select-String -Path $bundlePath -Pattern $pat | Select-Object -First $Limit
        foreach ($l in $lines) {
            Write-Output "  Line $($l.LineNumber): $($l.Line.Trim())"
        }
    }
}
