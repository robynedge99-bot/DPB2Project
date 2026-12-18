---
trigger: model_decision
description: Endgame Atlas progression (PoE2 1.0 75-pt tree, 6 failable maps, DPB2 0.4.6.10 AtlasNode/ChoosePassive/ReturnToTown contracts), Delirium Mirror lifecycle & post-boss ending, Breach Hives (BrequelStabiliser/BrequelBlocker/BreachSkillObject), Omen (Class='Omen') looting, Endgame Hub /hideout exit, false boss icon filtering, and DPBMcpEval /health Endgame telemetry.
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

8. **PoE2 `1.0.0` Atlas & DPB2 `0.4.6.10` Contracts**:
   - **Canonical Hub Mapping**: `CaerTarth` (`MapUberBoss_Ritual`) = Ritual, `TheOriginTower` (`MapUberBoss_Divinity`) = Origin Tower (*Arbiter of Divinity*, NOT Ritual), `MonasteryOfKeepers` = Breach, `RuinsofKingsmarch` = Expedition, `WellOfSoul` = Abyss, `VaalRuins` = Temple/Incursion, and `The Withered Willow` (`MapUberBoss_Delirium` / `TheWitheredWillow`) = canonical Delirium hub (`"The Withered Hollow"` strictly as a defensive area-name alias only). Include `VaalRuins` and `"The Reliquary Vault"` (`MapVoidReliquary`) in Endgame hub/exempt checks and exclude them from `FindActiveUncompletedMapPortal`.
   - **75-Point Core Tree & `AlreadySelected`**: Core Atlas Passive Tree is capped at **75 points** (Cardinal Devices removed; `Runes of Aldur` retired; Masters Doryani/Hilda/Jado allow **4 active passives** simultaneously). `Task.AutoAllocatePassives.cs` must sync `UpdateCoreAtlasPointsAllocated(...)` from `AtlasSkillsUi` and treat `ChoosePassiveError.AlreadySelected` (new in `0.4.6.10` `SkillsUi.ChoosePassive`) and `AllMasteryAlreadyAssigned` as already-satisfied (`continue`, never `break`).
   - **Failable Maps & `0.4.6.10` AtlasNode Gates (Dual-SDK Reflection)**: Defer the 6 `1.0.0` failable-on-first-death maps (*The Jade Isles*, *Sacred Reservoir*, *Derelict Mansion*, *Sealed Vault*, *The Patriarch Halls*, *The Matriarch Halls*) while `DeathTierStepDownMapsRemaining > 0`. Query `AtlasNode.IsAccessRequirementMet` (`false` => skip), `AtlasNode.MinWaystoneExplicitModsRequired` (e.g., `>= 4` for Corrupted Nexus), `AtlasUi.OpenNodeInventoryResult.LegendUnavailable` (string check => immediately `MarkNodeFailed` and rotate), and `LokiPoe.InGameState.IsReturnToTownButtonShowing` / `ReturnToTown()` via reflection (`0.4.5.104` safe).
   - **Stash `Relics` Affinity & `CoreAtlasPointsAllocated`**: Parse `StashTabAffinitiesEnum.Relics` via `Enum.TryParse` (safe on `0.4.5.104`), and expose `CoreAtlasPointsAllocated` + `IsReturnToTownButtonShowing` in `DPBMcpEval` `/health`.
   - **DPB2 `0.4.6.15` `AtlasMapDeviceUi.Traverse()` Portal Verification**: `Traverse()` returning `None` confirms the click input only — never assume a portal opened or fall back to a pre-existing map portal (`FindActiveUncompletedMapPortal`). Snapshot pre-traverse portal IDs, require a strictly **new** portal ID (`IsNewPostTraversePortal`), and only reset `_traverseAttemptsOnActiveNode = 0` once that new portal spawns.

9. **`MapDeviceTask`, `WorldUi` Endgame Tab & `Precursor Relay` Contracts**:
   - **Endgame `MapDeviceTask` & Waystone/Strongbox Rules**: Use `AtlasUi.OpenNodeInventory(AtlasProgressionService.SelectNextAtlasNode(AtlasUi.UsableAtlasNodes))` to open `AtlasMapDeviceUi`; ensure `InventoryUi` is open (`Keys.I` in the same `Run()` pass) and the Waystone is **identified** (`waystone.IsIdentified` via `Scroll of Wisdom`) before `FastMove` + `AtlasMapDeviceUi.Traverse()`; never vendor `Class == "Map"` / `Waystone` items; and reserve `1` stack each of `Scroll of Wisdom`, `Orb of Transmutation`, `Orb of Augmentation`, `Regal Orb`, and `Orb of Alchemy` in inventory for Strongbox upgrading (`Chest.UpgradeOptions` / `Chest.UpgradeChest`).
   - **`WorldUi.SwitchToActMouse(6)` & Panel-Clear Guard (`P1_Town -> G_Endgame_Town`)**: Before interacting with a Waypoint to open `WorldUi` + `AtlasUi`, close obscuring right-side panels (`InventoryUi`, `SkillGemPanelUi`, `StashUi`, `NpcDialogUi`) so they do not cover `bPutPC3UcF8` (`EndGameRightWaypointType`). Because `WorldUi.SwitchToActMouse(6)` can return `None` without clicking the `endgame` tab when `WorldPanel2.tf2tPdQWwDX` is null, fall back to a direct 2D mouse click on the `"endgame"` tab in `WorldPanel2.BohtPyXwJdi`.
   - **Endgame `Precursor Relay` (`AtlasPointDoodad`) & Map Completion**: Do not gate Endgame map completion on a `90%` white-mob `clearCeiling` (rely on `NativeComplete` / `MonstersRemaining == 0` / Boss defeat). Before portaling out, scan `250f` for unactivated `Precursor Relay` (`AtlasPointDoodad`) objects (`IsStateMachineActivated` checking `active == 0 || active >= 2`) so Atlas Passive points are never missed.
   - **Precursor Relay Dual-Object & Stale-Blacklist Guard**: PoE2 boss arenas spawn twin `AtlasPointDoodad` entities at the same coordinate (one `IsTargetable=false, active=2`, one `IsTargetable=true, active=1`). Never suppress an unactivated `IsTargetable && active == 1` Relay via `MapSessionStateStore` / `_blacklistedIds` or sibling-cluster heuristics; verify `LokiPoe.InGameState.CurrentTarget?.Id` across `InteractCenterWorld` Z-offsets and `12f` cardinal angle-steps, and only confirm completion when the target object itself transitions to `active >= 2` or `!IsTargetable`.
