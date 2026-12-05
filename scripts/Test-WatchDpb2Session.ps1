<#
.SYNOPSIS
    Offline syntax and synthetic-state/log-stream test suite for scripts/Watch-Dpb2Session.ps1.
#>

$ErrorActionPreference = "Stop"

$watchScript = Join-Path $PSScriptRoot "Watch-Dpb2Session.ps1"
if (-not (Test-Path $watchScript)) {
    throw "Missing $watchScript"
}

# 1. PowerShell AST Syntax Check
$tokens = $null
$errors = $null
[System.Management.Automation.Language.Parser]::ParseFile($watchScript, [ref]$tokens, [ref]$errors) | Out-Null
if ($errors -and $errors.Count -gt 0) {
    $msg = ($errors | ForEach-Object { "$($_.Extent.StartLineNumber): $($_.Message)" }) -join "`n"
    throw "PowerShell syntax errors in Watch-Dpb2Session.ps1:`n$msg"
}
Write-Output "[PASS] PowerShell AST syntax check"

# Load functions without entering live loop
. $watchScript -LoadFunctionsOnly

$passed = 0
function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw "ASSERTION FAILED: $Message" }
}

# 2. UI Oscillation Detection (InventoryUi toggling 10 edges in <25s; <10 edges must NOT false-trigger)
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 35
$hit = $null
for ($i = 0; $i -lt 10; $i++) {
    $uis = if ($i % 2 -eq 0) { @("InventoryUi") } else { @() }
    $s = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "Clearfell"; AreaHash = 111; Position = "$(100 + $i*2),200"; PosX = 100 + $i*2; PosY = 200; OpenUIs = $uis }
    $hit = Step-StateEvaluation -Tracker $t -State $s -NowSec ($i * 2.0)
    if ($i -lt 9) { Assert-True ($null -eq $hit) "UI oscillation should not fire before 10 edges (i=$i)" }
}
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 10 -and $hit.Reason -match "UI_OSCILLATION") "UI oscillation should trigger ExitCode 10"
$passed++
Write-Output "[PASS] UI open/close oscillation test"

# 3. Micro-Jitter Position Stuck (jittering <= 8f around 100,200 for > 18s)
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 60
$jitterCoords = @(@(100,200), @(103,202), @(98,197), @(102,201), @(99,203), @(101,199))
$hit = $null
for ($i = 0; $i -lt $jitterCoords.Count; $i++) {
    $x = $jitterCoords[$i][0]; $y = $jitterCoords[$i][1]
    $s = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "The Black Chambers"; AreaHash = 222; Position = "$x,$y"; PosX = $x; PosY = $y; OpenUIs = @() }
    $hit = Step-StateEvaluation -Tracker $t -State $s -NowSec ($i * 4.0)
}
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 7 -and $hit.Reason -match "POSITION_STUCK") "Micro-jitter <= 8f should trigger POSITION_STUCK after 18s"
$passed++
Write-Output "[PASS] Micro-jitter position stuck test"

# 4. Ping-Pong Pathing (oscillating 60f back and forth with 1 sticky hostile)
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 60
$pp = @(@(900,1600), @(965,1600), @(904,1605), @(962,1601), @(902,1602), @(960,1604), @(903,1601), @(964,1600))
$hit = $null
for ($i = 0; $i -lt $pp.Count; $i++) {
    $x = $pp[$i][0]; $y = $pp[$i][1]
    $s = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "The Black Chambers"; AreaHash = 333; Position = "$x,$y"; PosX = $x; PosY = $y; NearbyHostiles = 1; OpenUIs = @() }
    $hit = Step-StateEvaluation -Tracker $t -State $s -NowSec ($i * 2.0)
    if ($i -lt ($pp.Count - 1)) { Assert-True ($null -eq $hit) "Ping-pong should wait >= 14s (i=$i)" }
}
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 7 -and $hit.Reason -match "PING_PONG_PATHING") "Ping-pong pathing should trigger ExitCode 7"
$passed++
Write-Output "[PASS] Ping-pong pathing test"

