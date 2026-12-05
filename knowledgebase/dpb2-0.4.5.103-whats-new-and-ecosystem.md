# DPB2 `0.4.5.103` What's New (`0.4.5.94 -> 0.4.5.103` Diff), FAQ & Ecosystem Directory

> **Reference Snapshot**: `DPB2 0.4.5.103` (Reviewed `2026-10-30` on `https://dreampoebot.com/developers?product=dpb2`) compared against local binary baseline `extracted/DPB2_0.4.5.94/DreamPoeBot.dll`.

---

## 1. SDK Delta: `DPB2 0.4.5.94` -> `DPB2 0.4.5.103`

Across all **`1,052` developer-facing types** in `DPB2 0.4.5.103`:
- **`1,045` types** are already present in `extracted/DPB2_0.4.5.94/DreamPoeBot.dll`.
- **`7` new types** (and their corresponding consumer methods/properties on `StashUi`, `GuildStashUi`, `ExilePather`, and `EntityComponentInformation`) were introduced between `0.4.5.94` and `0.4.5.103`:

| # | New Type (`0.4.5.103`) | Namespace | Kind | Members | Purpose |
| :-: | :--- | :--- | :--- | ---: | :--- |
| 1 | [`LokiPoe.InGameState.StashUi.RelicTab`](https://dreampoebot.com/developers/api/dpb2/lokipoe-ingamestate-stashui-relictab-d21c09a58d26) | `DreamPoeBot.Loki.Game` | `static class` | `7` | Personal Relic Tab categories, pages, and currently visible `InventoryControlWrapper`. |
| 2 | [`LokiPoe.InGameState.GuildStashUi.RelicTab`](https://dreampoebot.com/developers/api/dpb2/lokipoe-ingamestate-guildstashui-relictab-1b1724832b17) | `DreamPoeBot.Loki.Game` | `static class` | `7` | Guild Relic Tab categories, pages, and currently visible guild `InventoryControlWrapper`. |
| 3 | [`RelicStashCategoryInfo`](https://dreampoebot.com/developers/api/dpb2/relicstashcategoryinfo-9eb8ec1d3308) | `DreamPoeBot.Loki.Game` | `class` | `4` | Read-only snapshot of a Relic Tab category name (`RelicStashTabSubGroup.dat`), selection state, and icon item counter across all pages. |
| 4 | [`RelicStashCategory`](https://dreampoebot.com/developers/api/dpb2/relicstashcategory-c01b9ea7a957) | `DreamPoeBot.Loki.Game` | `enum` | `10` values | Non-localized `.dat` identifiers for Relic Tab categories (`Locker`, `UrnRelic`, `AmphoraRelic`, `VaseRelic`, `SealRelic`, `CofferRelic`, `TapestryRelic`, `IncenseRelic`, `UniqueRelics`, `Unknown`). |
| 5 | [`UltimatumKey`](https://dreampoebot.com/developers/api/dpb2/ultimatumkey-cf3290f459fe) | `DreamPoeBot.Loki.Components` | `class` (`Component`) | `4` | Reads Inscribed Ultimatum trial data (`AreaLevel`, `NumberOfTrials`, `TrialHint`) directly from entity components without opening the UI tooltip. |
| 6 | [`UltimatumTrialHint`](https://dreampoebot.com/developers/api/dpb2/ultimatumtrialhint-9c2fd8d3bfae) | `DreamPoeBot.Loki.Game.GameData` | `enum` | `4` values | Final 10th-trial boss fate hint on an Inscribed Ultimatum (`None = 0`, `Victorious = 1`, `Cowardly = 2`, `Deadly = 3`). |
| 7 | [`NavDataOperation`](https://dreampoebot.com/developers/api/dpb2/navdataoperation-337d29dff7b2) | `DreamPoeBot.Loki.Bot.Pathfinding` | `enum` | `3` values | Controls how caller-supplied packed navigation values modify current terrain clearance (`Add = 0`, `Subtract = 1`, `Replace = 2`). |

---

### 1.1 Personal & Guild Relic Stash Tab API (`StashUi.RelicTab` & `GuildStashUi.RelicTab`)

```csharp
// Namespace: DreamPoeBot.Loki.Game
public enum RelicStashCategory
{
    Unknown = -1,
    Locker = 0,        // Shared Relic Locker inventory (page 0 only)
    UrnRelic = 1,
    AmphoraRelic = 2,
    VaseRelic = 3,
    SealRelic = 4,
    CofferRelic = 5,
    TapestryRelic = 6,
    IncenseRelic = 7,
    UniqueRelics = 8
}

public class RelicStashCategoryInfo
{
    public RelicStashCategory Category { get; } // Stable identity for SelectCategory
    public bool IsSelected { get; }             // Whether selected when snapshot was taken
    public int? ItemCount { get; }              // Total relics displayed on category icon across all pages (null = unavailable, NOT zero)
    public string Name { get; }                 // Category name from RelicStashTabSubGroup.dat
}

// Identical signatures on both LokiPoe.InGameState.StashUi.RelicTab and LokiPoe.InGameState.GuildStashUi.RelicTab:
public static class RelicTab
{
    public static IReadOnlyList<RelicStashCategoryInfo> Categories { get; }
    public static InventoryControlWrapper InventoryControl { get; } // Reacquire after changing tab, category, page, or area
    public static int PageCount { get; }
    public static RelicStashCategory SelectedCategory { get; }
    public static int SelectedPage { get; }                         // Zero-based page index, or -1 if unavailable
    public static bool SelectCategory(RelicStashCategory category); // Sends at most 1 randomized click; requires caller-enabled hooks
    public static bool SelectPage(int index);                       // Sends at most 1 randomized click; requires caller-enabled hooks
}
```

### 1.2 Inscribed Ultimatum Component (`UltimatumKey` & `UltimatumTrialHint`)

Accessed via `item.Components.UltimatumKeyComponent` (`EntityComponentInformation.UltimatumKeyComponent`) without needing to hover or open the item tooltip:

```csharp
// Namespace: DreamPoeBot.Loki.Game.GameData
public enum UltimatumTrialHint
{
    None = 0,       // Does not offer a 10th trial
    Victorious = 1, // Final trial identified as Victorious
    Cowardly = 2,   // Final trial identified as Cowardly
    Deadly = 3      // Final trial identified as Deadly
}

// Namespace: DreamPoeBot.Loki.Components
public class UltimatumKey : Component
{
    public int AreaLevel { get; }              // Effective area level including level cap
    public int NumberOfTrials { get; }         // Resolved from UltimatumTrialLength.dat64
    public UltimatumTrialHint TrialHint { get; } // 10th-trial hint (or None)
}
```

### 1.3 Dynamic Terrain Clearance Editing (`ExilePather.EditTriggerableBlockages` & `NavDataOperation`)

```csharp
// Namespace: DreamPoeBot.Loki.Bot.Pathfinding
public enum NavDataOperation
{
    Add = 0,      // Add each supplied value to current clearance, capped at 5 (accumulates)
    Subtract = 1, // Subtract each supplied value from current clearance, floored at 0 (accumulates)
    Replace = 2   // Replace each cell with supplied absolute clearance, including 0
}

// New overloads on ExilePather:
public static void EditTriggerableBlockages(
    byte[] navData,
    Vector2i boundsMin,
    Vector2i boundsMax,
    NavDataOperation operation);

public static void EditTriggerableBlockages(
    Func<NetworkObject, bool> shouldBlock,
    List<NetworkObject> obj);
```

### 1.4 Abyss Final-Node Recognition Note (`0.4.5.90` / `0.4.5.91`)
- **[`AbyssNodeLarge`](https://dreampoebot.com/developers/api/dpb2/abyssnodelarge-fb61d3009dde)**: *"An Abyss node with a position and a blockage state, including reworked final nodes in public DPB2 0.4.5.91 (introduced in 0.4.5.90). Blockage state does not establish encounter success."* (Already included in our local `0.4.5.94` binary).

### 1.5 SDK Delta: `DPB2 0.4.5.104` -> `0.4.5.106` / `0.4.5.107` (`DPB2_Live`)

Verified from `DPB2_Live/DreamPoeBot.dll` (`0.4.5.107`, `2,582` TypeDefs / `20,286` MethodDefs / `61,424` FieldDefs) and `DPB2_Live/DreamPoeBot.xml` (`2,199` documented members, up from `2,194` in `0.4.5.106` and `2,189` in `0.4.5.104`):

- **Added XML documentation in `0.4.5.106`**:
  - `DreamPoeBot.Loki.Elements.ToggleExplosivePlacementElement`: `MainExplosiveElement`, `ModElement`, `RemainingExplosive`, `ToggleButton`, `UndoButton` (Expedition explosive placement controls).
- **Added XML documentation in `0.4.5.107`**:
  - `DreamPoeBot.Loki.Game.GameData.DatWorldAreaWrapper.IsMyHideoutArea`: *"Whether this is a hideout and the current instance is classified as the player's personal hideout, independently of HUD visibility."* (Preferred over `IsLeaveHideoutButtonShowing` for seller-hideout isolation).
  - `DreamPoeBot.Loki.RemoteMemoryObjects.IngameState.PausedGame` (and public static wrapper `LokiPoe.InstanceInfo.IsGamePaused`): *"Whether the current game instance reports both simulation pause flags."* (Used by `DPBMcpEval`, `Watch-Dpb2Session.ps1`, and `Dpb2Supervisor` to suppress stall/oscillation timers while PoE2 is paused).
  - `DreamPoeBot.Loki.Element.DeltaX` & `DeltaY`: Child-content scroll / inventory grid rebasing offsets inherited only by children with native flag `0x400`.
  - `DreamPoeBot.Loki.Game.InventoryControlWrapper.ApplyCursorTo(int localId, bool actuallyApply)`: Supports `GenesisTreeCraft` for Wombgifts in a visible inventory grid while Genesis Tree is open (`actuallyApply=false` validates without input; `true` dispatches at most one click).

---

## 2. Official Known Issues & Workarounds (`dreampoebot.com/faq`)

### Ultrawide Game Window World-Label Click Offset
- **Symptom**: In a very wide (ultrawide) game window, DPB1 and DPB2 clicks may land horizontally to the side of a visible world label such as `Stash` or `Guild Stash`.
- **Root Cause**: When the PoE2 3D game viewport is narrower than the full window (leaving dark pillarbox margins on the left/right), the game view and full window have different horizontal origins (`X` starting points). Label coordinates measured relative to the game viewport are applied relative to the full window, shifting the click sideways.
- **Status**: Known limitation (an experimental correction was withdrawn).
- **Official Workaround**: Resize the game window to standard proportions such as **16:9** or **4:3** so the game viewport fills the entire window width, and verify label click accuracy in a controlled test before running unattended.

---

## 3. Third-Party DPB2 & PoE2 Automation Ecosystem (`dreampoebot.com/#automations`)

Because DPB2 is a programmable SDK engine, commercial and community developers publish turnkey bots and plugins on top of it. Below is the current ecosystem catalog from `dreampoebot.com`:

| Provider / Author | Supported Products | Key Bots, Plugins & PoE2 Capabilities |
| :--- | :--- | :--- |
| **ExPlugins** (`Seu` · `explugins.xyz`) | **DPB2** & DPB1 | - **MapBot**: Full autonomous Atlas exploration, **Tower Rush / Tower Loop** modes, automatic **Tablet** usage, **Waystone** crafting/instilling/corrupting, all map mechanics except Expedition.<br>- **DPB2 Boss Farmer Plugin** (pairs with MapBot)<br>- **Breachstone Runner**, **SimulacrumBot**, **Beast Farm Plugin**<br>- **Exchange Plugin** (currency/items/reprice), **MulePlugin** (guild stash), **FollowBotEx**, **OverlayEx**, **RestarterEx**. |
| **Philtomation** (`Phil6564` · `philtomation.de`) | **DPB2** & DPB1 | - **`poe2_follow`**: Automated party following for Path of Exile 2.<br>- **`poe2_questFollow`**: Party following + campaign quest progression automation for PoE2.<br>- **`PHILter2`**: Live unique-item filtering for PoE2 (highlights specific unique base/outcome before identification). |
| **Auto Merchant** (`poenjoyer`) | **DPB2** & DPB1 | - Autonomous trade sniper & merchant bot (pay-as-you-go key time).<br>- Runs **Live Searches on VPS** for maximum buying speed, buys multiple items from the same seller, sells items via **Merchant Tabs**, collects earnings, includes `AutoLogin` and Discord stats. |
| **Merchant Teleporter** (`Rem1x`) | **DPB2** & DPB1 | - Automated item purchasing via US VPS with WebSocket coordinates and **Instant Buyout** system integration.<br>- Smart stash management, currency reserve management, automatic item selling & price management, `AutoLogin`, EN/RU localization. |
| **Seronecore** (`serone`) | DPB1 *(PoE1)* | - `seronecore.actbot` (Acts 1–10 + Lab from PoB), `seronecore.boss`, `seronecore.map` (Ultimatum & Bestiary), `seronecore.utility` (Crafting, Tujen, Faustus Currency Exchange). |
| **ExileFriend** (`pallala.`) | DPB1 *(PoE1)* | - Advanced party FollowBot (Ultimatum modifier selection, Banner placement, Link skills, Warcries, Campaign quest items). |
| **0hara.tools** (`0hara`) | DPB1 *(PoE1)* | - `TrapBot` (Eater/Exarch), `SimulacrumBot` (15 waves), `0hara Trade Bot` (live search flipper), `0hara Faustus` (currency exchange). |
