<#
.SYNOPSIS
    Zero-token background monitor for DreamPoeBot2 (DPB2) and Path of Exile 2.
.DESCRIPTION
    Runs locally on the machine at zero LLM token cost. Polls DPB2 via McpEval (port 5100)
    and watches the active log file in DPB2_Live\Logs. It exits ONLY when an issue or trigger occurs,
    emitting a concise diagnostic snapshot for Antigravity.
#>

param(
    [int]$TimeoutSeconds = 90,
    [int]$PollIntervalSeconds = 2,
    [int]$StuckThresholdSeconds = 40,
    [int]$TownIdleStallSeconds = 60,
    [int]$CombatStallSeconds = 90,
    [int]$MapDeviceStallSeconds = 25,
    [int]$SilentFreezeSeconds = 35,
    [int]$UiOscillationTransitions = 10,
    [string]$McpUrl = "http://localhost:5100/mcp",
    [string]$Dpb2LiveDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "DPB2_Live"),
    [switch]$LoadFunctionsOnly
)

$ErrorActionPreference = "Continue"

function Get-StateProp {
    param([object]$State, [string]$Name, $Default = $null)
    if ($null -eq $State) { return $Default }
    if ($State -is [hashtable]) {
        if ($State.ContainsKey($Name)) { return $State[$Name] }
        return $Default
    }
    $prop = $State.PSObject.Properties[$Name]
    if ($null -ne $prop) { return $prop.Value }
    return $Default
}

function Write-IncidentSnapshot {
    param(
        [string]$TriggerReason,
        [object]$State,
        [string[]]$RecentLogLines,
        [hashtable]$Diagnostics = $null,
        [switch]$IncludeDeepContext
    )

    $deepContext = $null
    if ($IncludeDeepContext) {
        $deepContext = Invoke-McpEvalCode -Code $deepContextScript
    }

    $snapshot = [PSCustomObject]@{
        TriggerReason      = $TriggerReason
        TimestampUtc       = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss")
        InGame             = Get-StateProp $State "InGame" $false
        IsLoading          = ((Get-StateProp $State "IsAreaLoadingStateActive" $false) -or (Get-StateProp $State "IsLoadingStateActive" $false))
        ProcessHookEnabled = Get-StateProp $State "ProcessHookEnabled" $false
        BotRunning         = Get-StateProp $State "BotRunning" $false
        ActiveBot          = Get-StateProp $State "ActiveBot" "None"
        AreaName           = Get-StateProp $State "AreaName" "Unknown"
        AreaHash           = Get-StateProp $State "AreaHash" 0
        IsMyHideoutArea    = Get-StateProp $State "IsMyHideoutArea" $false
        PausedGame         = Get-StateProp $State "PausedGame" $false
        Position           = Get-StateProp $State "Position" "None"
        IsDead             = Get-StateProp $State "IsDead" $false
        CursorItem         = Get-StateProp $State "CursorItem" "None"
        OpenUIs            = @(Get-StateProp $State "OpenUIs" @())
        Diagnostics        = $Diagnostics
        DeepContext        = $deepContext
        RecentLogLines     = @($RecentLogLines | Select-Object -Last 25)
    }

    Write-Output "=== DPB2 SENTINEL INCIDENT DETECTED ==="
    $snapshot | ConvertTo-Json -Depth 5
    Write-Output "======================================="
}

$script:LastMcpEvalError = $null

function Invoke-McpEvalCode {
    param([string]$Code)

    $body = @{
        jsonrpc = "2.0"
        id = 1
        method = "tools/call"
        params = @{
            name = "execute"
            arguments = @{
                code = $Code
            }
        }
    } | ConvertTo-Json -Depth 5

    try {
        $res = Invoke-RestMethod -Uri $McpUrl -Method Post -Body $body -ContentType "application/json" -TimeoutSec 6
        if ($res.result -and $res.result.content -and $res.result.content.Count -gt 0) {
            $rawText = $res.result.content[0].text
            if ($rawText -match '^Compilation failed:' -or $rawText -match '^Execution failed:' -or $rawText -match '^Error:') {
                $script:LastMcpEvalError = $rawText
                return $null
            }
            $script:LastMcpEvalError = $null
            if ($rawText -match '^Result:\s*(".*")\s*$') {
                $unquoted = ($matches[1] | ConvertFrom-Json)
                return ($unquoted | ConvertFrom-Json)
            }
            if ($rawText -match '^Result:\s*(.*)$') {
                return ($matches[1] | ConvertFrom-Json)
            }
            return ($rawText | ConvertFrom-Json)
        }
        $script:LastMcpEvalError = "Empty McpEval response"
    } catch {
        $script:LastMcpEvalError = $_.Exception.Message
        return $null
    }
    return $null
}

