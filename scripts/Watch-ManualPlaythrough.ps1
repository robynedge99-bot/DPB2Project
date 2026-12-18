<#
.SYNOPSIS
    Read-only Manual Playthrough Telemetry Observer for PoE2 + DPBMcpEval.
.DESCRIPTION
    Watches player position, area transitions, open dialogs/UIs, nearby interactables/NPCs/transitions (<=140f),
    and StateMachine stage transitions via strictly read-only DPBMcpEval queries. Captures throttled PNG screenshots
    when a StateMachine stage flips, NpcDialogUi opens, or the area changes.
#>
param(
    [int]$DurationSeconds = 300,
    [int]$IntervalMs = 1500,
    [string]$LogPath = (Join-Path (Split-Path -Parent $PSScriptRoot) "captures\manual_play_trace.log"),
    [string]$McpUrl = "http://localhost:5100/mcp"
)

$ErrorActionPreference = "Continue"
$CaptureScript = Join-Path $PSScriptRoot "Capture-Poe2Screen.ps1"
$SnapDir = Split-Path -Parent $LogPath
if ($SnapDir -and -not (Test-Path -LiteralPath $SnapDir)) {
    New-Item -ItemType Directory -Path $SnapDir -Force | Out-Null
}

$csharp = @'
using System;
using System.Collections.Generic;
using System.Linq;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using Newtonsoft.Json;

public class Script {
    private static string SafeStaticProp(Type t, string propName) {
        if (t == null) return "";
        try { return t.GetProperty(propName)?.GetValue(null)?.ToString() ?? ""; } catch { return ""; }
    }

    private static string SafeProp(object obj, string propName) {
        if (obj == null) return "";
        try {
            var p = obj.GetType().GetProperty(propName);
            var v = p?.GetValue(obj);
            return v?.ToString() ?? "";
        } catch { return ""; }
    }

    public static object Execute() {
        if (!LokiPoe.IsInGame || LokiPoe.Me == null)
            return JsonConvert.SerializeObject(new { inGame = false });

        var area = LokiPoe.CurrentWorldArea;
        var me = LokiPoe.Me;
        var pos = me.Position;

        bool npcOpen = false, rewardOpen = false, worldOpen = false, stashOpen = false, invOpen = false;
        string npcTitle = "", npcText = "";
        var npcOptions = new List<string>();
        try { npcOpen = LokiPoe.InGameState.NpcDialogUi.IsOpened; } catch { }
        try { rewardOpen = LokiPoe.InGameState.RewardUi.IsOpened; } catch { }
        try { worldOpen = LokiPoe.InGameState.WorldUi.IsOpened; } catch { }
        try { stashOpen = LokiPoe.InGameState.StashUi.IsOpened; } catch { }
        try { invOpen = LokiPoe.InGameState.InventoryUi.IsOpened; } catch { }

        if (npcOpen) {
            try { npcTitle = SafeStaticProp(typeof(LokiPoe.InGameState.NpcDialogUi), "Title"); } catch { }
            try {
                var p = typeof(LokiPoe.InGameState.NpcDialogUi).GetProperty("DialogEntries");
                var opts = p?.GetValue(null) as System.Collections.IEnumerable;
                if (opts != null) {
                    foreach (var o in opts) {
                        if (o == null) continue;
                        string txt = SafeProp(o, "Text");
                        if (string.IsNullOrEmpty(txt)) txt = o.ToString();
                        if (!string.IsNullOrEmpty(txt)) npcOptions.Add(txt);
                    }
                }
            } catch { }
        }

