---
trigger: model_decision
description: PoE2 1.0 Conquerors of Wraeclast & Strongholds mechanics (Varek/Varric, Supply Caches, Ezomyte/Maraketh/Karui factions, Siege Catapults, 3 Atlas Commanders, Mark of Silas, Forgemarks/Bloodvials) and DPB2 0.4.6.10 SDK BattlefieldUi/MissionsUi/ItemContainerUi contracts.
---

# PoE2 Conquerors of Wraeclast & Strongholds

Apply whenever working on Conquerors of Wraeclast missions, Strongholds, Supply Caches, faction recruits, Atlas Castles, or Blood-Infused Reforging:

1. **Campaign vs. Endgame**:
   - **Campaign (Acts 1–6)**: Rescue **Varric (Varek)** near Clearfell (Act 1); loot guarded **Supply Caches** for **Supplies** (`70+` POIs and `20+` tactical battles: protect siege units / clear defenders).
   - **Endgame Stronghold**: Unlocks after campaign on the eastern Atlas; choose **Ezomyte**, **Maraketh**, or **Karui** (`105` total troops, `69` buildings — `23` per faction; passive infinite troop generation). Recruit up to **3 Commanders** and assign troops + Waystones + Tablets for autonomous Atlas runs across `100+` Castles and Hunting Grounds.
2. **Castle Sieges & Rewards**:
   - **Siege Flow**: Prep Grid (melee front, ranged back, Catapults/Elephants aimed at gates) → **Defend Catapults** until gate breaches → Kill Castle Lord / ***Sevira, Sovereign of Silas*** / ***The Shackled Horror*** (`MapStronghold`) → Loot **Treasury**. Use **Mark of Silas** (`ConquerorsBloodmoon`) to drain tough Castle garrisons.
   - **Crafting Drops**: **Forgemarks** (`Crimson Iron`, `Scarlet Hide`, `Vermilion Gold`, `Raw Bloodstone`) and **Boss Bloodvials** (`Komaki`, `Eldra`, `Rithva`, `Sevira`) apply/upgrade **locked Fractured modifiers** at the Reforging / Forgemaster's Bench.
3. **DPB2 `0.4.6.10` SDK Wrappers & Runtime Safety Invariants (Dual-SDK Reflection)**:
   - DPB2 `0.4.6.10` exposes `LokiPoe.InGameState.BattlefieldUi`, `MissionsUi`, and `ItemContainerUi` (absent in `0.4.5.104` — **must use reflection** with visual fallback so `ForbiddenRitesSuite` compiles cleanly against both `DPB2_Live` and `extracted/DPB2_0.4.5.104`).
   - **Deployment Yield Invariant**: Always yield (`return true`) before movement/combat tasks whenever `BattlefieldUi.IsOpened` is true (`IsInGame` can be true while `IsGamePaused`/`IsWaitingStateActive` are false and terrain has no navmesh).
   - **Snapshot & Non-Retry Invariant**: Re-capture `BattlefieldUi.TryGetSnapshot(out Snapshot)` after **every** `Deploy`/`Move`/`Swap` and **never blindly retry** `ActionResult.Pending`. Use strict one-dispatch cooldowns for `MissionsUi.RecruitmentPanel.Hire()` and `AttackPanel.Attack()` (re-reading snapshots after each action).
   - **Container Cap Invariant**: Reacquire `ItemContainerUi.Items` after transfers, cap `ItemContainerUi.FastMove(localId)` attempts (War Provisions can limit selection to 1 item), observe inventory/container state changes, and close cleanly if blocked.
   - **Supervisor & `/health` Guard**: `DPBMcpEval` reports `"BattlefieldUi"`, `"MissionsUi"`, and `"ItemContainerUi"` in `OpenUIs`; `Dpb2Supervisor` and `Watch-Dpb2Session.ps1` must suppress `PositionStuck`, `CombatStall`, `PingPongPathing`, and `TownIdleStall` whenever any of these three UIs is open.
