# PoE2 3-Tier Dynamic Pricing, Ange `MerchantUI` & Whisper-Trade (`DPB2 0.4.5.107`)

**Verified Date:** 2026-12-04  
**Target Stack:** Path of Exile 2 (`0.4.5.107`), `ForbiddenRitesSuite` (`ForbiddenRitesBot`), `ForbiddenRitesMarketApp` (`:17890`).

---

## 1. PoE2 Price-Checking Tools & API Benchmark Matrix

| Rank | Tool / Method | Mechanism | Latency | `/api/trade2` 429 Risk | Best Role |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **1** | **DPB2 Memory + `Poe2LootTriageEngine`** | `Item.Stats` / `Item.Affixes` Weighted-Sum + `RenderArt` (`454` Uniques) + `aurecueil`/`poe.ninja` rates | `< 1 ms` | None (`0` calls) | **Tier 1 & Tier 2** ground filter, batched field-ID, & drop |
| **2** | **GGG `/api/trade2` via `ForbiddenRitesMarketApp` (`:17890`)** | Authenticated `POST /search` (`securable`, top `<= 3` affixes) + `GET /fetch` (`2nd/3rd`-floor) | `~410–590 ms` | Medium–High (`5:10:60`, `15:60:300`, `30:300:1800`) | **Tier 3** async Hideout pricing & Jackpot (`>= 1.5 Div`) verification |
| **3** | **`data.aurecueil.uk/poe2/current.json` + `poe.ninja` Exchange** | Zero-auth hourly R2 cache + 13-category Exchange JSON (`/stash/current/overview` returns `404` for PoE2 Uniques) | `54–188 ms` | None | Dynamic `Divine/Chaos/Exalt` scaling & Currency Exchange arbitrage |
| **4** | **`poe2scout.com` (`api.poe2scout.com`)** | Open Swagger API (`<= 2 req/s`) | `~100–300 ms` | None | Periodic Unique `RenderArt` catalog refresh |
| **5** | **StashSage (`rheinze08/StashSage`)** | XGBoost + $k$-NN (`k=10`) via `stashsage-serve.fly.dev` + `StashScrape` | `~300–800 ms` | Low | Reference only (hover-only, unsold-listing skew) |
| **6–7** | **Exiled Exchange 2 / Sidekick** | Human hover overlays querying `/api/trade2` directly | `~300–700 ms` | High (shares IP/account pool) | Manual human checks only; do not co-run with automated Trade2 scans |

---

## 2. PoE2 `0.4.5.107` Selling Mechanics & Tab ROI

- **Ange `MerchantUI` (`securable` Instant Buyout)**:
  - `12×12` (`144` slots) per Merchant Tab (`40 pts` each, `200 pts` / 6-pack; no Quad Merchant Tabs).
  - **Per-item `DisplayNoteUi` pricing only** (no tab-wide flat dump price); buyer pays Gold fee.
  - **1–2 Merchant Tabs** are sufficient for automated `securable` sales; **6-pack** only for heavy 24/7 mapping + flipping; **1 Quad Stash Tab (`DUMP`)** for in-map dump staging.
- **Public Premium Stash Tabs (Whisper-Trade)**:
  - Buyers without Gold or browsing non-`securable` listings whisper via `ChatPanel`. Non-Premium tabs (`Premium == false`) cannot be made public.

---

## 3. Verified DPB2 `0.4.5.107` SDK Contracts

1. **`CurrencyExchangeUi.MarketRatios`**:
   - Lists Ask orders first (ascending `IHave/IWant` up to `IsConsolidatedStock == true`), followed by Bid orders (descending `IHave/IWant`).
   - Filter `Stock >= 5` to skip 1–4 unit bait orders and locate real Blocking Orders.
   - `CurrencyExchangeUi` caps active orders at `10`; `LockAndPlaceOrder()` returns `bool`.
   - PoE2 Gold fees scale on the **requested (`IWant`)** currency: `120`/Exalt, `160`/Chaos, `800`/Divine, `1000`/Chance, `1`/Wisdom.
2. **`ChatPanel.Messages` & `ChatPanel.Chat`**:
   - `ChatPanel.CurrentChatLines` is 0-based last index; `ChatPanel.Messages.Count` is 1-based count.
   - Fixed-capacity ring buffer evicts index `0` once full while `Messages.Count` stays constant — track `SeenMessageHashes` (`ChatEntry.MessageHash`) + tail hash.
   - Both PoE2 trade whisper formats occur: with `in <league> (stash tab "..."; position: left X, top Y)` and league-less `in stash tab "..." (stash position: left X, top Y)`.
   - `ChatPanel.Chat($"@{buyer} {msg}", true, true)` returns `ChatResult` (`UiNotOpen`, `BlockingWindowPresent`, etc.).
3. **`TradeUi.TradeControl` & `ViewItemsInInventory`**:
   - `InventoryControlWrapper.ViewItemsInInventory(ShouldViewItemDelegate, Func<bool> workDone)` stops when `workDone()` returns `true` — pass `() => !TradeUi.IsOpened`.
   - Track `OtherOffer` item signature before hovering, snapshot `InventorySlot.Main` `LocalId`s + `targetItem.Name` before `FastMove`, and re-verify `OtherOffer` right before `TradeControl.Accept(true)`.
4. **Map-Portal Safety (`MapPortalSafetyGuard`)**:
   - Entering/exiting your own Town Portal is free in PoE2; only **deaths** consume attempts (`initialAttempts = hasPinnacle1Portal ? 1 : Math.Max(1, 6 + MapContainsPosPortals)`).
   - Safe to portal out mid-map iff `remainingAttempts >= 1`, `CanOpenTownPortal == true`, `MapDisablePortalUse == 0`, `DisablePlayerPortals == 0`, `!AnyHostileWithin(55f)`, and not in Boss arenas, Trials (`Sekhemas`/`Chaos`), Abyss Depths, or Delirium sprints.