# 5. McpEval Transient Disconnect Resilience (1-2 nulls ignored, 3rd triggers after 120s)
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 35
Assert-True ($null -eq (Step-StateEvaluation -Tracker $t -State $null -NowSec 122.0)) "1st McpEval null should not trigger"
Assert-True ($null -eq (Step-StateEvaluation -Tracker $t -State $null -NowSec 124.0)) "2nd McpEval null should not trigger"
$hit = Step-StateEvaluation -Tracker $t -State $null -NowSec 126.0
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 2 -and $hit.Reason -match "MCPEVAL_UNRESPONSIVE") "3rd consecutive McpEval null after 120s should trigger ExitCode 2"
$passed++
Write-Output "[PASS] McpEval transient disconnect resilience test"

# 6. Normalized Log Loop (Evading ground hazard 14x with varying coords in 15s; <14x should NOT trigger)
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 35
$hit = $null
for ($i = 0; $i -lt 14; $i++) {
    $line = "2026-11-21 15:00:50,100 [53] INFO  Logger - [ForbiddenRitesRoutine] Evading ground hazard (urgent=False) -> {$((915+$i)), $((1630+$i))}"
    $hit = Step-LogLineCheck -Tracker $t -Line $line -NowSec ($i * 0.8)
    if ($i -lt 13) { Assert-True ($null -eq $hit) "Evade loop should not trigger before 14x (i=$i)" }
}
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 8 -and $hit.Reason -match "LOOP_DETECTED_LOG") "Normalized log loop should trigger ExitCode 8 at 14x"
$passed++
Write-Output "[PASS] Normalized log-line loop test"

# 7. Benign Heartbeat, CoroutineStoppedException, Suppressing exception, ThirdPartyLoader, Waypoint Seeking
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 35
for ($i = 0; $i -lt 15; $i++) {
    Assert-True ($null -eq (Step-LogLineCheck -Tracker $t -Line "2026-11-21 15:00:51,067 [53] INFO  Logger - [NearbyAlert] I am running. Ready to count enemies." -NowSec $i)) "NearbyAlert should be ignored"
    Assert-True ($null -eq (Step-LogLineCheck -Tracker $t -Line "Buddy.Coroutines.CoroutineStoppedException: Coroutine was stopped" -NowSec $i)) "CoroutineStoppedException should be ignored"
    Assert-True ($null -eq (Step-LogLineCheck -Tracker $t -Line "2026-11-21 15:08:30,012 [53] DEBUG Logger - [ZoneExplorerTask] Suppressing shutdown/auth exception: RecastManaged requires a current SoftMagic authorization." -NowSec $i)) "Suppressing shutdown/auth exception should be ignored"
    Assert-True ($null -eq (Step-LogLineCheck -Tracker $t -Line "2026-11-21 15:08:00,100 [1] INFO  ThirdPartyLoader - [Content] :" -NowSec $i)) "ThirdPartyLoader startup lines should be ignored"
    Assert-True ($null -eq (Step-LogLineCheck -Tracker $t -Line "2026-11-21 17:12:49,213 [1] WARN  Logger - Resetting $(65+$i)" -NowSec ($i * 0.05))) "Host key-state Resetting lines on Stop should be ignored"
    Assert-True ($null -eq (Step-LogLineCheck -Tracker $t -Line "2026-11-21 14:45:19,821 [53] INFO  Logger - [LootAndInteractTask] Seeking unactivated Waypoint 'Waypoint' at {862, 812} (dist=$((230-$i*10)).0)..." -NowSec ($i * 0.2))) "Seeking Waypoint should be ignored"
}
$passed++
Write-Output "[PASS] Benign log filtering test"

# 8. Stationary 0f path for 14s should NOT trigger ORBIT_OR_POCKET_STUCK prematurely when StuckThresholdSeconds=18
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 60
for ($i = 0; $i -lt 8; $i++) {
    $s = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "The Black Chambers"; AreaHash = 555; Position = "500,500"; PosX = 500; PosY = 500; NearbyHostiles = 0; OpenUIs = @() }
    $hit = Step-StateEvaluation -Tracker $t -State $s -NowSec ($i * 2.0)
    Assert-True ($null -eq $hit) "Stationary 0f path at $($i*2)s should not trigger ORBIT_OR_POCKET_STUCK before StuckThresholdSeconds=18"
}
$passed++
Write-Output "[PASS] Stationary non-orbit threshold test"

