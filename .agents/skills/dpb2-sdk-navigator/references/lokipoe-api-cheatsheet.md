# `LokiPoe` & `DreamPoeBot.Loki.Game` API Cheatsheet

## 1. Root Entry Points (`DreamPoeBot.Loki.Game.LokiPoe`)

| Property / Method | Return Type | Purpose |
| :--- | :--- | :--- |
| `LokiPoe.IsInGame` | `bool` | `true` when in an active PoE2 game world instance (`InGameState`). |
| `LokiPoe.IsInLoginScreen` / `IsInCharacterSelectionScreen` | `bool` | Pre-game state checks. |
| `LokiPoe.Me` | `LocalPlayer` (`Player`) | The local player entity (`Health`, `MaxHealth`, `Mana`, `EnergyShield`, `Spirit`, `Position`, `Level`, `IsDead`, `Auras`, `Buffs`, `EquippedItems`). |
| `LokiPoe.CurrentWorldArea` | `DatWorldAreaWrapper` | Current zone metadata (`Name`, `Id`, `IsTown`, `IsHideoutArea`, `IsMap`, `MonsterLevel`, `HasWaypoint`). |
| `LokiPoe.LocalData` | `LocalData` | Instance-local data (`AreaHash`, `WorldArea`, `MapMods`, `ServerData`). |
| `LokiPoe.InstanceInfo` | `InstanceInfo` | Server instance telemetry (`League`, `MonsterLevel`, `MonstersRemaining`, `PartyStatus`, `Latency`, `Ritual`). |
| `LokiPoe.ObjectManager` | `ObjectManager` | Entity table access (`Objects`, `GetObjectsByType<T>()`, `GetObjectById(int)`, `GetObjectsByName(string)`). |
| `LokiPoe.InGameState` | `InGameState` | Root wrapper for all `191` in-game HUD and UI panels (`SkillBarHud`, `InventoryUi`, `StashUi`, `GuildStashUi`, `AtlasUi`, `CurrencyExchangeUi`, `WorldUi`, `ChatPanel`, etc.). |
| `LokiPoe.ProcessHookManager` | `ProcessHookManager` | Input session manager (`Enable()`, `Disable()`, `IsEnabled`). Required before sending skill/movement/mouse/key inputs. |
| `LokiPoe.Input` | `Input` | Low-level input state (`SimulateKeyEvent(...)`; for cleanup call `LokiPoe.ProcessHookManager.ClearAllKeyStates()`). |

---

## 2. Combat, Skills & Targeting (`SkillBarHud` & `ObjectManager`)

```csharp
// 1. Query nearby alive, targetable hostile monsters ordered by distance
var monsters = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
    .Where(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && m.Distance <= 50f)
    .OrderBy(m => m.Distance)
    .ToList();

// 2. Inspect SkillBar slots (1..13 in DPB2)
for (int slot = 1; slot <= 13; slot++)
{
    var skill = LokiPoe.InGameState.SkillBarHud.Slot(slot);
    if (skill != null && skill.IsOnSkillBar && skill.CanUse())
    {
        // Execute single cast at target position (requires ProcessHookManager.IsEnabled)
        var useResult = LokiPoe.InGameState.SkillBarHud.UseAt(slot, false, monsters[0].Position);
    }
}
```

---

## 3. Navigation & Pathfinding (`ExilePather` & `PlayerMoverManager`)

```csharp
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Game;

// 1. Check walkability & raycast in Recast/Detour navmesh
Vector2i myPos = LokiPoe.Me.Position;
bool canWalk = ExilePather.IsWalkable(myPos);
float distToPoint = ExilePather.PathDistance(myPos, targetPos);

// 2. Generate a polygon path using ExilePatherPolyPathCommand
var cmd = new ExilePatherPolyPathCommand(myPos, targetPos, 15f, false);
bool found = ExilePather.FindPath(ref cmd);
if (found && cmd.Points != null && cmd.Points.Count > 0)
{
    // 3. Move one step toward target using active PlayerMover
    PlayerMoverManager.Current.MoveTowards(targetPos);
}
```

---

## 4. Major PoE2-Specific UI Panels Under `LokiPoe.InGameState`

- **Inventories & Stashes**: `InventoryUi`, `StashUi`, `GuildStashUi`, `QuickFlaskHud`
- **PoE2 Crafting & Benches**: `ReforgeWindowUi`, `SalvageBenchUi`, `RecombinatorWindowUi`, `InstillingWindowUi`, `SocketableInventoryUi`
- **Trade & Economy**: `CurrencyExchangeUi` (Faustus Currency Exchange), `TradeUi`, `NPCBuyWindowUi`, `NPCSellWindowUi`, `RitualFavorsUi`
- **Endgame & League**: `AtlasUi`, `MapDeviceUi`, `UltimatumUi`, `SanctumUi`, `ExpeditionDealerUi`, `DeliriumEncounterUi`
- **Character & Progression**: `SkillsUi`, `PassiveTreeUi`, `WorldUi` (`Waypoint` travel), `CheckpointUi`
