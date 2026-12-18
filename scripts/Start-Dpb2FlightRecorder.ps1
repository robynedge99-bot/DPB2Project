<#
.SYNOPSIS
    Continuous low-overhead live flight recorder for the POE2 / DPB2 stack.
.DESCRIPTION
    Polls DPBMcpEval (:5100/health), Dpb2Supervisor (:5150/api/status), MarketBridge (:17889/api/session-stats
    and /radar/live summary counts), and incrementally tails the active DPB2 log file into a rolling JSONL file.
    Use -SummarizeLastSeconds <N> to print a structured analytics report for the most recent N seconds.
#>
param(
    [int]$IntervalSeconds = 2,
    [int]$DurationSeconds = 1800,
    [string]$OutputPath = (Join-Path (Split-Path -Parent $PSScriptRoot) "captures\live_flight_recorder.jsonl"),
    [int]$SummarizeLastSeconds = 0
)

$ErrorActionPreference = "Continue"

function Get-Percentile {
    param([double[]]$Values, [double]$Percentile)
    if ($null -eq $Values -or $Values.Count -eq 0) { return 0 }
    $sorted = $Values | Sort-Object
    $idx = [int][math]::Ceiling(($Percentile / 100.0) * $sorted.Count) - 1
    if ($idx -lt 0) { $idx = 0 }
    if ($idx -ge $sorted.Count) { $idx = $sorted.Count - 1 }
    return [math]::Round($sorted[$idx], 1)
}

function Parse-Pos {
    param([string]$PosStr)
    if ([string]::IsNullOrWhiteSpace($PosStr)) { return $null }
    $parts = $PosStr.Split(',')
    if ($parts.Length -ne 2) { return $null }
    $x = 0.0; $y = 0.0
    if ([double]::TryParse($parts[0].Trim(), [ref]$x) -and [double]::TryParse($parts[1].Trim(), [ref]$y)) {
        return @{ X = $x; Y = $y }
    }
    return $null
}

