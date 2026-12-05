# ForbiddenRitesSuite — Endgame & Waystones Bot Implementation Plan

> **Agreed Architecture** (from `/grill-me` design session):
> 1. **Progression**: Hybrid Progression (Boss-rush Precursor Fortress → pause at **T11 / iLvl 75** to gear & ascend → push **T15+**).
> 2. **Waystone Crafting & Sustain**: Tier-Scaled Crafting (`Transmute/Augment` T1–T10; `Alch/Regal+Exalt` T11+), Lethal Mod Blacklist, **Doryani** T6/T11/T14 backup purchases, and **Hilda's** 25% Powerful Boss passive.
> 3. **Tablets & Map Device**: Progression-Aware Slotting (Overseer early for +1 Boss tier; avoid league Tablets during that league's questline; full 3–4 slot juicing at T11+ farming).
> 4. **In-Map Mechanics & Pinnacles**: Opportunistic + Safe (always Strongboxes, Essences, Shrines, Runes of Aldur; Abyss/Breach/Expedition/Ritual/Delirium when in-path or during quest/T11+ farm; skip Pinnacle bosses unless geared/flagged).

---

## 1. New Tasks & Services to Add to `ForbiddenRitesSuite`

| Component | Responsibility | Key DPB2 SDK APIs |
|---|---|---|
| `AtlasProgressionService` | Tracks current phase (`FortressRush`, `T11Gearing`, `T15Push`, `FullFarm`), selects next `AtlasNode` (shortest path to Gateways/Enigma/Halls/Towers), and manages `AtlasSkillsUi` auto-allocation. | `AtlasUi`, `AtlasNode.CanBeUsed`, `AtlasUi.MoveToNode(node, 20)`, `AtlasSkillsUi` |
| `WaystoneManager` | Evaluates Waystones in stash/inventory, applies Tier-Scaled Crafting, filters lethal mods (No Regen, Reflect, Temp Chains, etc.), enforces stock caps (`3` for low tiers), and buys T6/T11/T14 backups from Doryani. | `Item.Stats`, `InventoryControl`, `NpcDialogUi` |
| `TabletManager` | Manages the 8 Tablet types (`Irradiated`, `Breach`, `Delirium`, `Expedition`, `Ritual`, `Overseer`, `Abyss`, `Temple`), enforces `40`-per-type stash cap, and selects progression-aware Tablets for the 3+1 Map Device slots. | `StashUi.FragmentTab.Tablets`, `AtlasMapDeviceUi` |
| `MapDeviceTask` | Opens `AtlasUi` / `AtlasMapDeviceUi` in Hideout (or Ziggurat for first map), slots chosen Waystone + Tablets, and calls `AtlasMapDeviceUi.Traverse()`. | `AtlasMapDeviceUi.Waystone_InventoryControl`, `AtlasMapDeviceUi.Traverse()` |
| `EndgameMapTask` | In-map execution: boss-rush pathing during `FortressRush`, opportunistic Strongbox/Essence/Shrine/Runes of Aldur handling, `MechanicTracker` post-combat return, and portal/death recovery. | `ExilePather`, `LokiPoe.ObjectManager`, `LokiPoe.LocalData.AreaHash` |

---

## 2. Execution Flow (State Machine)

1. **Hideout / Town Prep**:
   - `WaystoneManager`: Ensure 1+ crafted, non-blacklisted Waystone for target tier; buy Doryani backups at T6/T11/T14.
   - `TabletManager`: Select 0–4 Tablets based on current phase & City-biome 4th slot availability.
   - `MapDeviceTask`: `AtlasUi.MoveToNode(targetNode, 20)` → insert Waystone + Tablets → `AtlasMapDeviceUi.Traverse()`.
2. **In-Map Loop (`EndgameMapTask`)**:
   - Call `ExilePather.Reload(true)` on `AreaHash` change.
   - **Boss-Rush Mode** (`FortressRush`): Path toward Map Boss / Precursor Relay; engage Strongboxes, Essences, Shrines, and Runes of Aldur along the path.
   - **Farm Mode** (`T11Gearing` / `FullFarm`): Clear `MechanicTracker` POIs (Abyss/Breach/Expedition/Ritual/Delirium) and loot all high-priority `WorldItem`s.
   - **Exit**: Upon Map Boss kill (map completion), portal to Hideout and repeat.

---

## 3. Safety & Verification Checklist

- [ ] **No `Thread.Sleep` / `Task.Run`** in any task; use `await Coroutine.Yield()` / `Coroutine.Sleep(...)`.
- [ ] **In-Game & Hook Guards** before all `LokiPoe.Me` / input calls.
- [ ] **Resistance Penalty Floor**: Validate 75% elemental resist cap against `-60%` endgame Area-Level penalty.
- [ ] **Build & Deploy**: Compile with `Compile-Dpb2Extension.ps1 -SolutionRoot "ForbiddenRitesSuite"` targeting `extracted/DPB2_0.4.5.104`.
