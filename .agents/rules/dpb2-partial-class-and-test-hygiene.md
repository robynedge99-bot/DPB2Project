---
trigger: model_decision
description: Partial-class monolith layout, ReadPartialSources test discipline, zero personal-path/binary hygiene in tracked tests/ & DPBMcpEval/, MarketApp/Supervisor security & quota invariants, and BuildProfiles CombatStyle non-regression rules.
---

# DPB2 Partial-Class Layout, Security & Test Hygiene

Apply these rules when refactoring or editing `ForbiddenRitesRoutine`, `Task.ZoneExplorer`, `Task.TownVendorAndStash`, `Task.TownQuest`, `ForbiddenRitesMarketApp`, `Dpb2Supervisor`, `DPBMcpEval`, `BuildProfiles`, or test suites.

1. **Partial-Class Placement & Source-Grep Hygiene**:
   - Keep all sibling `partial class` files and `SharedTaskHelpers.cs` directly inside their project root directories (`ForbiddenRitesSuite/ForbiddenRitesRoutine/` and `ForbiddenRitesSuite/ForbiddenRitesBot/`) so MSBuild and `Compile-Dpb2Extension.ps1` compile and deploy them automatically:
     - `ForbiddenRitesRoutine`: `.cs`, `.BossAndMechanics.cs`, `.GenericRotation.cs`, `.HazardsAndPositioning.cs`, `.SkillsAndUi.cs`
     - `Task.ZoneExplorer`: `.cs`, `.CheckpointsAndLandmarks.cs`, `.GridAndFrontier.cs`, `.TransitionsAndCampaign.cs`
     - `Task.TownVendorAndStash`: `.cs`, `.EndgameSupplies.cs`, `.GemTab.cs`, `.TriageAndUiGuards.cs`
     - `Task.TownQuest`: `.cs`, `.Helpers.cs`
   - In unit/empirical tests inspecting source text, **never** call single-file `File.ReadAllText` on a split class — always call `SuiteTestHelpers.ReadPartialSources(dir, baseName)` or `EmpiricalTests.Program.ReadPartialSources(dir, baseName)`.

2. **Zero Personal Paths or Binaries in Git-Tracked `tests/` & `DPBMcpEval/`**:
   - Never hardcode `C:\Users\<user>\...` paths in C# or `.csproj` files. Use `ResolveWorkspaceRoot()` / `SuiteTestHelpers.ResolveRepoRoot()` in C# and `$(DpbDirectory)` in `.csproj` files.
   - Keep `*.baml` ignored in `.gitignore` alongside `*.dll`, `*.exe`, and `*.pdb` so `DPBMcpEval/McpEvalGui.baml` stays untracked.

3. **MarketApp & Supervisor Security / Quota Invariants**:
   - Keep `SupervisorConfig.AutoLaunchMarketApp = false` by default to preserve GGG `/api/trade2` 3-hour search quota.
   - Keep `MarketBuyOrder.PoeSessId` marked `[JsonIgnore]` and pass it exclusively via the `X-Poe-SessId` HTTP header (never persisted to disk or returned from `GET /api/orders`).
   - Refuse queuing `[CRAFT]` / Reforge / Rune Extraction opportunities from `FlipScannerService` to Faustus Currency Exchange.
   - Enforce loopback `Origin` checks (`403 Forbidden` on non-loopback) on mutating `Dpb2Supervisor` (`:5150`) and `DPBMcpEval` (`:5100`) endpoints.
   - Use per-policy `SemaphoreSlim` gates + bootstrap hit timestamps in `Trade2RateLimiter` and serialize `PobReduxMcpClient` `"marketapp_sim"` checkpoint calls via `_simLock`.

4. **`BuildProfiles` `CombatStyle` Non-Regression**:
   - All 8 `BuildProfiles/*.json` files must specify non-empty `Class`, `Ascendancy`, and `CombatStyle`.
   - Keep the 4 Witch/Sorceress profiles (`Witch_ED_Contagion_Lich_1_0`, `Witch_ED_Contagion_Lich`, `Witch_Minion_Varashta`, `Sorceress_Spark_CoC_Stormweaver`) set to `"CombatStyle": "Caster"` unless `ChallengerGameplayProbesTests` and `GenericBuildRotationPlan` are updated in lockstep.
