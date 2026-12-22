# AI Onboarding & Agent Setup Guide (`DPB2Project`)

This repository is designed to be **AI-native**: whether you use **Antigravity**, **Cursor**, **Claude Code**, **GitHub Copilot**, or **ChatGPT**, your AI assistant can ingest this repository to configure your machine, explain any subsystem, generate new `BuildProfiles`, or write new DreamPoeBot2 (DPB2) tasks, routines, and plugins safely.

---

## 1. Quick-Start Files for Your AI

Point your AI assistant to these files first:

| File / Folder | Purpose |
| :--- | :--- |
| [`llms.txt`](llms.txt) | Compact machine-readable map of every project, entrypoint, script, and skill in the repo. |
| [`AGENTS.md`](AGENTS.md) | Mandatory PoE2 & DPB2 C# engineering rules (coroutine yielding, input hook guards, `FitsEquipRequirements`, `Stopwatch` timing, `ExilePather.Reload`). |
| [`.agents/rules/`](.agents/rules/) | Conditional guardrails for campaign questing, stash/market, skill gemcutting, crafting, and live session monitoring. |
| [`.agents/skills/`](.agents/skills/) | Specialized AI skills (extension building, SDK navigation, `@poe` in-game operator, crafting, Trade2 flipping, PoB Redux, Trial of the Sekhemas, patch diffing). |
| [`knowledgebase/README.md`](knowledgebase/README.md) | Full DPB2 SDK reference, PoE2 UI/BAML inventories, boss/campaign guides, and memory offset notes. |

---

## 2. Copy-Paste Setup Prompt (For Any AI Assistant)

After cloning `DPB2Project`, open the folder in your AI coding assistant and paste this prompt:

```text
Read llms.txt, README.md, and AGENTS.md to understand this DPB2Project repository.
I want to set this up on my Windows PC for Path of Exile 2 + DreamPoeBot2.

Please walk me through setup step by step:
1. Ask me for my local PathOfExile.exe path, my DreamPoeBot2 directory, and which PoE2 league/build I am playing.
2. Update Dpb2Supervisor/Dpb2Supervisor.App/appsettings.json (from appsettings.example.json) and verify ForbiddenRitesSuite/Directory.Build.props points to my DreamPoeBot.dll.
3. Build ForbiddenRitesSuite (dotnet build ForbiddenRitesSuite\ForbiddenRitesSuite.sln -c Release) and Dpb2Supervisor (dotnet test Dpb2Supervisor\Dpb2Supervisor.Tests\Dpb2Supervisor.Tests.csproj -c Release).
4. Show me how to select or customize a BuildProfile in BuildProfiles/ for my character, and how to deploy the compiled plugins into my DPB2 Plugins\ folder.
```

---

## 3. Common AI Workflows You Can Ask For

- **Create a New Build Profile**:
  > *"Read `BuildProfiles/Witch_Minion_Varashta.json` and `.agents/skills/poe2-pob-redux/SKILL.md`. Help me create a new stage-aware `BuildProfile` JSON for my `<Ascendancy> <MainSkill>` build."*
- **Add or Modify a Bot Task / Combat Skill**:
  > *"Read `AGENTS.md`, `ForbiddenRitesSuite/ForbiddenRitesBot/ForbiddenRitesBot.cs`, and `.agents/skills/dpb2-extension-dev/SKILL.md`. Help me add a new `ITask` or customize `ForbiddenRitesRoutine`."*
- **Update for a New PoE2 / DPB2 Patch**:
  > *"Read `.agents/skills/dpb2-patch-differ/SKILL.md` and `knowledgebase/dpb2-0.4.5.103-whats-new-and-ecosystem.md`. Help me diff my new `DreamPoeBot.dll` and check if any APIs changed in `ForbiddenRitesSuite`."*
- **Create a Minimal Custom Plugin**:
  > *"Read `dpb2-academy-starter/README.md` and `AGENTS.md`. Scaffold a new DPB2 `IPlugin` using `ITickEvents` and `JsonSettings`."*
- **Direct In-Game Operator (`@poe`)**:
  > *"Read `.agents/rules/poe-operator.md` and `.agents/skills/poe-in-game-operator/SKILL.md`. Stop-first safety check via `DPBMcpEval`, then inspect stash/inventory or withdraw/deposit exact item counts via `scripts/Invoke-McpTool.ps1`."*
- **Diagnose a Live Bot Stall or Crash (`Incidents & Antigravity Reports`)**:
  > Paste the `.md` report from `ReportsDir` (or `GET http://localhost:5150/api/incidents/{id}/prompt`) directly into your AI assistant — it already includes the area, coordinates, open UIs, cursor item, and recent log lines so your AI can pinpoint and fix the bug.

---

## 4. Safety Rules When Using AI with DPB2

- **Never commit** your `DPB2_Live/`, `Logs/`, `Settings/`, `POESESSID`, or personal `appsettings.json` back to a public fork.
- **Always review** generated C# code against `AGENTS.md` (especially: no `Thread.Sleep` or `Task.Run` inside bot loops; always check `LokiPoe.IsInGame && LokiPoe.Me != null && LokiPoe.ProcessHookManager.IsEnabled` before issuing inputs).