function Get-NormalizedLogSignature {
    param([string]$Line)
    if ([string]::IsNullOrWhiteSpace($Line)) { return "" }
    $s = $Line.Trim()
    $s = [regex]::Replace($s, '^\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}(?:,\d+)?\s+\[\d+\]\s+(?:INFO|DEBUG|WARN|ERROR)\s+\S+\s+-\s+', '', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    $s = [regex]::Replace($s, '\{-?\d+(?:\.\d+)?,\s*-?\d+(?:\.\d+)?\}', '{#,#}')
    $s = [regex]::Replace($s, '\b(Id|AreaHash|dist|hp|close|attempt)=[0-9A-Fa-fx\.]+', '$1=#', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    $s = [regex]::Replace($s, '\b-?\d+(?:\.\d+)?\b', '#')
    return $s.Trim()
}

function Test-BenignLogLineForLoop {
    param([string]$Line)
    return ($Line -match '\[NearbyAlert\]|\[Academy\] Player position|\[MoverTelemetry\]|\[FinishCurrentAction\]|Started Spacebar Sprint|Stopped Spacebar Sprint|frontier waypoints for AreaHash|Discovered GroundLoot|\[MechanicTracker\] (Discovered|Completed|Arrived at)|Escorting free-roaming Azmeri Wisp|ThirdPartyLoader\s+-|Logger\s+-\s+Resetting\s+\d+|\[InjectKeyEvent\d+\]|Yielding combat to LootAndInteractTask') -or
           ($Line -match '\[LootAndInteractTask\] (Seeking unactivated Waypoint|Moving to )|\[LootAndInteractTask\] Looting .*try=1/') -or
           ($Line -match '\[ForbiddenRitesRoutine\] (Applied Contagion|Combo Essence Drain|Boss/Rare Essence Drain|Cast Unearth|Post-pack Unearth|Cast Frost Bomb|Cursed |Culling Strike|Cast Entangle|Cast Bone Blast|Deployed Dark Effigy|Orbiting Unique Boss|Proactive Boss Kiting|Triggered Convalescence)') -or
           ($Line -match '\[FlaskAndDefenseTask\] (Used (Life|Mana) Flask|Activated Convalescence)') -or
           ($Line -match 'CoroutineStoppedException|\(recovering\)|BotManager - \[Stop\]|Suppressing .*exception') -or
           ($Line -match 'CoroutineUnhandledException' -and $Line -match 'NormalTermination')
}

function New-SentinelTrackerState {
    param(
        [int]$StuckThresholdSeconds = 40,
        [int]$SilentFreezeSeconds = 35,
        [int]$TownIdleStallSeconds = 60,
        [int]$CombatStallSeconds = 90,
        [int]$MapDeviceStallSeconds = 25,
        [int]$UiOscillationTransitions = 10
    )
    return @{
        StuckThresholdSeconds    = $StuckThresholdSeconds
        TownIdleStallSeconds     = $TownIdleStallSeconds
        CombatStallSeconds       = $CombatStallSeconds
        MapDeviceStallSeconds    = $MapDeviceStallSeconds
        SilentFreezeSeconds      = $SilentFreezeSeconds
        UiOscillationTransitions = $UiOscillationTransitions
        BotHasEverStarted        = $false
        InitialAreaHash          = $null
        LastAreaHash             = $null
        LastKnownIsTown          = $false
        AnchorX                  = $null
        AnchorY                  = $null
        LastPos                  = ""
        PosStuckSinceSec         = 0.0
        FreezeAnchorX            = $null
        FreezeAnchorY            = $null
        FreezeSinceSec           = 0.0
        TownIdleAnchorX          = $null
        TownIdleAnchorY          = $null
        TownIdleSinceSec         = $null
        CombatAnchorX            = $null
        CombatAnchorY            = $null
        CombatStallSinceSec      = $null
        MapDeviceOpenSinceSec    = $null
        DeadSinceSec             = $null
        DeadPollCount            = 0
        LastNoTasksRanSec        = -999.0
        CursorStuckSinceSec      = $null
        LastOffensiveCastSec     = 0.0
        HostilesPresentSinceSec  = $null
        LastLogActivitySec       = 0.0
        ConsecutiveMcpFailures   = 0
        LoopActionEvents         = (New-Object System.Collections.Generic.List[object])
        GenericLoopEvents        = (New-Object System.Collections.Generic.List[object])
        PosHistory               = (New-Object System.Collections.Generic.List[object])
        LastOpenWatchedUis       = (New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase))
        UiTransitions            = @{}
        WatchedUis               = @("InventoryUi", "StashUi", "WorldUi", "RewardUi", "SkillGemcuttingUi", "NPCBuyWindowUi", "NpcDialogUi", "CheckPointUi", "SkillGemPanelUi", "AtlasUi", "AtlasMapDeviceUi", "AtlasSkillsUi", "AtlasWarningDialog", "DisenchantUi", "BattlefieldUi", "MissionsUi", "ItemContainerUi")
        ActiveTownWorkUis        = @("StashUi", "MerchantUI", "CurrencyExchangeUi", "ReforgingBenchUi", "InstillingUi", "NPCBuyWindowUi", "SkillGemcuttingUi", "SupportGemcuttingUi", "TheGenesisTreeUi", "NpcDialogUi", "RewardUi", "WorldUi", "AtlasUi", "AtlasMapDeviceUi", "AtlasSkillsUi", "DisenchantUi", "BattlefieldUi", "MissionsUi", "ItemContainerUi")
    }
}

function Step-LogLineCheck {
    param(
        [hashtable]$Tracker,
        [string]$Line,
        [double]$NowSec
    )

    if ([string]::IsNullOrWhiteSpace($Line)) { return $null }
    $Tracker.LastLogActivitySec = $NowSec

    if ($Line -match "\[LOOP_BREAKER\]") {
        return [PSCustomObject]@{
            ExitCode = 8
            Reason   = "LOOP_BREAKER_TRIPPED: $Line"
            Deep     = $false
            Diag     = @{ TriggerCategory = "LoopBreaker"; LoopSignature = $Line }
        }
    }

    if ($Line -match "(\d+)\s+consecutive waypoint timeouts" -and [int]$matches[1] -ge 4) {
        return [PSCustomObject]@{
            ExitCode = 8
            Reason   = "LOOP_DETECTED_EXPLORE: $Line"
            Deep     = $true
            Diag     = @{ TriggerCategory = "ExploreTimeoutLoop"; LoopSignature = $Line }
        }
    }

    if ($Line -match "\[ForbiddenRitesRoutine\] (Applied Contagion|Combo Essence Drain|Boss/Rare Essence Drain|Cast Unearth|Cast Frost Bomb|Cursed |Culling Strike|Cast Entangle|Cast Bone Blast|Deployed Dark Effigy)") {
        $Tracker.LastOffensiveCastSec = $NowSec
    }

    if ($Line -match "runRes=NoTasksRan") {
        $Tracker.LastNoTasksRanSec = $NowSec
    }

    $loopKey = $null
    if ($Line -match "Selecting Caravan destination") { $loopKey = "CaravanDestination" }
    elseif ($Line -match "Interacting with Desert Map") { $loopKey = "DesertMap" }
    elseif ($Line -match "TRAVEL TakeWaypoint\(") { $loopKey = "CaravanTravel" }
    elseif ($Line -match "Fast-traveling from") { $loopKey = "WaypointFastTravel" }
    elseif ($Line -match "Entering Town Portal") { $loopKey = "TownPortal" }
    elseif ($Line -match "Taking Caravan exit") { $loopKey = "CaravanExit" }
    elseif ($Line -match "remained on cursor|did not open after UseItem|RefundPassive.*returned") { $loopKey = "FailedUiOp" }
    elseif ($Line -match "\[ForbiddenRitesMover\] Stuck detected") { $loopKey = "MoverStuck" }
    elseif ($Line -match "Adaptive Escape from .* hp=(8[5-9]|9\d|100)%,\s*es=([4-9]\d|100)%.*close=(1|2)\b") { $loopKey = "EscapeSpam" }
    elseif ((-not $Tracker.LastKnownIsTown) -and ($Line -match "Stationary at .* runRes=NoTasksRan")) { $loopKey = "NoTasksRan" }
    elseif ($Line -match "All local frontier nodes visited; cleared directional blocks") { $loopKey = "BreadcrumbChurn" }
    elseif ($Line -match "\[PerfWatch\] Slow MainCoroutine tick \(([4-9]\d{3}|\d{5,})ms") { $loopKey = "SlowTick" }

    if ($loopKey) {
        $windowSec = switch ($loopKey) {
            "MoverStuck"      { 20.0 }
            "BreadcrumbChurn" { 60.0 }
            "SlowTick"        { 25.0 }
            default           { 15.0 }
        }
        $threshold = switch ($loopKey) {
            "NoTasksRan"      { 2 }
            "SlowTick"        { 2 }
            "MoverStuck"      { 3 }
            "BreadcrumbChurn" { 3 }
            "EscapeSpam"      { 6 }
            default           { 4 }
        }
        $Tracker.LoopActionEvents.Add([PSCustomObject]@{ Key = $loopKey; TimeSec = $NowSec })
        for ($idx = $Tracker.LoopActionEvents.Count - 1; $idx -ge 0; $idx--) {
            if (($NowSec - $Tracker.LoopActionEvents[$idx].TimeSec) -gt 60.0) {
                $Tracker.LoopActionEvents.RemoveAt($idx)
            }
        }
        $sameCount = ($Tracker.LoopActionEvents | Where-Object { $_.Key -eq $loopKey -and ($NowSec - $_.TimeSec) -le $windowSec }).Count
        if ($sameCount -ge $threshold) {
            return [PSCustomObject]@{
                ExitCode = 8
                Reason   = "LOOP_DETECTED_LOG: Action '$loopKey' repeated ${sameCount}x in ${windowSec}s."
                Deep     = $true
                Diag     = @{ TriggerCategory = "NamedLogLoop"; LoopSignature = $loopKey; Count = $sameCount; WindowSeconds = $windowSec }
            }
        }
    }

    # Generic normalized log-line loop detector (catches warn/evade/task loops not in the named list)
    if (-not (Test-BenignLogLineForLoop -Line $Line)) {
        $sig = Get-NormalizedLogSignature -Line $Line
        if ($sig) {
            $genWindow = 15.0
            $isWarn = ($Line -match '\sWARN\s')
            $isEvade = ($Line -match 'Evading ground hazard|Stepping off dangerous ground')
            $genThreshold = if ($isWarn) { 6 } elseif ($isEvade) { 14 } else { 10 }

            $Tracker.GenericLoopEvents.Add([PSCustomObject]@{ Sig = $sig; TimeSec = $NowSec })
            for ($idx = $Tracker.GenericLoopEvents.Count - 1; $idx -ge 0; $idx--) {
                if (($NowSec - $Tracker.GenericLoopEvents[$idx].TimeSec) -gt $genWindow) {
                    $Tracker.GenericLoopEvents.RemoveAt($idx)
                }
            }
            $sigCount = ($Tracker.GenericLoopEvents | Where-Object { $_.Sig -eq $sig }).Count
            if ($sigCount -ge $genThreshold) {
                return [PSCustomObject]@{
                    ExitCode = 8
                    Reason   = "LOOP_DETECTED_LOG: Normalized log pattern repeated ${sigCount}x in ${genWindow}s: $sig"
                    Deep     = $true
                    Diag     = @{ TriggerCategory = "NormalizedLogLoop"; LoopSignature = $sig; Count = $sigCount; WindowSeconds = $genWindow }
                }
            }
        }
    }

    if ($Line -match "Exception" -or $Line -match "NullReferenceException" -or $Line -match "\[Error\]" -or $Line -match "0xc00000fd") {
        if ($Line -match "CoroutineStoppedException" -or
            $Line -match "\(recovering\)" -or
            $Line -match "Suppressing .*exception" -or
            ($Line -match "CoroutineUnhandledException" -and $Line -match "NormalTermination") -or
            ($Line -match "BotManager - \[Stop\]")) {
            return $null
        }
        return [PSCustomObject]@{
            ExitCode = 1
            Reason   = "LOG_EXCEPTION_TRIGGER: $Line"
            Deep     = $false
            Diag     = @{ TriggerCategory = "LogException"; LoopSignature = $Line }
        }
    }

    return $null
}

function Step-StateEvaluation {
    param(
        [hashtable]$Tracker,
        [object]$State,
        [double]$NowSec
    )

    if (-not $State) {
        $Tracker.ConsecutiveMcpFailures++
        $requiredFailures = if ($Tracker.BotHasEverStarted) { 3 } elseif ($NowSec -ge 120.0) { 3 } else { 999999 }
        if ($Tracker.ConsecutiveMcpFailures -ge $requiredFailures) {
            return [PSCustomObject]@{
                ExitCode = 2
                Reason   = "MCPEVAL_UNRESPONSIVE: DPB2 or McpEval failed $($Tracker.ConsecutiveMcpFailures) consecutive polls at $McpUrl"
                Deep     = $false
                Diag     = @{ TriggerCategory = "McpUnresponsive"; ConsecutiveMcpFailures = $Tracker.ConsecutiveMcpFailures }
            }
        }
        return $null
    }

    $Tracker.ConsecutiveMcpFailures = 0

    $inGame = [bool](Get-StateProp $State "InGame" $false)
    $isLoading = ([bool](Get-StateProp $State "IsAreaLoadingStateActive" $false)) -or ([bool](Get-StateProp $State "IsLoadingStateActive" $false))
    $botRunning = [bool](Get-StateProp $State "BotRunning" $false)
    $hookEnabled = [bool](Get-StateProp $State "ProcessHookEnabled" $false)
    $areaHash = [uint64](Get-StateProp $State "AreaHash" 0)
    $areaName = [string](Get-StateProp $State "AreaName" "Unknown")
    $posStr = [string](Get-StateProp $State "Position" "None")
    $isDead = [bool](Get-StateProp $State "IsDead" $false)
    $isTown = [bool](Get-StateProp $State "IsTown" $false)
    $isMyHideoutArea = [bool](Get-StateProp $State "IsMyHideoutArea" $false)
    $isMap = [bool](Get-StateProp $State "IsMap" $false)
    $pausedGame = [bool](Get-StateProp $State "PausedGame" $false)
    $nearbyHostiles = [int](Get-StateProp $State "NearbyHostiles" 0)
    $nearbyBoss = [bool](Get-StateProp $State "NearbyBoss" $false)
    $cursorItem = [string](Get-StateProp $State "CursorItem" "None")
    $openUis = @(Get-StateProp $State "OpenUIs" @())
    $Tracker.LastKnownIsTown = $isTown

    if ($Tracker.InitialAreaHash -eq $null -and $areaHash -ne 0) {
        $Tracker.InitialAreaHash = $areaHash
    }

    if ($isLoading) {
        $Tracker.PosStuckSinceSec = $NowSec
        $Tracker.DeadSinceSec = $null
        $Tracker.DeadPollCount = 0
        $Tracker.PosHistory.Clear()
        return $null
    }

    if ($inGame -and (-not $botRunning)) {
        if (-not $Tracker.BotHasEverStarted) {
            return $null
        }
        return [PSCustomObject]@{
            ExitCode = 3
            Reason   = "BOT_STOPPED: BotManager.IsRunning is false while in game."
            Deep     = $false
            Diag     = @{ TriggerCategory = "BotStopped" }
        }
    }

    if ($botRunning) {
        $Tracker.BotHasEverStarted = $true
    }

    if ($inGame -and (-not $hookEnabled)) {
        return [PSCustomObject]@{
            ExitCode = 4
            Reason   = "HOOK_LOST: ProcessHookManager.IsEnabled is false while in game."
            Deep     = $false
            Diag     = @{ TriggerCategory = "HookLost" }
        }
    }

    if ($isDead) {
        $Tracker.PosHistory.Clear()
        if ($isMap -and $botRunning) {
            if ($null -eq $Tracker.DeadSinceSec) {
                $Tracker.DeadSinceSec = $NowSec
                $Tracker.DeadPollCount = 1
            } else {
                $Tracker.DeadPollCount++
            }
            if ($Tracker.DeadPollCount -le 3 -and (($NowSec - $Tracker.DeadSinceSec) -lt 6.0)) {
                return $null
            }
        }
        $Tracker.DeadSinceSec = $null
        $Tracker.DeadPollCount = 0
        return [PSCustomObject]@{
            ExitCode = 5
            Reason   = "PLAYER_DEAD: Player has died."
            Deep     = $false
            Diag     = @{ TriggerCategory = "PlayerDead"; IsMap = $isMap }
        }
    } else {
        $Tracker.DeadSinceSec = $null
        $Tracker.DeadPollCount = 0
    }

    if ($pausedGame) {
        $Tracker.PosStuckSinceSec = $NowSec
        $Tracker.FreezeAnchorX = $null
        $Tracker.FreezeAnchorY = $null
        $Tracker.FreezeSinceSec = $NowSec
        $Tracker.LastLogActivitySec = $NowSec
        $Tracker.TownIdleAnchorX = $null
        $Tracker.TownIdleAnchorY = $null
        $Tracker.TownIdleSinceSec = $null
        $Tracker.CombatAnchorX = $null
        $Tracker.CombatAnchorY = $null
        $Tracker.CombatStallSinceSec = $null
        $Tracker.MapDeviceOpenSinceSec = $null
        $Tracker.CursorStuckSinceSec = $null
        $Tracker.HostilesPresentSinceSec = $null
        $Tracker.PosHistory.Clear()
        $Tracker.UiTransitions.Clear()
        $Tracker.LastOpenWatchedUis.Clear()
        return $null
    }

    if ($areaHash -ne 0 -and $Tracker.LastAreaHash -ne $null -and $areaHash -ne $Tracker.LastAreaHash) {
        $Tracker.AnchorX = $null
        $Tracker.AnchorY = $null
        $Tracker.PosStuckSinceSec = $NowSec
        $Tracker.FreezeAnchorX = $null
        $Tracker.FreezeAnchorY = $null
        $Tracker.FreezeSinceSec = $NowSec
        $Tracker.TownIdleAnchorX = $null
        $Tracker.TownIdleAnchorY = $null
        $Tracker.TownIdleSinceSec = $null
        $Tracker.CombatAnchorX = $null
        $Tracker.CombatAnchorY = $null
        $Tracker.CombatStallSinceSec = $null
        $Tracker.MapDeviceOpenSinceSec = $null
        $Tracker.PosHistory.Clear()
        $Tracker.UiTransitions.Clear()
        $Tracker.LastOpenWatchedUis.Clear()
    }
    if ($areaHash -ne 0) {
        $Tracker.LastAreaHash = $areaHash
    }

    # Cursor Item Trap (> 8s)
    if ($cursorItem -ne "None" -and -not [string]::IsNullOrWhiteSpace($cursorItem)) {
        if ($null -eq $Tracker.CursorStuckSinceSec) {
            $Tracker.CursorStuckSinceSec = $NowSec
        } elseif (($NowSec - $Tracker.CursorStuckSinceSec) -gt 8.0) {
            return [PSCustomObject]@{
                ExitCode = 6
                Reason   = "CURSOR_ITEM_STUCK: Item '$cursorItem' stuck on cursor for > 8s."
                Deep     = $false
                Diag     = @{ TriggerCategory = "CursorItemStuck"; CursorItem = $cursorItem }
            }
        }
    } else {
        $Tracker.CursorStuckSinceSec = $null
    }

    # Map Device Stall (> 25s default with AtlasUi / AtlasMapDeviceUi open)
    if ($inGame -and $botRunning -and (($openUis -contains "AtlasUi") -or ($openUis -contains "AtlasMapDeviceUi"))) {
        if ($null -eq $Tracker.MapDeviceOpenSinceSec) {
            $Tracker.MapDeviceOpenSinceSec = $NowSec
        } elseif (($NowSec - $Tracker.MapDeviceOpenSinceSec) -gt $Tracker.MapDeviceStallSeconds) {
            $Tracker.MapDeviceOpenSinceSec = $null
            return [PSCustomObject]@{
                ExitCode = 7
                Reason   = "MAP_DEVICE_STALL: AtlasUi / AtlasMapDeviceUi remained open in $areaName for > $($Tracker.MapDeviceStallSeconds)s."
                Deep     = $true
                Diag     = @{ TriggerCategory = "MapDeviceStall"; OpenUIs = $openUis }
            }
        }
    } else {
        $Tracker.MapDeviceOpenSinceSec = $null
    }

    # UI Open/Close Oscillation (6+ edge transitions of same UI within 25s)
    if ($inGame -and $botRunning) {
        $currentWatched = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        foreach ($ui in $openUis) {
            if ($Tracker.WatchedUis -contains $ui) {
                [void]$currentWatched.Add($ui)
            }
        }

        foreach ($ui in $Tracker.WatchedUis) {
            $wasOpen = $Tracker.LastOpenWatchedUis.Contains($ui)
            $isOpen = $currentWatched.Contains($ui)
            if ($wasOpen -ne $isOpen) {
                if (-not $Tracker.UiTransitions.ContainsKey($ui)) {
                    $Tracker.UiTransitions[$ui] = New-Object System.Collections.Generic.List[double]
                }
                $Tracker.UiTransitions[$ui].Add($NowSec)
            }
        }

        $Tracker.LastOpenWatchedUis.Clear()
        foreach ($ui in $currentWatched) {
            [void]$Tracker.LastOpenWatchedUis.Add($ui)
        }

        foreach ($ui in @($Tracker.UiTransitions.Keys)) {
            $list = $Tracker.UiTransitions[$ui]
            for ($i = $list.Count - 1; $i -ge 0; $i--) {
                if (($NowSec - $list[$i]) -gt 25.0) {
                    $list.RemoveAt($i)
                }
            }
            $baseOscLimit = if ($Tracker.ContainsKey("UiOscillationTransitions") -and $Tracker.UiOscillationTransitions -gt 0) { $Tracker.UiOscillationTransitions } else { 10 }
            # In Town/Hideout, PoE2 automatically opens/closes InventoryUi alongside Doryani, StashUi, Gemcutting, and MapDevice.
            $oscLimit = if ($isTown -and [string]::Equals($ui, "InventoryUi", [System.StringComparison]::OrdinalIgnoreCase)) {
                [Math]::Max($baseOscLimit + 6, 12)
            } else {
                $baseOscLimit
            }
            if ($list.Count -ge $oscLimit) {
                return [PSCustomObject]@{
                    ExitCode = 10
                    Reason   = "UI_OSCILLATION: UI '$ui' flipped open/closed $($list.Count) times in 25s."
                    Deep     = $true
                    Diag     = @{ TriggerCategory = "UiOscillation"; UiName = $ui; UiTransitions = $list.Count }
                }
            }
        }
    }

    # Position Stuck, Town Idle-Stall (60s), Combat Stall (90s), & Ping-Pong / Orbit Stuck
    if ($inGame -and $posStr -ne "None") {
        $inDialog = ($openUis -contains "NpcDialogUi" -or $openUis -contains "RewardUi" -or $openUis -contains "BattlefieldUi" -or $openUis -contains "MissionsUi" -or $openUis -contains "ItemContainerUi")
        $posXVal = Get-StateProp $State "PosX" $null
        $posYVal = Get-StateProp $State "PosY" $null
        $hasCoords = ($null -ne $posXVal -and $null -ne $posYVal)
        if (-not $hasCoords -and $posStr -match '^\s*\{?\s*(-?\d+(?:\.\d+)?)\s*,\s*(-?\d+(?:\.\d+)?)\s*\}?\s*$') {
            $posXVal = [double]$matches[1]
            $posYVal = [double]$matches[2]
            $hasCoords = $true
        }

        # Track universal movement anchor for SILENT_FREEZE regardless of Town/Combat state
        if ($hasCoords -and (-not $inDialog)) {
            $fpx = [double]$posXVal
            $fpy = [double]$posYVal
            if ($null -eq $Tracker.FreezeAnchorX) {
                $Tracker.FreezeAnchorX = $fpx
                $Tracker.FreezeAnchorY = $fpy
                $Tracker.FreezeSinceSec = $NowSec
            } else {
                $fDist = [Math]::Sqrt([Math]::Pow($fpx - $Tracker.FreezeAnchorX, 2) + [Math]::Pow($fpy - $Tracker.FreezeAnchorY, 2))
                if ($fDist -gt 8.0) {
                    $Tracker.FreezeAnchorX = $fpx
                    $Tracker.FreezeAnchorY = $fpy
                    $Tracker.FreezeSinceSec = $NowSec
                }
            }
        } else {
            $Tracker.FreezeAnchorX = $null
            $Tracker.FreezeAnchorY = $null
            $Tracker.FreezeSinceSec = $NowSec
        }

        # 1. Town Idle-Stall Ceiling (60s): in Town with RecentNoTasksRan and no crafting/stash/merchant/dialog UI open
        $recentNoTasksRan = ([bool](Get-StateProp $State "RecentNoTasksRan" $false)) -or (($NowSec - $Tracker.LastNoTasksRanSec) -le 15.0)
        $hasActiveTownWorkUi = $false
        foreach ($u in $openUis) {
            if ($Tracker.ActiveTownWorkUis -contains $u) {
                $hasActiveTownWorkUi = $true
                break
            }
        }
        if ($isTown -and $botRunning -and $recentNoTasksRan -and (-not $hasActiveTownWorkUi) -and $hasCoords) {
            $tpx = [double]$posXVal
            $tpy = [double]$posYVal
            if ($null -eq $Tracker.TownIdleAnchorX) {
                $Tracker.TownIdleAnchorX = $tpx
                $Tracker.TownIdleAnchorY = $tpy
                $Tracker.TownIdleSinceSec = $NowSec
            } else {
                $tDist = [Math]::Sqrt([Math]::Pow($tpx - $Tracker.TownIdleAnchorX, 2) + [Math]::Pow($tpy - $Tracker.TownIdleAnchorY, 2))
                if ($tDist -le 8.0) {
                    if (($NowSec - $Tracker.TownIdleSinceSec) -gt $Tracker.TownIdleStallSeconds) {
                        return [PSCustomObject]@{
                            ExitCode = 7
                            Reason   = "TOWN_IDLE_STALL: Bot idled near $posStr in $areaName for > $($Tracker.TownIdleStallSeconds)s (NoTasksRan & no crafting/stash/merchant UI open)."
                            Deep     = $true
                            Diag     = @{ TriggerCategory = "TownIdleStall"; Anchor = "$($Tracker.TownIdleAnchorX),$($Tracker.TownIdleAnchorY)" }
                        }
                    }
                } else {
                    $Tracker.TownIdleAnchorX = $tpx
                    $Tracker.TownIdleAnchorY = $tpy
                    $Tracker.TownIdleSinceSec = $NowSec
                }
            }
        } else {
            $Tracker.TownIdleAnchorX = $null
            $Tracker.TownIdleAnchorY = $null
            $Tracker.TownIdleSinceSec = $null
        }

        # 2. Combat-Stall Ceiling (90s): fighting in the field within a <= 35f pocket for > 90s
        if ((-not $isTown) -and ($nearbyHostiles -gt 0) -and $botRunning -and (-not $inDialog) -and $hasCoords) {
            $cpx = [double]$posXVal
            $cpy = [double]$posYVal
            if ($null -eq $Tracker.CombatAnchorX) {
                $Tracker.CombatAnchorX = $cpx
                $Tracker.CombatAnchorY = $cpy
                $Tracker.CombatStallSinceSec = $NowSec
            } else {
                $cDist = [Math]::Sqrt([Math]::Pow($cpx - $Tracker.CombatAnchorX, 2) + [Math]::Pow($cpy - $Tracker.CombatAnchorY, 2))
                if ($cDist -le 35.0) {
                    if (($NowSec - $Tracker.CombatStallSinceSec) -gt $Tracker.CombatStallSeconds) {
                        return [PSCustomObject]@{
                            ExitCode = 7
                            Reason   = "COMBAT_STALL: Combat stalled near $posStr in $areaName ($nearbyHostiles hostiles) for > $($Tracker.CombatStallSeconds)s."
                            Deep     = $true
                            Diag     = @{ TriggerCategory = "CombatStall"; NearbyHostiles = $nearbyHostiles; Anchor = "$($Tracker.CombatAnchorX),$($Tracker.CombatAnchorY)" }
                        }
                    }
                } else {
                    $Tracker.CombatAnchorX = $cpx
                    $Tracker.CombatAnchorY = $cpy
                    $Tracker.CombatStallSinceSec = $NowSec
                }
            }
        } else {
            $Tracker.CombatAnchorX = $null
            $Tracker.CombatAnchorY = $null
            $Tracker.CombatStallSinceSec = $null
        }

        # 3. Field Position Stuck (strictly gated on non-dialog, non-town, non-combat state)
        if ((-not $inDialog) -and (-not $isTown) -and ($nearbyHostiles -eq 0)) {
            if ($hasCoords) {
                $px = [double]$posXVal
                $py = [double]$posYVal
                if ($null -eq $Tracker.AnchorX) {
                    $Tracker.AnchorX = $px
                    $Tracker.AnchorY = $py
                    $Tracker.LastPos = $posStr
                    $Tracker.PosStuckSinceSec = $NowSec
                } else {
                    $distFromAnchor = [Math]::Sqrt([Math]::Pow($px - $Tracker.AnchorX, 2) + [Math]::Pow($py - $Tracker.AnchorY, 2))
                    if ($distFromAnchor -le 8.0) {
                        if (($NowSec - $Tracker.PosStuckSinceSec) -gt $Tracker.StuckThresholdSeconds) {
                            return [PSCustomObject]@{
                                ExitCode = 7
                                Reason   = "POSITION_STUCK: Player stuck near $posStr (jitter <= 8f) for > $($Tracker.StuckThresholdSeconds) seconds."
                                Deep     = $true
                                Diag     = @{ TriggerCategory = "PositionStuck"; Anchor = "$($Tracker.AnchorX),$($Tracker.AnchorY)"; JitterDist = [Math]::Round($distFromAnchor, 1) }
                            }
                        }
                    } else {
                        $Tracker.AnchorX = $px
                        $Tracker.AnchorY = $py
                        $Tracker.LastPos = $posStr
                        $Tracker.PosStuckSinceSec = $NowSec
                    }
                }
            } elseif ($posStr -eq $Tracker.LastPos) {
                if (($NowSec - $Tracker.PosStuckSinceSec) -gt $Tracker.StuckThresholdSeconds) {
                    return [PSCustomObject]@{
                        ExitCode = 7
                        Reason   = "POSITION_STUCK: Player stuck at $posStr for > $($Tracker.StuckThresholdSeconds) seconds."
                        Deep     = $true
                        Diag     = @{ TriggerCategory = "PositionStuck" }
                    }
                }
            } else {
                $Tracker.LastPos = $posStr
                $Tracker.PosStuckSinceSec = $NowSec
            }
        } else {
            $Tracker.AnchorX = $null
            $Tracker.AnchorY = $null
            $Tracker.PosStuckSinceSec = $NowSec
        }

        # 4. Field Ping-pong / micro-orbit pathing (gated on non-dialog, non-town, and non-active-combat state)
        $inActiveCombat = ($nearbyBoss -or $nearbyHostiles -ge 2 -or ([bool](Get-StateProp $State "InCombat" $false)) -or ($nearbyHostiles -ge 1 -and $Tracker.LastOffensiveCastSec -gt 0 -and ($NowSec - $Tracker.LastOffensiveCastSec) -le 12.0))
        if ((-not $inDialog) -and (-not $isTown) -and (-not $inActiveCombat) -and $botRunning -and $hasCoords) {
            $Tracker.PosHistory.Add([PSCustomObject]@{ X = [double]$posXVal; Y = [double]$posYVal; TimeSec = $NowSec })
            while ($Tracker.PosHistory.Count -gt 0 -and ($NowSec - $Tracker.PosHistory[0].TimeSec) -gt 20.0) {
                $Tracker.PosHistory.RemoveAt(0)
            }
            if ($Tracker.PosHistory.Count -ge 6 -and ($NowSec - $Tracker.PosHistory[0].TimeSec) -ge 14.0) {
                $totalPath = 0.0
                $minX = $Tracker.PosHistory[0].X; $maxX = $minX
                $minY = $Tracker.PosHistory[0].Y; $maxY = $minY
                for ($i = 1; $i -lt $Tracker.PosHistory.Count; $i++) {
                    $prev = $Tracker.PosHistory[$i - 1]
                    $curr = $Tracker.PosHistory[$i]
                    $totalPath += [Math]::Sqrt([Math]::Pow($curr.X - $prev.X, 2) + [Math]::Pow($curr.Y - $prev.Y, 2))
                    if ($curr.X -lt $minX) { $minX = $curr.X }
                    if ($curr.X -gt $maxX) { $maxX = $curr.X }
                    if ($curr.Y -lt $minY) { $minY = $curr.Y }
                    if ($curr.Y -gt $maxY) { $maxY = $curr.Y }
                }
                $first = $Tracker.PosHistory[0]
                $last = $Tracker.PosHistory[$Tracker.PosHistory.Count - 1]
                $netDisp = [Math]::Sqrt([Math]::Pow($last.X - $first.X, 2) + [Math]::Pow($last.Y - $first.Y, 2))
                $spanX = [Math]::Round($maxX - $minX, 0)
                $spanY = [Math]::Round($maxY - $minY, 0)

                if ($totalPath -ge 120.0 -and ($netDisp -le 45.0 -or (($netDisp / $totalPath) -le 0.22 -and $spanX -le 180 -and $spanY -le 180))) {
                    return [PSCustomObject]@{
                        ExitCode = 7
                        Reason   = "PING_PONG_PATHING: Traveled $([Math]::Round($totalPath,0))f with $([Math]::Round($netDisp,0))f net displacement (${spanX}x${spanY}f box) in $areaName."
                        Deep     = $true
                        Diag     = @{ TriggerCategory = "PingPongPathing"; TotalPath = [Math]::Round($totalPath, 1); NetDisplacement = [Math]::Round($netDisp, 1); Span = "${spanX}x${spanY}f" }
                    }
                }

                if (-not $isTown -and $nearbyHostiles -eq 0 -and $openUis.Count -eq 0 -and $totalPath -ge 40.0 -and $spanX -le 95 -and $spanY -le 95) {
                    return [PSCustomObject]@{
                        ExitCode = 7
                        Reason   = "ORBIT_OR_POCKET_STUCK: Player orbited $([Math]::Round($totalPath,0))f inside ${spanX}x${spanY}f box around $posStr for >= 14s with 0 nearby hostiles."
                        Deep     = $true
                        Diag     = @{ TriggerCategory = "OrbitOrPocketStuck"; TotalPath = [Math]::Round($totalPath, 1); Span = "${spanX}x${spanY}f" }
                    }
                }
            }
        } else {
            $Tracker.PosHistory.Clear()
        }

        # Cast Starvation (hostiles nearby >= 18s with 0 offensive casts)
        if (-not $isTown -and $nearbyHostiles -ge 2 -and $openUis.Count -eq 0) {
            if ($null -eq $Tracker.HostilesPresentSinceSec) {
                $Tracker.HostilesPresentSinceSec = $NowSec
            } elseif (($NowSec - $Tracker.HostilesPresentSinceSec) -ge 18.0 -and ($NowSec - $Tracker.LastOffensiveCastSec) -ge 18.0) {
                return [PSCustomObject]@{
                    ExitCode = 9
                    Reason   = "CAST_STARVATION: $nearbyHostiles hostiles within 65f for >= 18s with 0 offensive casts."
                    Deep     = $true
                    Diag     = @{ TriggerCategory = "CastStarvation"; NearbyHostiles = $nearbyHostiles }
                }
            }
        } else {
            $Tracker.HostilesPresentSinceSec = $null
        }

        # Silent Freeze (no new log lines AND no net movement > 8f for >= SilentFreezeSeconds)
        $logStallSec = $NowSec - $Tracker.LastLogActivitySec
        $posStallSec = $NowSec - $Tracker.FreezeSinceSec
        if ($botRunning -and (-not $inDialog) -and $logStallSec -ge $Tracker.SilentFreezeSeconds -and $posStallSec -ge $Tracker.SilentFreezeSeconds) {
            return [PSCustomObject]@{
                ExitCode = 11
                Reason   = "SILENT_FREEZE: No new log output ($([Math]::Round($logStallSec,0))s) and no movement ($([Math]::Round($posStallSec,0))s) while BotRunning=true."
                Deep     = $true
                Diag     = @{ TriggerCategory = "SilentFreeze"; LogStallSeconds = [Math]::Round($logStallSec, 1); PosStallSeconds = [Math]::Round($posStallSec, 1) }
            }
        }
    }

    # Milestone Check: Area transition
    if ($Tracker.InitialAreaHash -ne $null -and $areaHash -ne 0 -and $areaHash -ne $Tracker.InitialAreaHash) {
        return [PSCustomObject]@{
            ExitCode = 0
            Reason   = "AREA_TRANSITION_SUCCESS: Area changed to $areaName (Hash: $areaHash)."
            Deep     = $false
            Diag     = @{ TriggerCategory = "AreaTransition" }
        }
    }

    return $null
}

# The inspection script payload to sample DPB2 state in a single round-trip
$telemetryScript = @"
using System;
using System.Collections.Generic;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Elements;
using Newtonsoft.Json;

public class Script
{
    public static object Execute()
    {
        bool inGame = LokiPoe.IsInGame;
        bool isAreaLoading = LokiPoe.StateManager.IsAreaLoadingStateActive;
        bool isLoading = LokiPoe.StateManager.IsLoadingStateActive;
        bool hook = LokiPoe.ProcessHookManager.IsEnabled;
        bool botRunning = BotManager.IsRunning;
        string activeBot = BotManager.Current?.Name ?? "None";
        string areaName = inGame ? LokiPoe.LocalData.WorldArea?.Name ?? "Unknown" : "Not In Game";
        bool isTown = inGame && (LokiPoe.LocalData.WorldArea?.IsTown == true || LokiPoe.LocalData.WorldArea?.IsHideoutArea == true);
        bool isMyHideoutArea = inGame && (LokiPoe.LocalData.WorldArea?.IsMyHideoutArea == true);
        bool isMap = inGame && (LokiPoe.LocalData.WorldArea?.IsMap == true);
        bool pausedGame = false;
        try { pausedGame = inGame && LokiPoe.InstanceInfo.IsGamePaused; } catch {}
        uint areaHash = inGame ? LokiPoe.LocalData.AreaHash : 0;
        string pos = "None";
        int posX = 0;
        int posY = 0;
        bool isDead = false;
        int nearbyHostiles = 0;
        bool nearbyBoss = false;
        string cursorItem = "None";

        if (inGame && LokiPoe.Me != null)
        {
            posX = LokiPoe.Me.Position.X;
            posY = LokiPoe.Me.Position.Y;
            pos = $"{posX},{posY}";
            isDead = LokiPoe.Me.IsDead;
            try
            {
                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<DreamPoeBot.Loki.Game.Objects.Monster>())
                {
                    if (m == null || !m.IsValid || m.IsDead || !m.IsHostile || !m.IsTargetable || m.IsHidden || m.CannotDie || m.IsImprisoned)
                        continue;
                    string meta = m.Metadata ?? string.Empty;
                    string mName = m.Name ?? string.Empty;
                    if (meta.Contains("Daemon", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("InvisibleFire", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("OfferingSpike", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("MonsterMod", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("DoodadDaemons", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("PossesedDaemon", StringComparison.OrdinalIgnoreCase) ||
                        meta.Contains("PossessedDaemon", StringComparison.OrdinalIgnoreCase) ||
                        mName.Contains("Daemon", StringComparison.OrdinalIgnoreCase) ||
                        mName.Contains("OfferingSpike", StringComparison.OrdinalIgnoreCase))
                        continue;
                    bool dmgImmune = false;
                    try
                    {
                        var stats = m.Stats;
                        if (stats != null &&
                            ((stats.TryGetValue(DreamPoeBot.Loki.Game.GameData.StatTypeGGG.CannotBeDamaged, out int v1) && v1 > 0) ||
                             (stats.TryGetValue(DreamPoeBot.Loki.Game.GameData.StatTypeGGG.BaseCannotBeDamaged, out int v2) && v2 > 0) ||
                             (stats.TryGetValue((DreamPoeBot.Loki.Game.GameData.StatTypeGGG)136, out int v3) && v3 > 0) ||
                             (stats.TryGetValue((DreamPoeBot.Loki.Game.GameData.StatTypeGGG)871, out int v4) && v4 > 0)))
                            dmgImmune = true;
                    }
                    catch {}
                    if (dmgImmune)
                        continue;
                    if (m.Distance <= 65f)
                        nearbyHostiles++;
                    if (m.Rarity >= Rarity.Rare && m.Distance <= 90f)
                        nearbyBoss = true;
                }
            }
            catch {}
        }

        var openUis = new List<string>();
        try
        {
            if (LokiPoe.InGameState.InventoryUi.IsOpened) openUis.Add("InventoryUi");
            if (LokiPoe.InGameState.StashUi.IsOpened) openUis.Add("StashUi");
            if (LokiPoe.InGameState.WorldUi.IsOpened) openUis.Add("WorldUi");
            if (LokiPoe.InGameState.RewardUi.IsOpened) openUis.Add("RewardUi");
            if (LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened) openUis.Add("SkillGemcuttingUi");
            if (LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened) openUis.Add("SupportGemcuttingUi");
            if (LokiPoe.InGameState.NPCBuyWindowUi.IsOpened) openUis.Add("NPCBuyWindowUi");
            if (LokiPoe.InGameState.MerchantUI.IsOpened) openUis.Add("MerchantUI");
            if (LokiPoe.InGameState.CurrencyExchangeUi.IsOpened) openUis.Add("CurrencyExchangeUi");
            if (LokiPoe.InGameState.ReforgingBenchUi.IsOpened) openUis.Add("ReforgingBenchUi");
            if (LokiPoe.InGameState.InstillingUi.IsOpened) openUis.Add("InstillingUi");
            if (LokiPoe.InGameState.TheGenesisTreeUi.IsOpened) openUis.Add("TheGenesisTreeUi");
            if (LokiPoe.InGameState.RitualFavorsUi.IsOpened) openUis.Add("RitualFavorsUi");
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened) openUis.Add("NpcDialogUi");
            if (LokiPoe.InGameState.CheckPointUi.IsOpened) openUis.Add("CheckPointUi");
            if (LokiPoe.InGameState.SkillGemPanelUi.IsOpened) openUis.Add("SkillGemPanelUi");
            try { if (LokiPoe.InGameState.AtlasUi.IsOpened) openUis.Add("AtlasUi"); } catch {}
            try { if (LokiPoe.InGameState.AtlasUi.AtlasMapDeviceUi.IsOpened) openUis.Add("AtlasMapDeviceUi"); } catch {}
            try { if (LokiPoe.InGameState.AtlasSkillsUi.IsOpened) openUis.Add("AtlasSkillsUi"); } catch {}
            try { if (LokiPoe.InGameState.AtlasWarningDialog.IsOpened) openUis.Add("AtlasWarningDialog"); } catch {}
            try { if (LokiPoe.InGameState.DisenchantUi.IsOpened) openUis.Add("DisenchantUi"); } catch {}
            foreach (string uiName in new[] { "BattlefieldUi", "MissionsUi", "ItemContainerUi" })
            {
                try
                {
                    var igsType = typeof(LokiPoe.InGameState);
                    var uiType = igsType.GetNestedType(uiName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    if (uiType != null)
                    {
                        var isOpenedProp = uiType.GetProperty("IsOpened", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                        if (isOpenedProp != null && (isOpenedProp.GetValue(null) as bool?) == true)
                        {
                            openUis.Add(uiName);
                            continue;
                        }
                    }
                    var uiProp = igsType.GetProperty(uiName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    var uiObj = uiProp != null ? uiProp.GetValue(null) : null;
                    if (uiObj != null)
                    {
                        var isOpenedProp = uiObj.GetType().GetProperty("IsOpened", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                        if (isOpenedProp != null && (isOpenedProp.GetValue(uiObj) as bool?) == true)
                            openUis.Add(uiName);
                    }
                }
                catch {}
            }
            // Omit DeliriumUi from OpenUIs (HUD overlay whose IsDeliriumActive false-positives true in 0.4.5.106)
            if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
            {
                openUis.Add("CursorItemOverlay");
                var cItem = LokiPoe.InGameState.CursorItemOverlay.Item;
                if (cItem != null) cursorItem = $"{cItem.Name} ({cItem.Class})";
            }
        }
        catch {}

        var result = new Dictionary<string, object>
        {
            { "InGame", inGame },
            { "IsAreaLoadingStateActive", isAreaLoading },
            { "IsLoadingStateActive", isLoading },
            { "ProcessHookEnabled", hook },
            { "BotRunning", botRunning },
            { "ActiveBot", activeBot },
            { "AreaName", areaName },
            { "IsTown", isTown },
            { "IsMyHideoutArea", isMyHideoutArea },
            { "IsMap", isMap },
            { "PausedGame", pausedGame },
            { "AreaHash", areaHash },
            { "Position", pos },
            { "PosX", posX },
            { "PosY", posY },
            { "NearbyHostiles", nearbyHostiles },
            { "NearbyBoss", nearbyBoss },
            { "IsDead", isDead },
            { "CursorItem", cursorItem },
            { "OpenUIs", openUis }
        };

        return JsonConvert.SerializeObject(result);
    }
}
"@

$deepContextScript = @"
using System;
using System.Collections.Generic;
using System.Linq;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using Newtonsoft.Json;

public class Script
{
    public static object Execute()
    {
        if (!LokiPoe.IsInGame || LokiPoe.Me == null) return "{}";
        var transitions = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
            .Where(t => t != null && t.IsValid && t.IsTargetable && t.Distance <= 140f)
            .OrderBy(t => t.Distance)
            .Take(6)
            .Select(t => $"{t.Name}@{t.Position}({t.Distance:F0}f)")
            .ToList();
        var closedDoors = LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>()
            .Where(b => b != null && b.IsValid && !b.IsOpened && b.Distance <= 80f)
            .OrderBy(b => b.Distance)
            .Take(6)
            .Select(b => $"{b.Name}@{b.Position}({b.Distance:F0}f,Tgt={b.IsTargetable})")
            .ToList();
        var hostiles = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
            .Where(m => m != null && m.IsValid && !m.IsDead && m.IsHostile && m.Distance <= 80f)
            .OrderBy(m => m.Distance)
            .Take(6)
            .Select(m => $"{m.Name}@{m.Position}({m.Distance:F0}f,Tgt={m.IsTargetable})")
            .ToList();
        var loot = LokiPoe.ObjectManager.GetObjectsByType<WorldItem>()
            .Where(w => w != null && w.IsValid && w.Distance <= 60f)
            .OrderBy(w => w.Distance)
            .Take(6)
            .Select(w => $"{w.Item?.Name}@{w.Position}({w.Distance:F0}f)")
            .ToList();
        return JsonConvert.SerializeObject(new { Transitions = transitions, ClosedDoors = closedDoors, Hostiles = hostiles, Loot = loot });
    }
}
"@

if ($LoadFunctionsOnly) {
    return
}

# Locate latest log file
$logsDir = Join-Path $Dpb2LiveDir "Logs"
$logFile = Get-ChildItem -Path $logsDir -Filter "*.txt" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1

$logFileByteOffset = 0
if ($logFile) {
    $logFileByteOffset = (Get-Item $logFile.FullName).Length
}

$startTime = [System.Diagnostics.Stopwatch]::StartNew()
$tracker = New-SentinelTrackerState -StuckThresholdSeconds $StuckThresholdSeconds -SilentFreezeSeconds $SilentFreezeSeconds -TownIdleStallSeconds $TownIdleStallSeconds -CombatStallSeconds $CombatStallSeconds -MapDeviceStallSeconds $MapDeviceStallSeconds -UiOscillationTransitions $UiOscillationTransitions
$lastRecentLogLines = @()

while ($startTime.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
    Start-Sleep -Seconds $PollIntervalSeconds

    # Switch to newer log file if DPB2 restarted
    $newestLog = Get-ChildItem -Path $logsDir -Filter "*.txt" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($newestLog -and (-not $logFile -or $newestLog.FullName -ne $logFile.FullName)) {
        $logFile = $newestLog
        $logFileByteOffset = 0
    }

    # 1. Check for log file errors/exceptions and anti-ban loop patterns
    if ($logFile -and (Test-Path $logFile.FullName)) {
        try {
            $stream = [System.IO.File]::Open($logFile.FullName, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
            if ($stream.Length -gt $logFileByteOffset) {
                $stream.Seek($logFileByteOffset, [System.IO.SeekOrigin]::Begin) | Out-Null
                $reader = New-Object System.IO.StreamReader($stream)
                $newContent = $reader.ReadToEnd()
                $logFileByteOffset = $stream.Length
                $reader.Close()

                $lines = $newContent -split "\r?\n" | Where-Object { $_.Trim() -ne "" }
                $nowSec = $startTime.Elapsed.TotalSeconds
                foreach ($line in $lines) {
                    $lastRecentLogLines += $line
                    if ($lastRecentLogLines.Count -gt 25) { $lastRecentLogLines = $lastRecentLogLines[-25..-1] }

                    $logHit = Step-LogLineCheck -Tracker $tracker -Line $line -NowSec $nowSec
                    if ($null -ne $logHit) {
                        $state = Invoke-McpEvalCode -Code $telemetryScript
                        Write-IncidentSnapshot -TriggerReason $logHit.Reason -State $state -RecentLogLines $lastRecentLogLines -Diagnostics $logHit.Diag -IncludeDeepContext:($logHit.Deep)
                        exit $logHit.ExitCode
                    }
                }
            }
            $stream.Close()
        } catch {
            # Ignore file lock flickers
        }
    }

    # 2. Sample live DPB2 state via McpEval
    $state = Invoke-McpEvalCode -Code $telemetryScript
    $nowSampleSec = $startTime.Elapsed.TotalSeconds
    $evalHit = Step-StateEvaluation -Tracker $tracker -State $state -NowSec $nowSampleSec
    if ($null -ne $evalHit) {
        Write-IncidentSnapshot -TriggerReason $evalHit.Reason -State $state -RecentLogLines $lastRecentLogLines -Diagnostics $evalHit.Diag -IncludeDeepContext:($evalHit.Deep)
        exit $evalHit.ExitCode
    }
}

# Timeout reached without errors
$state = Invoke-McpEvalCode -Code $telemetryScript
$timeoutDiag = @{ TriggerCategory = "TimeoutClean" }
if ($null -eq $state -and $script:LastMcpEvalError) {
    $timeoutDiag["LastMcpEvalError"] = $script:LastMcpEvalError
}
Write-IncidentSnapshot -TriggerReason "TIMEOUT_CLEAN: Monitored for $TimeoutSeconds seconds without incident." -State $state -RecentLogLines $lastRecentLogLines -Diagnostics $timeoutDiag
exit 0