# 9. Silent Freeze Detection (no log activity & no movement >= 35s)
$t = New-SentinelTrackerState -StuckThresholdSeconds 60 -SilentFreezeSeconds 35
$s0 = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "Clearfell"; AreaHash = 444; Position = "500,500"; PosX = 500; PosY = 500; OpenUIs = @() }
Assert-True ($null -eq (Step-StateEvaluation -Tracker $t -State $s0 -NowSec 0.0)) "Initial sample should be healthy"
Assert-True ($null -eq (Step-StateEvaluation -Tracker $t -State $s0 -NowSec 30.0)) "Should not trigger silent freeze at 30s"
$hit = Step-StateEvaluation -Tracker $t -State $s0 -NowSec 36.0
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 11 -and $hit.Reason -match "SILENT_FREEZE") "Silent freeze should trigger ExitCode 11 at 36s"
$passed++
Write-Output "[PASS] Silent freeze detection test"

# 10. WorldUi Open/Close Oscillation Detection (10 edges in <25s)
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 60
$hit = $null
for ($i = 0; $i -lt 10; $i++) {
    $uis = if ($i % 2 -eq 0) { @("WorldUi") } else { @() }
    $s = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "Volcanic Warrens"; AreaHash = 601; Position = "300,400"; PosX = 300; PosY = 400; OpenUIs = $uis }
    $hit = Step-StateEvaluation -Tracker $t -State $s -NowSec ($i * 2.0)
    if ($i -lt 9) { Assert-True ($null -eq $hit) "WorldUi oscillation should not fire before 10 edges (i=$i)" }
}
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 10 -and $hit.Reason -match "UI_OSCILLATION" -and $hit.Reason -match "WorldUi") "WorldUi oscillation should trigger ExitCode 10"
$passed++
Write-Output "[PASS] WorldUi oscillation test"

# 11. Combat Suppression of POSITION_STUCK & PING_PONG_PATHING + 90s COMBAT_STALL Ceiling
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 120 -CombatStallSeconds 90
$bossKite = @(@(900,1600), @(928,1605), @(904,1602), @(926,1601), @(902,1604), @(925,1600), @(905,1603), @(927,1602))
for ($i = 0; $i -lt $bossKite.Count; $i++) {
    $now = $i * 10.0
    [void](Step-LogLineCheck -Tracker $t -Line "2026-11-21 16:00:00 [53] INFO Logger - [ForbiddenRitesRoutine] Boss/Rare Essence Drain on 'The Prisoner'" -NowSec $now)
    $x = $bossKite[$i][0]; $y = $bossKite[$i][1]
    $s = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "Solitary Confinement"; AreaHash = 602; IsTown = $false; NearbyHostiles = 1; NearbyBoss = $true; Position = "$x,$y"; PosX = $x; PosY = $y; OpenUIs = @() }
    $hit = Step-StateEvaluation -Tracker $t -State $s -NowSec $now
    Assert-True ($null -eq $hit) "Active boss combat at ${now}s should suppress POSITION_STUCK and PING_PONG_PATHING"
}
[void](Step-LogLineCheck -Tracker $t -Line "2026-11-21 16:01:31 [53] INFO Logger - [ForbiddenRitesRoutine] Boss/Rare Essence Drain on 'The Prisoner'" -NowSec 91.0)
$sStall = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "Solitary Confinement"; AreaHash = 602; IsTown = $false; NearbyHostiles = 1; NearbyBoss = $true; Position = "910,1602"; PosX = 910; PosY = 1602; OpenUIs = @() }
$hit = Step-StateEvaluation -Tracker $t -State $sStall -NowSec 91.0
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 7 -and $hit.Reason -match "COMBAT_STALL") "90s combat stall should trigger ExitCode 7 COMBAT_STALL"
$passed++
Write-Output "[PASS] Combat suppression & 90s COMBAT_STALL ceiling test"

# 12. Town Idle-Stall Ceiling (60s when NoTasksRan & no crafting/stash/merchant UI open; suppressed when StashUi open)
$t = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 120 -TownIdleStallSeconds 60
[void](Step-LogLineCheck -Tracker $t -Line "2026-11-21 16:00:00 [53] DEBUG Logger - [LoopWatchdog] Stationary at {500,600} runRes=NoTasksRan" -NowSec 0.0)
$sStash = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "Kingsmarch"; AreaHash = 603; IsTown = $true; RecentNoTasksRan = $true; Position = "500,600"; PosX = 500; PosY = 600; OpenUIs = @("StashUi") }
Assert-True ($null -eq (Step-StateEvaluation -Tracker $t -State $sStash -NowSec 0.0)) "StashUi in Town should be healthy"
[void](Step-LogLineCheck -Tracker $t -Line "2026-11-21 16:01:05 [53] INFO Logger - [NearbyAlert] Heartbeat" -NowSec 65.0)
Assert-True ($null -eq (Step-StateEvaluation -Tracker $t -State $sStash -NowSec 65.0)) "StashUi in Town should suppress TOWN_IDLE_STALL even past 60s"

