---
name: dpb2-whisper-trade-and-pricing
description: >-
  Configure, test, and operate DPB2 3-tier dynamic loot triage (Poe2LootTriageEngine),
  Ange MerchantUI Decay-Ladder + Jackpot Hold (Poe2MarketAndMerchantEngine),
  and Whisper-Trade selling (TradeSellerTask / WhisperTradeListener / MapPortalSafetyGuard).
---

# DPB2 3-Tier Dynamic Pricing & Whisper-Trade Skill (`dpb2-whisper-trade-and-pricing`)

Use this skill when configuring, debugging, or testing:
1. **Tier 1/2 Dynamic In-Map Loot Triage** (`Poe2LootTriageEngine`, `Task.AutoIdentifyAndEquip`).
2. **Tier 3 Async Hideout Pricing, `poe2pricer-extracts`, & Ange `MerchantUI` Decay-Ladder** (`Poe2MarketAndMerchantEngine`).
3. **Whisper-Based Public Stash Tab Selling** (`WhisperTradeListener`, `MapPortalSafetyGuard`, `Task.TradeSeller`).

---

## 1. Tier 1 & Tier 2: Dynamic In-Map Loot & Batched Field-ID

- **Dynamic Market-Relative Floors (`Poe2LootTriageEngine.GetLiveDynamicMinKeepThreshold`)**:
  - **Campaign (`< Lv66`)**: Self-upgrades + `6x` unID Gold (`EffectiveGoldReserve` capped at `2,000g` `< Lv60`).
  - **Early Maps (`< Lv80`)**: `max(3 Ex, 0.015 * DivineToExalted)`.
  - **High-End Maps (`>= Lv80`)**: `max(10 Ex, 0.05 * DivineToExalted)`.
  - **Unique `RenderArt` Filter**: Compares `item.RenderArt` against `poe2-unique-renderart-catalog.json` (`454` entries) and hides below-floor labels via `WorldItemLabel.HideLabel()`.
- **Safe-State Batched Field-ID & Drop (`Task.AutoIdentifyAndEquip.cs`)**:
  - When `IsBackpackNearlyFull` (`>= 80%` used cells) **and** `NearbyHostiles == 0`, bypasses the `20s` field cooldown (`2.5s` batch throttle), atomically IDs Witch rares & non-unique Rare Jewels, equips constrained upgrades, and drops trash via `TryDropBackpackItemToGroundAsync` → `RegisterDroppedTrashId` while preserving `6x` unID Gold on off-attribute trash when `PlayerGolds < EffectiveGoldReserve`.

---

## 2. Tier 3: Async Hideout Pricing, `poe2pricer-extracts` & Decay-Ladder

- **Affix Trimming & Conservative Floor (`Poe2MarketAndMerchantEngine.cs`)**:
  - `ExtractTopValueDrivingAffixes(item, 3)` → `POST http://127.0.0.1:17890/api/trade2/price-check` (`securable`, `2nd/3rd`-floor anti-bait via `SelectConservativeFloorPriceEx`), with `60s` `Stopwatch` circuit-breaker + local weighted-sum fallback when `ForbiddenRitesMarketApp` is closed.
  - Non-gear sellables (T15–16 Waystones, Tablets, Jewels, Runes/Soul Cores, Inscribed Ultimatums) are priced using `tools/poe2pricer-extracts/` (`runes.json`, `tablet_mods.json`, `waystone_mods.json`).
- **Ange `MerchantUI` Decay-Ladder & Jackpot Hold (`ApplyDecayLadderAndJackpotHold`)**:
  - Markdown steps over `RepriceIntervalMinutes` (default `60m` in `ForbiddenRitesBot.json`):
    - `0–1x`: `1.00x` | `1x–2x`: `0.60x` | `2x–4x`: `0.30x` | `4x–8x`: `0.10x` | `>= 8x`: `0.05x`.
  - **Jackpot Hold**: Items starting `>= 1.5 Divines` are floored at `>= 1 Divine` so multi-Divine drops never decay into Exalt tiers.

---

## 3. Whisper-Trade Safe Testing Runbook (`TradeSellerTask`)

Registered right after `FlaskAndDefenseTask` in `ForbiddenRitesBot.cs`. Suppresses `TownVendorAndStashTask` and `MapDeviceTask` while `TradeSellerTask.HasActiveTrade == true`.

### `TradeSellerMode` Progression (Never Skip Directly to `LiveAutoAccept`)
1. **`DryRunLogOnly` (Default)**:
   - Polls `ChatPanel.Messages` (`SeenMessageHashes` + tail-hash ring-buffer guard), matches both PoE2 whisper formats, logs `Flag1`/`Flag2` + `MapPortalSafetyGuard.CheckCurrentArea()` without sending chat/party/trade actions.
2. **`DryRunStageVerify`**:
   - Sends randomized non-robotic ETA whisper + `/invite {buyer}`, portals to Hideout if `MapPortalSafetyGuard` passes (`remainingAttempts >= 1`, `CanOpenTownPortal`, `!AnyHostileWithin(55f)`), pulls item from `(left - 1, top - 1)` (after snapshotting `InventorySlot.Main` `LocalId`s + verifying `DisplayNote` / `StashTabInfo.DisplayName`), opens `TradeUi`, hovers `OtherOffer` (`ViewItemsInInventory(..., () => !TradeUi.IsOpened)`), verifies canonical currency `Item.Name` & `Sum(StackCount) >= expectedAmount`, logs `[DRY-RUN PASS/FAIL]`, and **cancels + returns item to stash before `Accept(true)`**.
3. **`LiveAutoAccept`**:
   - Re-verifies `OtherOffer` immediately before `TradeControl.Accept(true)`, whispers `"ty"`/`"t4t"`, `/kick {buyer}`, and re-enters map `Portal` (`MapDeviceTask.FindActiveUncompletedMapPortal`). On `TradeSellerBuyerTimeoutSeconds` (`35s`) timeout, `/kick`s buyer, returns item to stash, and re-enters map.

### Verification Commands
```powershell
powershell -ExecutionPolicy Bypass -File ".agents/skills/dpb2-extension-dev/scripts/Compile-Dpb2Extension.ps1" -SolutionRoot "ForbiddenRitesSuite"
dotnet run --project tests/EmpiricalTests/EmpiricalTests.csproj -c Release
```