if ($SummarizeLastSeconds -gt 0) {
    if (-not (Test-Path -LiteralPath $OutputPath)) {
        Write-Host "No flight recorder file found at: $OutputPath"
        exit 0
    }
    $cutoff = (Get-Date).ToUniversalTime().AddSeconds(-$SummarizeLastSeconds)
    $rows = New-Object System.Collections.Generic.List[object]
    foreach ($line in Get-Content -LiteralPath $OutputPath) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try {
            $obj = $line | ConvertFrom-Json
            $ts = [DateTime]::Parse($obj.ts).ToUniversalTime()
            if ($ts -ge $cutoff) { $rows.Add($obj) }
        } catch { }
    }
    if ($rows.Count -eq 0) {
        Write-Host "No samples in the last ${SummarizeLastSeconds}s."
        exit 0
    }

    $areas = $rows | Where-Object { $_.area } | Select-Object -ExpandProperty area -Unique
    $first = $rows[0]
    $last = $rows[$rows.Count - 1]
    $elapsedSec = ([DateTime]::Parse($last.ts) - [DateTime]::Parse($first.ts)).TotalSeconds
    if ($elapsedSec -lt 1) { $elapsedSec = 1 }

    $xpDelta = 0L
    if ($null -ne $last.xp -and $null -ne $first.xp) { $xpDelta = [long]$last.xp - [long]$first.xp }
    $xpHr = if ($elapsedSec -gt 0) { [math]::Round(($xpDelta / $elapsedSec) * 3600.0 / 1000000.0, 2) } else { 0 }
    $goldDelta = 0L
    if ($null -ne $last.gold -and $null -ne $first.gold) { $goldDelta = [long]$last.gold - [long]$first.gold }

    # Path distance vs net displacement (within same area)
    $totalDist = 0.0
    $netDisp = 0.0
    $sameArea = $true
    $prevPos = $null
    $prevArea = $null
    foreach ($r in $rows) {
        $p = Parse-Pos $r.pos
        if ($null -eq $p) { continue }
        if ($null -ne $prevPos -and $prevArea -eq $r.area) {
            $d = [math]::Sqrt([math]::Pow($p.X - $prevPos.X, 2) + [math]::Pow($p.Y - $prevPos.Y, 2))
            if ($d -lt 400) { $totalDist += $d } # skip intra-zone teleport jumps
        } elseif ($null -ne $prevArea -and $prevArea -ne $r.area) {
            $sameArea = $false
        }
        $prevPos = $p
        $prevArea = $r.area
    }
    $fp = Parse-Pos $first.pos
    $lp = Parse-Pos $last.pos
    if ($sameArea -and $null -ne $fp -and $null -ne $lp) {
        $netDisp = [math]::Sqrt([math]::Pow($lp.X - $fp.X, 2) + [math]::Pow($lp.Y - $fp.Y, 2))
    }
    $pathEff = if ($totalDist -gt 1 -and $sameArea) { [math]::Round(($netDisp / $totalDist) * 100.0, 1) } else { -1 }

    $slowLogic = New-Object System.Collections.Generic.List[double]
    $perfSpikes = 0; $lootTry1 = 0; $lootRetry = 0; $errCount = 0; $warnCount = 0; $resetKeys = 0
    $openUIsSeen = New-Object System.Collections.Generic.HashSet[string]
    $notables = New-Object System.Collections.Generic.List[string]
    foreach ($r in $rows) {
        if ($r.slowLogicMs) {
            foreach ($ms in $r.slowLogicMs) { $slowLogic.Add([double]$ms) }
        }
        $perfSpikes += [int]($r.perfSpikes)
        $lootTry1 += [int]($r.lootTry1)
        $lootRetry += [int]($r.lootRetry)
        $errCount += [int]($r.errCount)
        $warnCount += [int]($r.warnCount)
        $resetKeys += [int]($r.resetKeys)
        if ($r.openUIs) {
            foreach ($ui in $r.openUIs) { [void]$openUIsSeen.Add([string]$ui) }
        }
        if ($r.notables) {
            foreach ($n in $r.notables) {
                if ($notables.Count -lt 25) { $notables.Add([string]$n) }
            }
        }
    }

    $slArr = $slowLogic.ToArray()
    Write-Host "=== FLIGHT RECORDER SUMMARY (last ${SummarizeLastSeconds}s | $($rows.Count) samples | $([math]::Round($elapsedSec,1))s span) ==="
    Write-Host "Areas       : $($areas -join ' -> ')"
    Write-Host "Progress    : Lvl $($first.lvl)->$($last.lvl) | XP% $($first.xpPct)%->$($last.xpPct)% | DeltaXP=$xpDelta (${xpHr}M/hr) | GoldDelta=$goldDelta"
    Write-Host "Movement    : TotalPath=$([math]::Round($totalDist,1))f | NetDisp=$([math]::Round($netDisp,1))f | PathEff=$(if($pathEff -ge 0){"$pathEff%"}else{'n/a (multi-area)'})"
    Write-Host "CombatPerf  : SlowLogic=$($slArr.Count) (p50=$(Get-Percentile $slArr 50)ms, p95=$(Get-Percentile $slArr 95)ms, max=$(Get-Percentile $slArr 100)ms) | PerfSpikes=$perfSpikes"
    Write-Host "Loot & Log  : LootTry1=$lootTry1 | LootRetry=$lootRetry | Errors=$errCount | Warns=$warnCount | ResetKeys=$resetKeys"
    Write-Host "OpenUIsSeen : $(if($openUIsSeen.Count -gt 0){($openUIsSeen -join ', ')}else{'None'})"
    Write-Host "Status      : InGame=$($last.inGame) | Bot=$($last.bot) | Hook=$($last.hook) | Dead=$($last.dead) | HP=$($last.hp) | ES=$($last.es) | Hostiles=$($last.hostiles)"
    if ($notables.Count -gt 0) {
        Write-Host "--- Notable Events (up to 25) ---"
        $notables | ForEach-Object { Write-Host "  $_" }
    }
    exit 0
}

$parentDir = Split-Path -Parent $OutputPath
if ($parentDir -and -not (Test-Path -LiteralPath $parentDir)) {
    New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
}

$endUtc = (Get-Date).ToUniversalTime().AddSeconds($DurationSeconds)
$trackedLogPath = $null
$logOffset = 0L

function Invoke-JsonGet {
    param([string]$Url)
    try {
        return Invoke-RestMethod -Uri $Url -TimeoutSec 2 -ErrorAction Stop
    } catch {
        return $null
    }
}

Write-Host "[FlightRecorder] Starting -> $OutputPath (interval=${IntervalSeconds}s, duration=${DurationSeconds}s)"