$sTownIdle = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "Kingsmarch"; AreaHash = 603; IsTown = $true; RecentNoTasksRan = $true; Position = "500,600"; PosX = 500; PosY = 600; OpenUIs = @() }
Assert-True ($null -eq (Step-StateEvaluation -Tracker $t -State $sTownIdle -NowSec 70.0)) "Initial Town idle anchor at 70s should not fire yet"
[void](Step-LogLineCheck -Tracker $t -Line "2026-11-21 16:02:00 [53] INFO Logger - [NearbyAlert] Heartbeat" -NowSec 120.0)
Assert-True ($null -eq (Step-StateEvaluation -Tracker $t -State $sTownIdle -NowSec 120.0)) "Town idle at +50s should not fire before 60s"
[void](Step-LogLineCheck -Tracker $t -Line "2026-11-21 16:02:11 [53] INFO Logger - [NearbyAlert] Heartbeat" -NowSec 131.0)
$hit = Step-StateEvaluation -Tracker $t -State $sTownIdle -NowSec 131.0
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 7 -and $hit.Reason -match "TOWN_IDLE_STALL") "Town idle >60s with NoTasksRan & no Town UI should trigger TOWN_IDLE_STALL"
$passed++
Write-Output "[PASS] 60s TOWN_IDLE_STALL & StashUi suppression test"

# 13. Default StuckThresholdSeconds == 40, MapDeviceStallSeconds == 25 & UiOscillationTransitions == 10
$tDefault = New-SentinelTrackerState -SilentFreezeSeconds 120
Assert-True ($tDefault.StuckThresholdSeconds -eq 40 -and $tDefault.MapDeviceStallSeconds -eq 25 -and $tDefault.UiOscillationTransitions -eq 10) "Default StuckThresholdSeconds=40, MapDeviceStallSeconds=25, UiOscillationTransitions=10"
$sField = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; AreaName = "Augury"; AreaHash = 701; IsMap = $true; Position = "200,300"; PosX = 200; PosY = 300; OpenUIs = @() }
Assert-True ($null -eq (Step-StateEvaluation -Tracker $tDefault -State $sField -NowSec 0.0)) "Initial field state should be healthy"
Assert-True ($null -eq (Step-StateEvaluation -Tracker $tDefault -State $sField -NowSec 35.0)) "Should not trigger POSITION_STUCK at 35s when default threshold is 40s"
$hit = Step-StateEvaluation -Tracker $tDefault -State $sField -NowSec 41.0
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 7 -and $hit.Reason -match "POSITION_STUCK") "Should trigger POSITION_STUCK after 40s default"
$passed++
Write-Output "[PASS] Default 40s StuckThresholdSeconds test"

# 14. 25s MAP_DEVICE_STALL & AtlasUi Oscillation
$tMapDev = New-SentinelTrackerState -SilentFreezeSeconds 120 -MapDeviceStallSeconds 25
$sAtlasOpen = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; IsTown = $true; AreaName = "The Ziggurat Refuge"; AreaHash = 702; Position = "649,692"; PosX = 649; PosY = 692; OpenUIs = @("AtlasUi", "AtlasMapDeviceUi") }
Assert-True ($null -eq (Step-StateEvaluation -Tracker $tMapDev -State $sAtlasOpen -NowSec 0.0)) "Initial AtlasUi open should be healthy"
Assert-True ($null -eq (Step-StateEvaluation -Tracker $tMapDev -State $sAtlasOpen -NowSec 20.0)) "AtlasUi open at 20s should not stall before 25s"
$hit = Step-StateEvaluation -Tracker $tMapDev -State $sAtlasOpen -NowSec 26.0
Assert-True ($null -ne $hit -and $hit.ExitCode -eq 7 -and $hit.Reason -match "MAP_DEVICE_STALL") "AtlasUi open >25s should trigger MAP_DEVICE_STALL"

