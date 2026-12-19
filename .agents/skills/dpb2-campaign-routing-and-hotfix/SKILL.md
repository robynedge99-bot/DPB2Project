---
name: dpb2-campaign-routing-and-hotfix
description: >-
  Diagnose, patch, test, sync, and safely hot-reload DreamPoeBot2 (DPB2) PoE2 campaign routing issues
  (hub-and-spoke zones, dead-end side zones, post-boss multi-stage quest lifecycles like Act 6 Dream Cocoons,
  backward fast-exit guards, and sub-island door exits). Use when the bot wanders in a finished zone,
  exits a boss arena too early, bounces backward between zones, or fails to pick the right campaign target.
---

# DPB2 Campaign Routing Diagnosis, Patch & Safe Hotfix Workflow

Use this skill whenever the bot gets stuck in the wrong campaign zone, exits a Dream/side-zone before finishing post-boss prompts, loops on a sub-island door, or needs a surgical `Poe2CampaignSpeedrunRouter` / `Task.ZoneExplorer` hotfix during a live session.

## 1. One-Shot Read-Only Live Routing Diagnostic (`Invoke-McpEval.ps1`)
Run with PowerShell's call operator `&` (avoid `powershell -File` for multi-line C# strings):

```powershell
$code = @'
var me = LokiPoe.Me;
var area = LokiPoe.CurrentWorldArea;
var sb = new System.Text.StringBuilder();
sb.AppendLine($"Area: {area.Name} ({area.Id}) | Pos: {me.Position}");

sb.AppendLine("--- QUESTS (Current Act) ---");
foreach (var kv in LokiPoe.InGameState.GetCurrentQuestStates())
{
    var qid = kv.Key ?? "";
    if (qid.StartsWith($"A{area.Act}") || qid.Contains("Dream") || qid.Contains("Beast"))
        sb.AppendLine($"  {qid} ({kv.Value.Key?.Name}): StateId={kv.Value.Value?.Id} Text='{kv.Value.Value?.QuestStateText}'");
}

sb.AppendLine("--- TRANSITIONS ---");
foreach (var t in LokiPoe.ObjectManager.Objects.OfType<AreaTransition>())
    sb.AppendLine($"  '{t.Name}' id={t.Id} dest={t.Destination?.Id}/{t.Destination?.Name} type={t.TransitionType} pos={t.Position} dist={t.Distance:F0} tgt={t.IsTargetable}");

sb.AppendLine("--- MINIMAP ICONS ---");
foreach (var mi in LokiPoe.InstanceInfo.MinimapIcons)
    sb.AppendLine($"  Icon={mi.MinimapIcon?.Name} id={mi.ObjectId} pos={mi.LastSeenPosition} dist={me.Position.Distance(mi.LastSeenPosition):F0}");

var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ForbiddenRitesBot");
var rt = asm?.GetType("ForbiddenRitesSuite.Bot.Poe2CampaignSpeedrunRouter");
if (rt != null)
{
    var target = rt.GetMethod("GetCurrentSpeedrunTarget")?.Invoke(null, null);
    var targetId = target?.GetType().GetProperty("AreaId")?.GetValue(target);
    var bestWp = rt.GetMethod("GetBestUnlockedWaypointAreaId")?.Invoke(null, new[] { target });
    var isDeadEnd = rt.GetMethod("IsDeadEndSideZone")?.Invoke(null, new object[] { area.Id });
    var skipArgs = new object[] { area.Id, null, null };
    var shouldPortal = rt.GetMethod("ShouldPortalToTownForWaypointSkip")?.Invoke(null, skipArgs);
    sb.AppendLine($"Router: Target={targetId} | BestWp={bestWp} | IsDeadEnd={isDeadEnd} | ShouldPortal={shouldPortal} (outWp={skipArgs[2]})");
}
return sb.ToString();
'@
& ".\scripts\Invoke-McpEval.ps1" -Code $code
```

