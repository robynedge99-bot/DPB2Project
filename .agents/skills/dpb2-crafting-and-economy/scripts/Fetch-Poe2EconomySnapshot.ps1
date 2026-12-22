param(
    [string]$League = "Conquerors of Wraeclast",
    [string]$OutputPath = ""
)

$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $ScriptRepoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
    $OutputPath = Join-Path $ScriptRepoRoot "evidence\poe2-live-economy-snapshot.json"
}
$headers = @{ "User-Agent" = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) DPB2Studio/1.0" }
$encodedLeague = [uri]::EscapeDataString($League)

$categories = @(
    "Currency",
    "Fragments",
    "Runes",
    "SoulCores",
    "Idols",
    "UncutGems",
    "LineageSupportGems",
    "Essences",
    "Ritual",
    "Delirium",
    "Breach",
    "Expedition",
    "Abyss"
)

$snapshot = [ordered]@{
    captured_at_utc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    league          = $League
    core_rates      = @{}
    categories      = [ordered]@{}
    aurecueil_meta  = @{}
}

Write-Host "[1/2] Fetching 13 poe.ninja PoE2 Exchange categories for league '$League'..." -ForegroundColor Cyan
foreach ($cat in $categories) {
    $url = "https://poe.ninja/poe2/api/economy/exchange/current/overview?league=$encodedLeague&type=$cat"
    try {
        $resp = Invoke-RestMethod -Uri $url -Headers $headers -Method Get -TimeoutSec 15
        if ($resp.core -and $resp.core.rates -and $snapshot.core_rates.Count -eq 0) {
            $snapshot.core_rates = @{
                primary   = $resp.core.primary
                secondary = $resp.core.secondary
                rates     = $resp.core.rates
            }
        }
        $itemMap = @{}
        if ($resp.items) {
            foreach ($it in $resp.items) {
                $itemMap[$it.id] = $it.name
            }
        }
        $rows = @()
        if ($resp.lines) {
            foreach ($line in $resp.lines) {
                $rows += [ordered]@{
                    id               = $line.id
                    name             = if ($itemMap.ContainsKey($line.id)) { $itemMap[$line.id] } else { $line.id }
                    primaryValue     = $line.primaryValue
                    maxVolumeCurrency = $line.maxVolumeCurrency
                    maxVolumeRate    = $line.maxVolumeRate
                    totalChange7d    = if ($line.sparkline) { $line.sparkline.totalChange } else { 0 }
                }
            }
        }
        $snapshot.categories[$cat] = [ordered]@{
            count = $rows.Count
            items = $rows
        }
        Write-Host ("  + {0,-20} : {1,4} items" -f $cat, $rows.Count) -ForegroundColor Green
    } catch {
        Write-Warning "  ! Failed to fetch category '$cat': $($_.Exception.Message)"
    }
}

Write-Host "[2/2] Checking data.aurecueil.uk public R2 index..." -ForegroundColor Cyan
try {
    $idx = Invoke-RestMethod -Uri "https://data.aurecueil.uk/index.json" -Headers $headers -Method Get -TimeoutSec 15
    $snapshot.aurecueil_meta = $idx.poe2
    Write-Host "  + data.aurecueil.uk/index.json OK (Last Updated: $($idx.poe2.updated))" -ForegroundColor Green
} catch {
    Write-Warning "  ! Failed to fetch data.aurecueil.uk/index.json: $($_.Exception.Message)"
}

$json = $snapshot | ConvertTo-Json -Depth 8
$parentDir = Split-Path -Parent $OutputPath
if (-not (Test-Path $parentDir)) { New-Item -ItemType Directory -Path $parentDir -Force | Out-Null }
[System.IO.File]::WriteAllText($OutputPath, $json, [System.Text.Encoding]::UTF8)
Write-Host "Saved unified PoE2 economy snapshot to: $OutputPath" -ForegroundColor Cyan
