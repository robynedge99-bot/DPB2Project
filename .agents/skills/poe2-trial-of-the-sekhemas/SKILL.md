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
  - `LokiPoe.Elements.TrialOfSeckhemasMapElement`: `Title`, `Rooms`, `EnterButtonElement`, `LeaveButtonElement`, `RelicEffects`.
  - `LokiPoe.Elements.TrialOfSeckhemasRoom`: `Column`, `Row`, `Name`, `HasDetails`, `Descriptions`, `CanSelect`.
- **Implementation Blueprint (`SekhemasTrialTask`)**:
  1. Interact with `Relic Altar` (`{874, 418}`) -> insert Barya + Honour-Res/Max-Honour Relics -> `Confirm()` -> enter Trial Portal.
  2. On each room transition, read `TrialOfSeckhemasMapElement.Rooms` (`CanSelect == true`), score by `Ritual > Chalice > Hourglass` while filtering lethal Afflictions, click `EnterButtonElement`.
  3. Clear room objective (`Ritual`/`Chalice`/`Hourglass` combat kiting; `Gauntlet`/`Escape` lever/crystal Sprint pathing).
  4. At Floor Boss end: interact with `Altar of Ascendancy`, open Bronze/Silver/Gold/Royal Key Chests, exit via portal.