while ((Get-Date).ToUniversalTime() -lt $endUtc) {
    $nowUtc = (Get-Date).ToUniversalTime().ToString("o")
    $health = Invoke-JsonGet "http://localhost:5100/health"
    $sup    = Invoke-JsonGet "http://localhost:5150/api/status"
    $sess   = Invoke-JsonGet "http://127.0.0.1:17889/api/session-stats"
    $radar  = Invoke-JsonGet "http://127.0.0.1:17889/radar/live"

    $logPath = $null
    if ($null -ne $sup -and $sup.activeLogFile) {
        $logPath = [string]$sup.activeLogFile
    }

    $slowLogicMs = New-Object System.Collections.Generic.List[int]
    $perfSpikes = 0; $lootTry1 = 0; $lootRetry = 0; $errCount = 0; $warnCount = 0; $resetKeys = 0
    $notables = New-Object System.Collections.Generic.List[string]

    if ($logPath -and (Test-Path -LiteralPath $logPath)) {
        if ($trackedLogPath -ne $logPath) {
            $trackedLogPath = $logPath
            try { $logOffset = (Get-Item -LiteralPath $logPath).Length } catch { $logOffset = 0L }
        } else {
            try {
                $fi = Get-Item -LiteralPath $logPath
                if ($fi.Length -lt $logOffset) { $logOffset = 0L }
                if ($fi.Length -gt $logOffset) {
                    $fs = [System.IO.File]::Open($logPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
                    try {
                        [void]$fs.Seek($logOffset, [System.IO.SeekOrigin]::Begin)
                        $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8)
                        $chunk = $sr.ReadToEnd()
                        $logOffset = $fs.Position
                    } finally {
                        if ($sr) { $sr.Dispose() }
                        $fs.Dispose()
                    }
                    if ($chunk) {
                        foreach ($ln in ($chunk -split "`r?`n")) {
                            if ([string]::IsNullOrWhiteSpace($ln)) { continue }
                            if ($ln -match "Slow Logic\(\)=(\d+)ms") { $slowLogicMs.Add([int]$Matches[1]) }
                            if ($ln -match "\[PerfWatch\] Slow MainCoroutine") { $perfSpikes++ }
                            if ($ln -match "Looting .*try=1/4") { $lootTry1++ }
                            if ($ln -match "Looting .*try=[2-9]/4") { $lootRetry++ }
                            if ($ln -match " ERROR ") { $errCount++; if ($notables.Count -lt 8) { $notables.Add($ln.Trim()) } }
                            if ($ln -match " WARN ") {
                                $warnCount++
                                if ($ln -match "Resetting ") { $resetKeys++ }
                                elseif ($ln -match "Ctrl\+Click on Gem tab|Failed to equip|Blacklisting stalled|PlaceCursorInto returned|did not move|Exception") {
                                    if ($notables.Count -lt 8) { $notables.Add($ln.Trim()) }
                                }
                            }
                            if ($ln -match "Quest progression detected|Taking forward campaign|archived .* / restored|\[DNT-UNUSED\]|Backpack full|Town chores complete|Convalescence") {
                                if ($notables.Count -lt 8) { $notables.Add($ln.Trim()) }
                            }
                        }
                    }
                }
            } catch { }
        }
    }

    $radarEntities = 0
    $radarPois = 0
    if ($null -ne $radar) {
        try { if ($radar.entities) { $radarEntities = @($radar.entities).Count } } catch { }
        try { if ($radar.monsters) { $radarEntities += @($radar.monsters).Count } } catch { }
        try { if ($radar.pois) { $radarPois = @($radar.pois).Count } } catch { }
        try { if ($radar.landmarks) { $radarPois += @($radar.landmarks).Count } } catch { }
    }

    $rec = [ordered]@{
        ts            = $nowUtc
        inGame        = if ($health) { [bool]$health.InGame } else { $null }
        bot           = if ($health) { [bool]$health.BotRunning } else { $null }
        hook          = if ($health) { [bool]$health.ProcessHookEnabled } else { $null }
        dead          = if ($health) { [bool]$health.IsDead } else { $null }
        area          = if ($health) { [string]$health.AreaName } else { $null }
        hash          = if ($health) { $health.AreaHash } else { $null }
        pos           = if ($health) { [string]$health.Position } else { $null }
        lvl           = if ($health) { $health.Level } else { $null }
        xp            = if ($health) { $health.Experience } else { $null }
        xpPct         = if ($health) { $health.ExperiencePercent } else { $null }
        hp            = if ($health) { "$($health.Health)/$($health.MaxHealth)" } else { $null }
        es            = if ($health) { "$($health.EnergyShield)/$($health.EnergyShieldMax)" } else { $null }
        gold          = if ($health) { $health.Gold } else { $null }
        hostiles      = if ($health) { $health.NearbyHostiles } else { $null }
        openUIs       = if ($health -and $health.OpenUIs) { @($health.OpenUIs) } else { @() }
        supFail       = if ($sup) { $sup.consecutiveFailures } else { $null }
        supLoop       = if ($sup) { [bool]$sup.loopBreakerTripped } else { $null }
        genDps        = if ($sup -and $sup.session) { $sup.session.generalAverageDps } else { $null }
        xpHr          = if ($sup -and $sup.session) { $sup.session.xpPerHour } else { $null }
        bridgeOk      = ($null -ne $sess)
        radarEntities = $radarEntities
        radarPois     = $radarPois
        slowLogicMs   = $slowLogicMs.ToArray()
        perfSpikes    = $perfSpikes
        lootTry1      = $lootTry1
        lootRetry     = $lootRetry
        errCount      = $errCount
        warnCount     = $warnCount
        resetKeys     = $resetKeys
        notables      = $notables.ToArray()
    }

    $jsonLine = $rec | ConvertTo-Json -Compress -Depth 4
    Add-Content -LiteralPath $OutputPath -Value $jsonLine -Encoding UTF8
    Start-Sleep -Seconds $IntervalSeconds
}