$tAtlasOsc = New-SentinelTrackerState -SilentFreezeSeconds 120
$hitOsc = $null
for ($i = 0; $i -lt 10; $i++) {
    $uis = if ($i % 2 -eq 0) { @("AtlasUi") } else { @() }
    $sOsc = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; IsTown = $true; AreaName = "The Ziggurat Refuge"; AreaHash = 703; Position = "649,692"; PosX = 649; PosY = 692; OpenUIs = $uis }
    $hitOsc = Step-StateEvaluation -Tracker $tAtlasOsc -State $sOsc -NowSec ($i * 2.0)
    if ($i -lt 9) { Assert-True ($null -eq $hitOsc) "AtlasUi oscillation should not fire before 10 edges (i=$i)" }
}
Assert-True ($null -ne $hitOsc -and $hitOsc.ExitCode -eq 10 -and $hitOsc.Reason -match "AtlasUi") "AtlasUi oscillation should trigger ExitCode 10"
$passed++
Write-Output "[PASS] 25s MAP_DEVICE_STALL & AtlasUi oscillation test"

# 15. 6s (3-Poll) Map-Death Resurrect Grace Window vs Immediate Campaign Death
$tMapDeath = New-SentinelTrackerState
$sMapDead = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; IsMap = $true; AreaName = "Savannah"; AreaHash = 704; Position = "400,400"; PosX = 400; PosY = 400; IsDead = $true; OpenUIs = @() }
Assert-True ($null -eq (Step-StateEvaluation -Tracker $tMapDeath -State $sMapDead -NowSec 0.0)) "Map death poll 1 (0s) must allow resurrect grace"
Assert-True ($null -eq (Step-StateEvaluation -Tracker $tMapDeath -State $sMapDead -NowSec 2.0)) "Map death poll 2 (2s) must allow resurrect grace"
Assert-True ($null -eq (Step-StateEvaluation -Tracker $tMapDeath -State $sMapDead -NowSec 4.0)) "Map death poll 3 (4s) must allow resurrect grace"
$hitDead4 = Step-StateEvaluation -Tracker $tMapDeath -State $sMapDead -NowSec 6.0
Assert-True ($null -ne $hitDead4 -and $hitDead4.ExitCode -eq 5 -and $hitDead4.Reason -match "PLAYER_DEAD") "Map death persisting to poll 4 / 6s must emit ExitCode 5 PLAYER_DEAD"

$tCampDeath = New-SentinelTrackerState
$sCampDead = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; IsMap = $false; AreaName = "Clearfell"; AreaHash = 705; Position = "100,100"; PosX = 100; PosY = 100; IsDead = $true; OpenUIs = @() }
$hitCamp = Step-StateEvaluation -Tracker $tCampDeath -State $sCampDead -NowSec 0.0
Assert-True ($null -ne $hitCamp -and $hitCamp.ExitCode -eq 5) "Campaign death (IsMap=false) must emit ExitCode 5 immediately"
$passed++
Write-Output "[PASS] 6s (3-poll) map-death resurrect grace window test"

# 16. [FinishCurrentAction] & Boss-Fight / Flask Benign Log Exclusions
$tBenign = New-SentinelTrackerState
for ($i = 0; $i -lt 15; $i++) {
    Assert-True ($null -eq (Step-LogLineCheck -Tracker $tBenign -Line "2026-12-03 20:47:41,100 [11] DEBUG Logger - [FinishCurrentAction][True] Waited $(100+$i*50) ms for the action to finish Interaction." -NowSec ($i * 0.2))) "[FinishCurrentAction] must be ignored"
    Assert-True ($null -eq (Step-LogLineCheck -Tracker $tBenign -Line "2026-12-03 20:50:00,100 [11] INFO  Logger - [ForbiddenRitesRoutine] Orbiting Unique Boss 'Zalmarath' at dist=35.0" -NowSec ($i * 0.5))) "Orbiting Unique Boss must be ignored"
    Assert-True ($null -eq (Step-LogLineCheck -Tracker $tBenign -Line "2026-12-03 20:50:00,200 [11] INFO  Logger - [FlaskAndDefenseTask] Used Life Flask (slot=1)" -NowSec ($i * 0.5))) "Used Life Flask must be ignored"
}
$passed++
Write-Output "[PASS] [FinishCurrentAction] & boss/flask benign log filtering test"

