---
trigger: model_decision
description: Endgame Atlas progression, Delirium Mirror lifecycle & post-boss ending, Breach Hives (BrequelStabiliser/BrequelBlocker/BreachSkillObject), Omen (Class='Omen') looting, Endgame Hub /hideout exit, false boss icon filtering, and DPBMcpEval /health Endgame telemetry.
---

# DPB2 Endgame Atlas, Delirium & Omen Contracts

Apply these rules when modifying `AtlasProgressionService.cs`, `EndgameMapTask.cs`, `MapDeviceTask.cs`, `Task.EndgameHubUnlock.cs`, `Task.ZoneExplorer.cs`, `Task.LootAndInteract.cs`, `Service.Poe2RadarLandmarkScanner.cs`, or monitoring Endgame runs:

1. **Delirium Mirror Lifecycle & `DeliriumUi.IsDeliriumActive` Trap**:
   - **Never** rely on `IngameUi.DeliriumUi.IsDeliriumActive` alone (it remains permanently `true` in `IngameUi`). Gate `IsTimedDeliriumMirrorSprintActive()` on real encounter state + `EncounterDisplayUi.DeliriumEncounterUi.IsOpened`, and keep `RefreshDeliriumScorecardState()` synced to a `45000ms` warmup/recovery window.
   - During `deliriumFogSprint`, whitelist progression levers (`DoorLever`, `WaterLevelLever`, `PrisonLever`, `CryptSecretDoorSwitch`), defer non-essential POIs (`shrineMaxDist = 0f`), restrict Fracturing Mirrors to on-path `<= 18f`/forward, and prioritize `BossLeaguePrecursorBeacon` / `deliriumSprint` over `_activeMinimapPoiPos` in `GetCheckpointFastTravelTarget()`.
   - After killing the Map Boss under timed Delirium, run `TryFinishAndVerifyDeliriumAsync()` (`TryClickDeliriumEndButton()` via `DeliriumEndButton` with `Keys.F8` fallback) and hold POI sweep (`ShouldHoldExitForDeliriumRetry()`) until Delirium actually ends and drops rewards.

2. **`Omen` Item Class Looting (`Item.Class == "Omen"`)**:
   - PoE2 Omens have `Item.Class == "Omen"` (e.g., `Omen of Sinistral Necromancy`), **not** `"Currency"` or `"StackableCurrency"`.
   - Always include `"Omen"` in `IsLongDetourSpeedrunDrop`, `IsAlwaysLootableEvenWhenLabelHidden`, and `ShouldPickUpItem` in `Task.LootAndInteract.cs`.

3. **Endgame Atlas Quests, League Hubs & Tower Relays**:
   - Separate `tier1QuestNodes` (`Western/Eastern Enigma Chamber`, `Corrupted Nexus`, `Sealed Vault`, `Caldera`, `Hilda`) from `tier1SkillPtNodes` (`ExtraAtlasPassiveGranted > 0`), with Outward Fog-Frontier fallback.
   - Check `IsTargetEndgameHubArea` **before** `area.IsMap`, exclude Endgame League Hub portals from `FindActiveUncompletedMapPortal`, and fall back to `/hideout` chat command if `WorldUi.GoToHideout(false)` fails with `NoHideoutTooltip`.
   - Verify `IsCompleted == true` with 1 attempt/coord in `TryActivateTowerRelaysAsync()`, and keep `LootAndInteractTask.HasNearbyLootableWorldItem(90f)` guarding boss-loot portals.

4. **False Boss Minimap Icons & Sleeping POI Metadata**:
   - Exclude `BossCheckpoint`, `Arena`, and `Door` in `IsValidLiveBossMinimapIcon()`, dismiss false `MapBossArena` arrivals, and keep `VaalStatueBossWallLasers`, `BossWall`, `BossArena`, and `BossDoor` in `SleepingPoiMetadataPatterns`.

5. **Endgame `/health` & `[PoiScorecard]` Telemetry**:
   - `http://127.0.0.1:5100/health` exposes `MonstersRemaining`, `DeliriumActive`, `DeliriumBossRushActive`, `MapPoiSummary`, `AtlasPhase`, `TargetTierRange`, `CurrentAtlasGoal`, and `ActiveEndgameQuests`.
   - Never call `POST http://localhost:5150/api/control/restart-dpb2` inside an active map; wait until `AreaName` is `Shoreline Hideout`.

6. **Breach Hives (`BrequelStabiliser`, `BrequelBlocker`, `BreachSkillObject`)**:
   - **Targetable vs. Walk-Through Breaches**: `BrequelStabiliser` (`o.IsBreach == true`, `IsTargetable == true`) uses StateMachine `interaction_state` / `encounter_state` and must be clicked via `Coroutines.InteractWith` (calling `NotifyBreachActivated` on activation). Restrict walk-through (`<= 5f`) Breach logic to `!o.IsTargetable`, and include `interaction_state` / `encounter_state` in `IsStateMachineActivated`.
   - **Barrier / Navmesh Direct Fallback**: When `ExilePather.FindPath` fails near `BrequelBlocker` walls, pass `"force_direct"` (`forceDirectWhenClose`) on Breach/Brequel POIs (`<= 260f`) and post-Breach `WorldItem`s within `220f` of `_lastActivatedBreachPos`, using `permanentZoneBlacklist: false` (45s cooldown) so Breach objectives and loot-explosion drops (e.g., `Breach Tablet`) are never permanently blacklisted.
   - **Wave Buttons & Loot Explosion Hold**: During `Defend Ailith` waves (`BreachEncounterUi.IsOpened`), call `BreachSkillObject.Activate()` (rate-limited) whenever `ready >= 1` and `activated == 0`. Include `HasActiveBreachEncounter` in `EndgameMapTask` `hasPendingRareOrMechanic`, and hold `waitingForSpawnSettle` (`6000ms`) at `_lastActivatedBreachPos` for the post-stabilize loot explosion.

7. **Post-Boss Delirium & Loot Hold Guard (`IsActualMapBoss`)**:
   - In `EndgameMapTask.cs`, gate `anyDormantBossAlive` with `(!_sawActualMapBossInMap || IsActualMapBoss(m))` so lingering Rogue Exiles or Delirium `Rarity.Unique` hostiles never block `TryFinishAndVerifyDeliriumAsync()` or the `4.8s` boss-loot settle hold after the Map Boss dies.
