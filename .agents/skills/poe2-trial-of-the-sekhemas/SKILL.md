---
name: poe2-trial-of-the-sekhemas
description: >-
  Run, configure, and automate Path of Exile 2 (PoE2) Trial of the Sekhemas (G2_13)
  in DreamPoeBot2 (DPB2). Covers Honour/Sacred Water mechanics, Barya/Relic setup,
  room priority (Ritual > Chalice > Hourglass > Gauntlet > Escape), Ascendancy floors,
  and DPB2 SDK APIs (RelicAltarUi, RelicLockerUi, TrialOfSeckhemasMapElement).
---

# PoE2 Trial of the Sekhemas (`G2_13`)

## 1. Core Mechanics & Floors
- **Honour**: Shared Life+ES pool; hits reduce Honour (mitigated by **Honour Resistance** capped at `75%`, Armour/Evasion/Block). `0` Honour ends the run.
- **Sacred Water**: Dropped by mobs/urns/fountains; spent at the **Merchant (Balbala)** for Boons and Honour restoration.
- **Floors & Ascendancy**:
  - **1 Floor** (Lv 22+ `Balbala's Barya` — reusable quest key; or Lv 28 `Djinn Barya` from Deshar): Ascendancy Points **1–2**.
  - **2 Floors** (Lv 45+): Points **3–4**.
  - **3 Floors** (Lv 60+): Points **5–6**.
  - **4 Floors** (Lv 75+, **Zarokh, the Temporal**): Points **7–8** + `Zarokh's Reliquary Key` / `Time-Lost` Jewels / unique relics.

## 2. Best Practices & Priorities
- **Speedrun Rule**: Keep `G2_13.QuestKeywords = Array.Empty<string>()` in `Poe2CampaignSpeedrunRouter.cs` unless `SekhemasTrialTask` is explicitly enabled (prevents the campaign bot from wandering aimlessly in `G2_13`).
- **Relic Stat Priority**: `Honour Resistance (to 75% cap)` > `Maximum Honour` / `Increased Defences` > `Merchant Additional Choices` / `Additional Rooms Revealed` > `Increased Relic Drop Quantity`. Always `Augment` 1-mod Relics.
- **Room Priority**: `Ritual` > `Chalice` > `Hourglass` > `Gauntlet` > `Escape`.
  - Avoid run-bricking Afflictions (*no Honour recovery*, *reduced move speed*, *heavy extra monster damage*).

## 3. DPB2 SDK Automation Surface (`DreamPoeBot.xml`)
- **Entry & Relics**:
  - `LokiPoe.InGameState.RelicAltarUi`: `IsOpened`, `InventoryControl_Key`, `InventoryControl_Relics`, `Key`, `CanConfirm`, `Confirm()`, `OpenRelicLocker()`, `Close()`.
  - `LokiPoe.InGameState.RelicLockerUi`: `IsOpened`, `InventoryControl`, `Close()`.
  - `StashUi.RelicTab` / `GuildStashUi.RelicTab` (7 relic types: `Urn`, `Amphora`, `Vase`, `Seal`, `Coffer`, `Tapestry`, `Incense`).
- **Floor Map & Room Selection**:
  - `LokiPoe.InGameState.TrialOfSeckhemasMapUi` (**`static` class** — never assign to a local `var`): `IsOpened`, `Title`, `Rooms`, `SacredWater`, `BronzeKeys`, `SilverKeys`, `GoldKeys`, `CanEnter`, `CanLeave`, `SelectRoom(int col, int row)`, `Enter()`, `Leave()`, `Close()`.
  - `LokiPoe.Elements.TrialOfSeckhemasRoom`: `Column`, `Row`, `Name`, `HasDetails`, `Descriptions`, `CanSelect`.
- **Balbala Boon Shop & Ascendancy**:
  - `LokiPoe.InGameState.NPCBuyWindowUi`: `IsOpened`, `InventoryControl`, `HighlightedItems` (PoE2 merchant/Boon window — **not** `PurchaseUi`, which does not exist, and **not** `ShopUi`).
  - `LokiPoe.InstanceInfo.TotalAscendencyPoints` (`uint`, spelled `Ascendency` — cast to `(int)` when comparing).
  - `LokiPoe.InGameState.AscendancyUi`: `IsOpened`, `AvailableClasses`, `Ascend(...)`.
  - `LokiPoe.InGameState.WorldUi`: `TakeWaypoint("G2_13", false, 5, true)` with `GoToSekhemaTrial()` fallback.

## 4. Implementation & Compiler Gotchas (`Task.SekhemasTrial.cs`)
- **Namespace Ambiguities**: When `DreamPoeBot.Loki.Components`, `DreamPoeBot.Loki.Game.Objects`, and `System.Windows.Forms` (for `Keys`) are imported together, explicitly qualify:
  - `DreamPoeBot.Loki.Game.Objects.AreaTransition` and `DreamPoeBot.Loki.Game.Objects.Chest`
  - `DreamPoeBot.Loki.Bot.Message` in `ITask.Message(...)` (plus `Logic(Logic)` for `ILogicProvider`).
- **Mouse Positioning**: `LokiPoe.Input` has no `SetMousePos`; use `MouseManager.SetMousePos("Tag", new Vector2(x, y), false)` before directional `Keys.Space` dodge-rolls.
- **Auto-Trigger & Routing Contract**:
  - `SekhemasTrialTask.IsActivelySeekingSekhemas()` returns `true` when `EnableSekhemasTrial` is enabled with a qualifying Barya, **or** when `AutoRunCampaignSekhemasAscendancy` is enabled, `TotalAscendencyPoints < 8`, and inventory holds a `Balbala's Barya` or `Djinn Barya` matching an uncompleted Ascendancy tier (`0` pts at Lv `22+`, `< 4` at Lv `45+`, `< 6` at Lv `60+`, `< 8` at Lv `75+`).
  - Keep `!SekhemasTrialTask.IsActivelySeekingSekhemas()` guards in `Task.TownQuest.cs` and `Task.ZoneExplorer.cs` alongside `!TrialOfChaosTask.IsActivelySeekingTempleOfChaos()` so speedrun/endgame routing does not override `G2_13` travel.
