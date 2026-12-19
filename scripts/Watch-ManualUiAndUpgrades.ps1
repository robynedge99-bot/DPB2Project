<#
.SYNOPSIS
    Read-only Manual UI, Skill, Gear, and Upgrade Telemetry Observer for PoE2 + DPBMcpEval.
.DESCRIPTION
    Continuously observes (read-only) open UIs, Stash tab switches, cursor items, skill gems & linked supports,
    equipped gear, main inventory bag, resistances, Spirit, ES/HP, Gold, and PoE2 client-relative mouse coordinates.
    Appends compact JSONL events on every state change (plus a 60s idle heartbeat) so manual actions can be
    studied and fed back into ForbiddenRitesSuite automation.
#>
param(
    [int]$DurationSeconds = 3600,
    [int]$IntervalMs = 1000,
    [string]$OutputPath = (Join-Path (Split-Path -Parent $PSScriptRoot) "captures\manual_ui_upgrade_trace.jsonl"),
    [string]$McpUrl = "http://127.0.0.1:5100/mcp"
)

$ErrorActionPreference = "Continue"

$outDir = Split-Path -Parent $OutputPath
if ($outDir -and -not (Test-Path -LiteralPath $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class Poe2MouseNative {
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
}
"@ -ErrorAction SilentlyContinue

function Get-Poe2MouseClient {
    try {
        $cursor = [System.Windows.Forms.Cursor]::Position
        $proc = Get-Process -Name "PathOfExile*" -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
        if ($proc) {
            $pt = New-Object Poe2MouseNative+POINT
            $pt.X = 0
            $pt.Y = 0
            if ([Poe2MouseNative]::ClientToScreen($proc.MainWindowHandle, [ref]$pt)) {
                return @{ x = ($cursor.X - $pt.X); y = ($cursor.Y - $pt.Y) }
            }
        }
        return @{ x = $cursor.X; y = $cursor.Y }
    } catch {
        return @{ x = -1; y = -1 }
    }
}

$csharp = @'
using System;
using System.Collections.Generic;
using System.Linq;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using Newtonsoft.Json;

public class Script {
    private static bool SafeIsOpened(Type uiType) {
        if (uiType == null) return false;
        try {
            var p = uiType.GetProperty("IsOpened");
            if (p != null && p.GetMethod != null && p.GetMethod.IsStatic) {
                var val = p.GetValue(null);
                if (val is bool b) return b;
            }
        } catch { }
        return false;
    }

    private static int GetStat(IDictionary<StatTypeGGG, int> stats, StatTypeGGG key) {
        if (stats == null) return 0;
        return stats.TryGetValue(key, out int v) ? v : 0;
    }

    public static object Execute() {
        if (!LokiPoe.IsInGame || LokiPoe.Me == null) {
            return JsonConvert.SerializeObject(new { inGame = false });
        }

        var me = LokiPoe.Me;
        var area = LokiPoe.CurrentWorldArea;
        var st = me.Stats;

        var openUis = new List<string>();
        var uiChecks = new (string Name, Type Type)[] {
            ("InventoryUi", typeof(LokiPoe.InGameState.InventoryUi)),
            ("StashUi", typeof(LokiPoe.InGameState.StashUi)),
            ("SkillGemPanelUi", typeof(LokiPoe.InGameState.SkillGemPanelUi)),
            ("SkillsUi", typeof(LokiPoe.InGameState.SkillsUi)),
            ("Gemcutting", typeof(LokiPoe.InGameState.Gemcutting)),
            ("MerchantUI", typeof(LokiPoe.InGameState.MerchantUI)),
            ("TradeUi", typeof(LokiPoe.InGameState.TradeUi)),
            ("NpcDialogUi", typeof(LokiPoe.InGameState.NpcDialogUi)),
            ("WorldUi", typeof(LokiPoe.InGameState.WorldUi)),
            ("AtlasSkillsUi", typeof(LokiPoe.InGameState.AtlasSkillsUi))
        };
        foreach (var check in uiChecks) {
            if (SafeIsOpened(check.Type))
                openUis.Add(check.Name);
        }
        openUis.Sort(StringComparer.Ordinal);

        string stashTab = "";
        try {
            if (SafeIsOpened(typeof(LokiPoe.InGameState.StashUi)))
                stashTab = LokiPoe.InGameState.StashUi.TabControl?.CurrentTabName ?? "";
        } catch { }

        string cursorItem = "";
        try {
            var ci = LokiPoe.InGameState.CursorItemOverlay.Item;
            if (ci != null && ci.IsValid)
                cursorItem = ci.FullName ?? ci.Name ?? "";
        } catch { }

        var skills = new List<string>();
        try {
            var gemInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.SkillGemSlots);
            if (gemInv?.Items != null) {
                foreach (var g in gemInv.Items) {
                    if (g == null || !g.IsValid) continue;
                    var supps = g.SocketedGems != null
                        ? g.SocketedGems.Where(x => x != null).Select(x => x.Name ?? "").OrderBy(n => n, StringComparer.Ordinal).ToList()
                        : new List<string>();
                    skills.Add($"{g.Name}|Lv{g.SkillGemLevel}|S{g.SocketCount}|[{string.Join(",", supps)}]");
                }
            }
            skills.Sort(StringComparer.Ordinal);
        } catch { }

        var gear = new List<string>();
        try {
            foreach (InventorySlot slot in Enum.GetValues(typeof(InventorySlot))) {
                if (slot == InventorySlot.Main ||
                    slot == InventorySlot.Cursor ||
                    slot == InventorySlot.SkillGemSlots ||
                    slot == InventorySlot.Flasks)
                    continue;
                var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(slot);
                if (inv?.Items == null) continue;
                foreach (var it in inv.Items) {
                    if (it == null || !it.IsValid) continue;
                    gear.Add($"[{slot}]={it.FullName ?? it.Name}(iLvl{it.ItemLevel})");
                }
            }
            gear.Sort(StringComparer.Ordinal);
        } catch { }

        var bag = new List<string>();
        try {
            var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            if (mainInv?.Items != null) {
                foreach (var it in mainInv.Items) {
                    if (it == null || !it.IsValid) continue;
                    bag.Add($"x{it.StackCount} {it.FullName ?? it.Name}");
                }
            }
            bag.Sort(StringComparer.Ordinal);
        } catch { }

        return JsonConvert.SerializeObject(new {
            inGame = true,
            area = area?.Name ?? "",
            areaId = area?.Id ?? "",
            hp = me.MaxHealth,
            es = me.EnergyShieldMax,
            mana = me.MaxMana,
            spiritReserved = me.Spirit.Reserved,
            spiritTotal = me.Spirit.Total,
            gold = LokiPoe.InstanceInfo.PlayerGolds,
            resists = new {
                fire = GetStat(st, StatTypeGGG.UncappedFireDamageResistancePct),
                cold = GetStat(st, StatTypeGGG.UncappedColdDamageResistancePct),
                lightning = GetStat(st, StatTypeGGG.UncappedLightningDamageResistancePct),
                chaos = GetStat(st, StatTypeGGG.UncappedChaosDamageResistancePct)
            },
            openUis = openUis,
            stashTab = stashTab,
            cursorItem = cursorItem,
            skills = skills,
            gear = gear,
            bag = bag
        });
    }
}
'@

function Get-ListDiff {
    param(
        [string[]]$Before,
        [string[]]$After
    )
    $bCounts = @{}
    foreach ($x in @($Before)) {
        if ($null -eq $x) { continue }
        $k = [string]$x
        $bCounts[$k] = ($bCounts[$k] + 1)
    }
    $aCounts = @{}
    foreach ($x in @($After)) {
        if ($null -eq $x) { continue }
        $k = [string]$x
        $aCounts[$k] = ($aCounts[$k] + 1)
    }
    $added = @()
    $removed = @()
    $allKeys = @($bCounts.Keys + $aCounts.Keys | Sort-Object -Unique)
    foreach ($k in $allKeys) {
        $bc = [int]$bCounts[$k]
        $ac = [int]$aCounts[$k]
        if ($ac -gt $bc) {
            for ($i = 0; $i -lt ($ac - $bc); $i++) { $added += $k }
        } elseif ($bc -gt $ac) {
            for ($i = 0; $i -lt ($bc - $ac); $i++) { $removed += $k }
        }
    }
    return @{ added = $added; removed = $removed }
}

function Write-JsonlEvent {
    param([hashtable]$Payload)
    $line = $Payload | ConvertTo-Json -Depth 6 -Compress
    Add-Content -LiteralPath $OutputPath -Value $line -Encoding UTF8
}

$prev = $null
$lastEmitUtc = [DateTime]::MinValue
$endUtc = (Get-Date).ToUniversalTime().AddSeconds($DurationSeconds)

Write-Host "Watch-ManualUiAndUpgrades started -> $OutputPath (duration=${DurationSeconds}s, interval=${IntervalMs}ms)"

while ((Get-Date).ToUniversalTime() -lt $endUtc) {
    try {
        $body = @{
            jsonrpc = "2.0"
            id = 1
            method = "tools/call"
            params = @{
                name = "execute"
                arguments = @{ code = $csharp }
            }
        } | ConvertTo-Json -Depth 5

        $resp = Invoke-RestMethod -Method Post -Uri $McpUrl -ContentType "application/json" -Body $body -TimeoutSec 6 -ErrorAction Stop
        $rawText = $resp.result.content[0].text
        if ($rawText -match '^Result:\s*"(.*)"\s*$') {
            $jsonStr = [System.Text.RegularExpressions.Regex]::Unescape($Matches[1])
        } elseif ($rawText -match '^Compilation failed:' -or $rawText -match '^Execution failed:') {
            Write-JsonlEvent @{
                tsUtc = (Get-Date).ToUniversalTime().ToString("o")
                events = @("mcp_error")
                error = $rawText
            }
            Start-Sleep -Milliseconds $IntervalMs
            continue
        } else {
            $jsonStr = $rawText
        }

        $cur = $jsonStr | ConvertFrom-Json
        if (-not $cur.inGame) {
            Start-Sleep -Milliseconds $IntervalMs
            continue
        }

        $nowUtc = (Get-Date).ToUniversalTime()
        $mouse = Get-Poe2MouseClient
        $statsObj = @{
            hp = $cur.hp
            es = $cur.es
            mana = $cur.mana
            spirit = "$($cur.spiritReserved)/$($cur.spiritTotal)"
            resists = @{
                fire = $cur.resists.fire
                cold = $cur.resists.cold
                lightning = $cur.resists.lightning
                chaos = $cur.resists.chaos
            }
            gold = $cur.gold
        }

        if ($null -eq $prev) {
            Write-JsonlEvent @{
                tsUtc = $nowUtc.ToString("o")
                events = @("baseline")
                area = $cur.area
                areaId = $cur.areaId
                mouseClient = $mouse
                openUis = @($cur.openUis)
                stashTab = $cur.stashTab
                cursorItem = $cur.cursorItem
                skills = @($cur.skills)
                gear = @($cur.gear)
                bag = @($cur.bag)
                stats = $statsObj
            }
            $prev = $cur
            $lastEmitUtc = $nowUtc
        } else {
            $events = @()
            $diff = @{}

            if (($cur.areaId -ne $prev.areaId) -or ($cur.area -ne $prev.area)) {
                $events += "area_changed"
            }

            $prevUiKey = (@($prev.openUis) -join ",")
            $curUiKey = (@($cur.openUis) -join ",")
            if (($prevUiKey -ne $curUiKey) -or ($prev.stashTab -ne $cur.stashTab)) {
                $events += "ui_changed"
            }

            if ($prev.cursorItem -ne $cur.cursorItem) {
                $events += "cursor_changed"
            }

            $skillsDiff = Get-ListDiff -Before @($prev.skills) -After @($cur.skills)
            if (($skillsDiff.added.Count -gt 0) -or ($skillsDiff.removed.Count -gt 0)) {
                $events += "skills_changed"
                $diff.skills = $skillsDiff
            }

            $gearDiff = Get-ListDiff -Before @($prev.gear) -After @($cur.gear)
            if (($gearDiff.added.Count -gt 0) -or ($gearDiff.removed.Count -gt 0)) {
                $events += "gear_changed"
                $diff.gear = $gearDiff
            }

            $bagDiff = Get-ListDiff -Before @($prev.bag) -After @($cur.bag)
            if (($bagDiff.added.Count -gt 0) -or ($bagDiff.removed.Count -gt 0)) {
                $events += "bag_changed"
                $diff.bag = $bagDiff
            }

            $prevResKey = "$($prev.resists.fire)|$($prev.resists.cold)|$($prev.resists.lightning)|$($prev.resists.chaos)"
            $curResKey = "$($cur.resists.fire)|$($cur.resists.cold)|$($cur.resists.lightning)|$($cur.resists.chaos)"
            if ($prevResKey -ne $curResKey) {
                $events += "resists_changed"
            }

            $prevSpiritKey = "$($prev.spiritReserved)/$($prev.spiritTotal)"
            $curSpiritKey = "$($cur.spiritReserved)/$($cur.spiritTotal)"
            if ($prevSpiritKey -ne $curSpiritKey) {
                $events += "spirit_changed"
            }

            if ($events.Count -gt 0) {
                Write-JsonlEvent @{
                    tsUtc = $nowUtc.ToString("o")
                    events = $events
                    area = $cur.area
                    areaId = $cur.areaId
                    mouseClient = $mouse
                    openUis = @($cur.openUis)
                    stashTab = $cur.stashTab
                    cursorItem = $cur.cursorItem
                    diff = $diff
                    stats = $statsObj
                }
                $prev = $cur
                $lastEmitUtc = $nowUtc
            } elseif (($nowUtc - $lastEmitUtc).TotalSeconds -ge 60) {
                Write-JsonlEvent @{
                    tsUtc = $nowUtc.ToString("o")
                    events = @("heartbeat")
                    area = $cur.area
                    areaId = $cur.areaId
                    mouseClient = $mouse
                    openUis = @($cur.openUis)
                    stashTab = $cur.stashTab
                    stats = $statsObj
                }
                $lastEmitUtc = $nowUtc
            }
        }
    } catch {
        Write-JsonlEvent @{
            tsUtc = (Get-Date).ToUniversalTime().ToString("o")
            events = @("poll_error")
            error = $_.Exception.Message
        }
    }

    Start-Sleep -Milliseconds $IntervalMs
}