        var objs = new List<object>();
        var raw = LokiPoe.ObjectManager.Objects;
        if (raw != null) {
            foreach (var o in raw) {
                try {
                    if (o == null || !o.IsValid) continue;
                    float dist = o.Distance;
                    if (dist > 140f) continue;
                    string t = o.GetType().Name;
                    if (t == "Effect" || t == "LocalPlayer" || t == "Player") continue;
                    string name = o.Name ?? "";
                    string meta = o.Metadata ?? "";
                    if (t == "Monster" && !name.Contains("Deranged", StringComparison.OrdinalIgnoreCase) && !meta.Contains("Deranged", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool targ = false;
                    try { targ = o.IsTargetable; } catch { }
                    bool hasIcon = false;
                    try { hasIcon = o.HasNpcFloatingIcon; } catch { }

                    var stages = new List<string>();
                    try {
                        var smc = o.Components?.StateMachineComponent;
                        if (smc?.StageStates != null) {
                            foreach (var st in smc.StageStates) {
                                if (st == null) continue;
                                string sn = SafeProp(st, "Name");
                                string sv = SafeProp(st, "Value");
                                if (!string.IsNullOrEmpty(sn))
                                    stages.Add($"{sn}={sv}");
                            }
                        }
                    } catch { }

                    if (meta.Contains("Doodads/") && !targ && stages.Count == 0)
                        continue;

                    objs.Add(new {
                        id = o.Id,
                        type = t,
                        name = name,
                        meta = meta,
                        pos = $"{o.Position.X},{o.Position.Y}",
                        dist = Math.Round(dist, 0),
                        targ = targ,
                        icon = hasIcon,
                        sm = string.Join(",", stages)
                    });
                } catch { }
            }
        }

        return JsonConvert.SerializeObject(new {
            inGame = true,
            area = area?.Name ?? "",
            areaId = area?.Id ?? "",
            areaHash = LokiPoe.LocalData.AreaHash,
            posX = pos.X,
            posY = pos.Y,
            ui = new { npcOpen, rewardOpen, worldOpen, stashOpen, invOpen, npcTitle, npcText, npcOptions },
            objs = objs
        });
    }
}
'@

function Write-Trace {
    param([string]$Line)
    $ts = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss.fff")
    $entry = "[$ts] $Line"
    Add-Content -LiteralPath $LogPath -Value $entry -Encoding UTF8
    Write-Host $entry
}

$prevAreaHash = 0
$prevPosX = -99999
$prevPosY = -99999
$prevUiKey = ""
$prevObjMap = @{}
$lastSnapUtc = [DateTime]::MinValue
$endUtc = (Get-Date).ToUniversalTime().AddSeconds($DurationSeconds)
$firstTick = $true

Write-Trace "Observer started (duration=${DurationSeconds}s, interval=${IntervalMs}ms)."

while ((Get-Date).ToUniversalTime() -lt $endUtc) {
    $snapReason = $null
    try {
        $body = @{ jsonrpc = "2.0"; id = 1; method = "tools/call"; params = @{ name = "execute"; arguments = @{ code = $csharp } } } | ConvertTo-Json -Depth 5
        $resp = Invoke-RestMethod -Method Post -Uri $McpUrl -ContentType "application/json" -Body $body -TimeoutSec 6 -ErrorAction Stop
        $rawText = $resp.result.content[0].text
        if ($rawText -match '^Result:\s*"(.*)"\s*$') {
            $jsonStr = $Matches[1] | ForEach-Object { [System.Text.RegularExpressions.Regex]::Unescape($_) }
        } elseif ($rawText -match '^Compilation failed:' -or $rawText -match '^Execution failed:') {
            Write-Trace "MCP_ERROR: $rawText"
            Start-Sleep -Milliseconds $IntervalMs
            continue
        } else {
            $jsonStr = $rawText
        }

        $data = $jsonStr | ConvertFrom-Json
        if (-not $data.inGame) {
            if ($firstTick) { Write-Trace "Not in game yet."; $firstTick = $false }
            Start-Sleep -Milliseconds $IntervalMs
            continue
        }

        if ($firstTick) {
            Write-Trace "INITIAL Area='$($data.area)' ($($data.areaId), Hash=$($data.areaHash)) Pos=($($data.posX),$($data.posY)) NearbyObjs=$(@($data.objs).Count)"
            foreach ($o in @($data.objs) | Select-Object -First 15) {
                Write-Trace "  INIT_OBJ id=$($o.id) d=$($o.dist) $($o.type) targ=$($o.targ) icon=$($o.icon) name='$($o.name)' meta='$($o.meta)' pos=$($o.pos) sm=[$($o.sm)]"
            }
            $prevAreaHash = $data.areaHash
            $prevPosX = [int]$data.posX
            $prevPosY = [int]$data.posY
            $firstTick = $false
        }

        if ($data.areaHash -ne $prevAreaHash) {
            Write-Trace "AREA_CHANGE -> '$($data.area)' ($($data.areaId), Hash=$($data.areaHash)) Pos=($($data.posX),$($data.posY))"
            $prevAreaHash = $data.areaHash
            $prevObjMap = @{}
            $snapReason = "area"
        }

        $dx = [int]$data.posX - $prevPosX
        $dy = [int]$data.posY - $prevPosY
        if ([math]::Sqrt($dx * $dx + $dy * $dy) -ge 60) {
            Write-Trace "MOVE Pos=($($data.posX),$($data.posY)) Area='$($data.area)'"
            $prevPosX = [int]$data.posX
            $prevPosY = [int]$data.posY
        }

        $optsStr = (@($data.ui.npcOptions) -join " | ")
        $uiKey = "npc=$($data.ui.npcOpen)|rew=$($data.ui.rewardOpen)|wld=$($data.ui.worldOpen)|sth=$($data.ui.stashOpen)|inv=$($data.ui.invOpen)|t=$($data.ui.npcTitle)|o=$optsStr"
        if ($uiKey -ne $prevUiKey) {
            if ($data.ui.npcOpen -or $data.ui.rewardOpen -or $data.ui.worldOpen -or $data.ui.stashOpen -or $data.ui.invOpen) {
                Write-Trace "UI_CHANGE npc=$($data.ui.npcOpen) reward=$($data.ui.rewardOpen) world=$($data.ui.worldOpen) stash=$($data.ui.stashOpen) inv=$($data.ui.invOpen) title='$($data.ui.npcTitle)' opts=[$optsStr]"
                if ($data.ui.npcOpen) { $snapReason = "dialog" }
            } elseif ($prevUiKey -ne "") {
                Write-Trace "UI_CLOSED"
            }
            $prevUiKey = $uiKey
        }

        $curObjMap = @{}
        foreach ($o in @($data.objs)) {
            $id = [string]$o.id
            $curObjMap[$id] = $o
            $sig = "$($o.targ)|$($o.icon)|$($o.sm)"
            if (-not $prevObjMap.ContainsKey($id)) {
                if ([double]$o.dist -le 80 -or $o.type -eq "Npc" -or $o.type -eq "AreaTransition" -or $o.name -match "Deranged") {
                    Write-Trace "OBJ_NEAR id=$id d=$($o.dist) $($o.type) targ=$($o.targ) icon=$($o.icon) name='$($o.name)' meta='$($o.meta)' pos=$($o.pos) sm=[$($o.sm)]"
                }
            } else {
                $p = $prevObjMap[$id]
                $psig = "$($p.targ)|$($p.icon)|$($p.sm)"
                if ($sig -ne $psig) {
                    Write-Trace "OBJ_FLIP id=$id $($o.type) name='$($o.name)' targ: $($p.targ)->$($o.targ) icon: $($p.icon)->$($o.icon) sm: [$($p.sm)]->[$($o.sm)] pos=$($o.pos)"
                    if ($p.sm -ne $o.sm) { $snapReason = "sm" }
                }
            }
        }
        $prevObjMap = $curObjMap

        if ($snapReason -and (Test-Path -LiteralPath $CaptureScript)) {
            $now = (Get-Date).ToUniversalTime()
            if (($now - $lastSnapUtc).TotalSeconds -ge 5) {
                $lastSnapUtc = $now
                $snapName = "manual_snap_" + (Get-Date).ToString("HHmmss") + ".png"
                $snapPath = Join-Path $SnapDir $snapName
                try {
                    & powershell -ExecutionPolicy Bypass -File $CaptureScript -OutputPath $snapPath | Out-Null
                    Write-Trace "SNAP_SAVED ($snapReason) -> $snapPath"
                } catch { }
            }
        }
    } catch {
        Write-Trace "LOOP_ERR: $($_.Exception.Message)"
    }

    Start-Sleep -Milliseconds $IntervalMs
}
Write-Trace "Observer finished cleanly."