## 2. Hub-vs-Spoke & Post-Boss Quest Lifecycle Checklist
Before editing `Poe2CampaignSpeedrunRouter.cs`, `poe2_1_0_campaign_hooks.json`, or `Task.ZoneExplorer.cs`, verify all four invariants:
1. **Parallel Spokes vs. Linear Chain**: Never let `GetBestUnlockedWaypointAreaId` select a sibling dead-end spoke (e.g., `G6_2` Asala's Dream) as a stepping-stone toward another spoke (`G6_3` Doryani's Dream). Mark dead-end spokes in `IsDeadEndSideZone` while leaving hubs (`G6_1`) and forward-connecting zones (`G6_5`) unmarked.
2. **Fast-Exit to Lower-`StepIndex` Hub**: Ensure `ZoneExplorerTask.ShouldAllowBehindTargetFastExit` passes `isCompletedDeadEnd: true` when exiting a completed spoke back to its lower-`StepIndex` hub (`G6_1`).
3. **Authoritative Quest ID Over Text Fallback**: In `IsCompletedDeadEndSideZone`, whenever `LokiPoe.InGameState.GetCurrentQuestStates()` contains the zone's quest ID with a non-null `Value`, **immediately return `Value.Id == 0`**. Never fall through to quest-text matching — intermediate post-boss prompts (e.g., `StateId=2 'Open the Cocoon.'`) omit the NPC name while sibling quests still match `"Dream"`.
4. **Persistent Quest Title Keywords**: Include the persistent quest title (e.g., `"Saving the Sekhema"`, `"Saving the Thaumaturge"`, `"Saving the Chieftain"`) and `"Speak to <NPC>"` in `poe2_1_0_campaign_hooks.json` so `TryResolveAct5Or6HookTarget` stays pinned across every post-boss stage until completion.

## 3. Canonical Build, Dual-Test & Multi-Folder Sync Gate
1. **Compile & Auto-Sync Extensions** (`0 Warning(s), 0 Error(s)`):
   ```powershell
   powershell -ExecutionPolicy Bypass -File ".agents\skills\dpb2-extension-dev\scripts\Compile-Dpb2Extension.ps1" -SolutionRoot "ForbiddenRitesSuite"
   ```
   Confirms sync of `.dll`, `.cs`, and `.json` to `DPB2_Live\Plugins\*`, `extracted\DPB2_0.4.5.107\Plugins\*`, and `extracted\DPB2_0.4.5.104\Plugins\*`.
2. **Sync Extra Hook JSONs**: If `poe2_1_0_campaign_hooks.json` changed and `extracted\DPB2_0.4.5.106\Plugins\ForbiddenRitesBot\` exists, copy it there too.
3. **Run Both Test Suites** (note `EmpiricalTests` is `<OutputType>Exe</OutputType>`, NOT xUnit):
   ```powershell
   & "C:\Program Files\dotnet\dotnet.exe" test "tests\ForbiddenRitesSuite.Tests\ForbiddenRitesSuite.Tests.csproj" --no-restore
   & "C:\Program Files\dotnet\dotnet.exe" run --project "tests\EmpiricalTests\EmpiricalTests.csproj" --no-restore
   ```
4. Never copy `DreamPoeBot.dll`, `log4net.dll`, or `Newtonsoft.Json.dll` into `Plugins\ForbiddenRitesBot\`.

## 4. Safe Live Hot-Reload Gate
- **ONLY** call `Invoke-RestMethod -Method Post -Uri "http://localhost:5150/api/control/restart-dpb2"` when:
  - `BotRunning == true` (never interrupt the user while they manually stopped/paused the bot for quests/gear!), **AND**
  - NOT mid-boss fight and NOT mid-Endgame map.
- After reload, wait ~25s (using the `schedule` tool, not shell sleep loops), verify `http://127.0.0.1:5100/health` and the latest `DPB2_Live\Logs\DreamPoeBot*.txt`, and relaunch `scripts\Watch-Dpb2Session.ps1` (`IsDaemon: true`).