# 17. PausedGame Simulation Pause Suppression (POSITION_STUCK, UI_OSCILLATION, SILENT_FREEZE, COMBAT_STALL)
$tPaused = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 20 -CombatStallSeconds 20
for ($i = 0; $i -lt 12; $i++) {
    $uis = if ($i % 2 -eq 0) { @("InventoryUi") } else { @() }
    $sPaused = @{
        InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; PausedGame = $true;
        AreaName = "Savannah"; AreaHash = 808; IsMap = $true; IsMyHideoutArea = $false;
        Position = "500,500"; PosX = 500; PosY = 500; NearbyHostiles = 2;
        CursorItem = "Exalted Orb (Currency)"; OpenUIs = $uis
    }
    Assert-True ($null -eq (Step-StateEvaluation -Tracker $tPaused -State $sPaused -NowSec ($i * 5.0))) "PausedGame=true must suppress all stall & oscillation triggers (i=$i)"
}
$sResumed = @{
    InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; PausedGame = $false;
    AreaName = "Savannah"; AreaHash = 808; IsMap = $true; IsMyHideoutArea = $false;
    Position = "500,500"; PosX = 500; PosY = 500; NearbyHostiles = 0; OpenUIs = @()
}
Assert-True ($null -eq (Step-StateEvaluation -Tracker $tPaused -State $sResumed -NowSec 62.0)) "First tick after unpausing must not immediately trigger stall"
$passed++
Write-Output "[PASS] PausedGame stall & UI oscillation suppression test"

# 18. Town InventoryUi Oscillation Parity (12 edges in Town must NOT trigger; 16 edges in Town DO; 10 edges outside Town DO)
$tTownInv = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 60
$hitTownInv = $null
for ($i = 0; $i -lt 16; $i++) {
    $uis = if ($i % 2 -eq 0) { @("InventoryUi") } else { @() }
    $sTownInv = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; IsTown = $true; AreaName = "The Ziggurat Refuge"; AreaHash = 901; Position = "$(400 + $i),500"; PosX = 400 + $i; PosY = 500; OpenUIs = $uis }
    $hitTownInv = Step-StateEvaluation -Tracker $tTownInv -State $sTownInv -NowSec ($i * 1.5)
    if ($i -lt 15) {
        Assert-True ($null -eq $hitTownInv) "Town InventoryUi oscillation must NOT trigger before 16 edges (edge $($i + 1))"
    }
    if ($i -eq 11) {
        Assert-True ($null -eq $hitTownInv) "12 InventoryUi edges in Town (IsTown=true) must NOT trigger UI_OSCILLATION"
    }
}
Assert-True ($null -ne $hitTownInv -and $hitTownInv.ExitCode -eq 10 -and $hitTownInv.Reason -match "UI_OSCILLATION" -and $hitTownInv.Diag.UiTransitions -eq 16) "16 InventoryUi edges in Town must trigger ExitCode 10 UI_OSCILLATION"

$tFieldInv = New-SentinelTrackerState -StuckThresholdSeconds 18 -SilentFreezeSeconds 60
$hitFieldInv = $null
for ($i = 0; $i -lt 10; $i++) {
    $uis = if ($i % 2 -eq 0) { @("InventoryUi") } else { @() }
    $sFieldInv = @{ InGame = $true; ProcessHookEnabled = $true; BotRunning = $true; IsTown = $false; AreaName = "Savannah"; AreaHash = 902; Position = "$(200 + $i),300"; PosX = 200 + $i; PosY = 300; OpenUIs = $uis }
    $hitFieldInv = Step-StateEvaluation -Tracker $tFieldInv -State $sFieldInv -NowSec ($i * 1.5)
    if ($i -lt 9) { Assert-True ($null -eq $hitFieldInv) "Non-Town InventoryUi must not trigger before 10 edges (edge $($i + 1))" }
}
Assert-True ($null -ne $hitFieldInv -and $hitFieldInv.ExitCode -eq 10 -and $hitFieldInv.Reason -match "UI_OSCILLATION" -and $hitFieldInv.Diag.UiTransitions -eq 10) "10 InventoryUi edges outside Town (IsTown=false) must trigger ExitCode 10 UI_OSCILLATION"
$passed++
Write-Output "[PASS] Town InventoryUi 16-edge parity & non-Town 10-edge threshold test"

Write-Output "ALL $passed SYNTHETIC TESTS + SYNTAX CHECK PASSED."
