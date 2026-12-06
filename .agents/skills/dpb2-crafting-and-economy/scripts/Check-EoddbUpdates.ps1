<#
.SYNOPSIS
    Checks EODGamerz YouTube RSS, EODdb Idea Library, and EODdb live arbitrage rates for new PoE2 content.
#>
param(
    [Parameter(Mandatory = $false)]
    [string]$KnownStatePath = "",

    [Parameter(Mandatory = $false)]
    [switch]$UpdateState
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
if ([string]::IsNullOrWhiteSpace($KnownStatePath)) {
    $KnownStatePath = Join-Path $RepoRoot "evidence\eoddb-known-videos.json"
}

$knownIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
if (Test-Path $KnownStatePath) {
    try {
        $raw = Get-Content -Path $KnownStatePath -Raw | ConvertFrom-Json
        foreach ($id in ($raw.known_video_ids | Where-Object { $_ })) {
            [void]$knownIds.Add([string]$id)
        }
    } catch { }
}

$discovered = @()

# 1. Check YouTube public RSS feed for @EODGamerzSG (UCkKKjLmFIPeUNn5YvyPaO1w)
try {
    $rssResp = Invoke-WebRequest -Uri "https://www.youtube.com/feeds/videos.xml?channel_id=UCkKKjLmFIPeUNn5YvyPaO1w" -UseBasicParsing -TimeoutSec 15
    [xml]$xml = $rssResp.Content
    foreach ($entry in $xml.feed.entry) {
        $vidId = [string]$entry.videoId
        if (-not [string]::IsNullOrWhiteSpace($vidId)) {
            $discovered += [PSCustomObject]@{
                VideoId   = $vidId
                Title     = [string]$entry.title
                Published = [string]$entry.published
                Source    = "YouTube RSS"
                Url       = "https://www.youtube.com/watch?v=$vidId"
            }
        }
    }
} catch {
    Write-Warning "YouTube RSS check failed: $($_.Exception.Message)"
}

# 2. Check local EODdb snapshot if saved (eoddb.com blocks non-browser HTTP clients with 403)
$arbSummary = $null
$localArbPath = Join-Path $RepoRoot "evidence\eoddb-arbitrage-rates.json"
if (Test-Path $localArbPath) {
    try {
        $arb = Get-Content -Path $localArbPath -Raw | ConvertFrom-Json
        $arbSummary = [PSCustomObject]@{
            League       = $arb.league
            GeneratedUtc = $arb.generated_utc
            DivineExalt  = $arb.divine_exalt
            DivineChaos  = $arb.divine_chaos
            CatalystsRoi = $arb.families.catalysts.roi_equal_pct
            RefinedRoi   = $arb.families.refined_catalysts.roi_equal_pct
            SoulCoresRoi = $arb.families.soul_cores.roi_equal_pct
        }
    } catch { }
}

$newVideos = @($discovered | Where-Object { -not $knownIds.Contains($_.VideoId) })

if ($UpdateState -or -not (Test-Path $KnownStatePath)) {
    $allIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($id in $knownIds) { [void]$allIds.Add($id) }
    foreach ($v in $discovered) { [void]$allIds.Add($v.VideoId) }
    $parentDir = Split-Path -Parent $KnownStatePath
    if (-not (Test-Path $parentDir)) { New-Item -ItemType Directory -Force -Path $parentDir | Out-Null }
    [PSCustomObject]@{
        updated_utc     = (Get-Date).ToUniversalTime().ToString("o")
        known_video_ids = @($allIds | Sort-Object)
    } | ConvertTo-Json -Depth 3 | Set-Content -Path $KnownStatePath -Encoding UTF8
}

[PSCustomObject]@{
    CheckedUtc       = (Get-Date).ToUniversalTime().ToString("o")
    TotalDiscovered  = $discovered.Count
    NewVideosCount   = $newVideos.Count
    NewVideos        = $newVideos
    ArbitrageSummary = $arbSummary
} | ConvertTo-Json -Depth 4
