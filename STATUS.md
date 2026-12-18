# Project Status, Needs Testing & Known Issues

> Last updated: **2026-12-18** · Want to help test or fix an item? Open or comment on an [Issue](https://github.com/robynedge99-bot/DPB2Project/issues) (or use the **Testing Feedback** template).

---

## 🟢 Verified / Ready

| Component | Notes |
| :--- | :--- |
| **`Dpb2Supervisor`** | Builds cleanly in Debug & Release and passes all `120` unit tests (`Dpb2Supervisor.Tests`). Includes HTTP control API (`:5150`), live stall/loop recovery, **Incidents & Antigravity Reports**, and timezone-configurable `PlayScheduler`. |
| **`ForbiddenRitesSuite`** | Builds cleanly (`0` warnings / `0` errors) and passes `210` `ForbiddenRitesSuite.Tests` + `152/152` `EmpiricalTests`. Includes DPB2 `0.4.6.15` portal/click contracts, Mana Flask `(0,0)` slot fix, closed-door wing expansion, Act 5/6 2D waypoint fallback, `Convalescence` passive-regen throttle, Mover hot-path key-reset split, martial archetype support, and 2D vs. 3D click separation. |
| **Live Observability Toolkit** | [`Watch-Dpb2Session.ps1`](scripts/Watch-Dpb2Session.ps1) zero-token sentinel plus [`Start-Dpb2FlightRecorder.ps1`](scripts/Start-Dpb2FlightRecorder.ps1), [`Capture-Poe2Screen.ps1`](scripts/Capture-Poe2Screen.ps1), and [`Watch-ManualPlaythrough.ps1`](scripts/Watch-ManualPlaythrough.ps1) (documented in `dpb2-live-observability`). |
| **Input Humanization (`Humanizer.cs`)** | Gaussian sleeps, 4–8 step quadratic Bezier mouse paths, and 5–20s hideout micro-breaks. |
| **Build Profile Loader & PoB2 Exporter** | `Poe2BuildProfileEngine` + `scripts/Export-Pob2BuildProfile.ps1` + 3 Witch/Sorceress profiles in `BuildProfiles/`. |
| **CurrencyExchange Gold Fees** | `CurrencyExchangeGoldFeeService` + 687 exact `poe2db.tw/us/Currency_Exchange` per-unit fees in `ForbiddenRitesMarketApp`. |

---

## 🟡 Beta / Needs Community Testing

| Feature / Area | What Needs Testing | Relevant Files |
| :--- | :--- | :--- |
| **Waystone Danger Thresholds** | Numeric `WarnAt` / `DangerAt` thresholds across diverse Waystone mod combinations & builds. | [`WaystoneDangerThresholds.cs`](ForbiddenRitesSuite/ForbiddenRitesBot/WaystoneDangerThresholds.cs), [`WaystoneManager.cs`](ForbiddenRitesSuite/ForbiddenRitesBot/WaystoneManager.cs) |
| **Trial of the Sekhemas & Chaos** | Room priority, Honour/Sacred Water edge cases, and Ultimatum trials across different builds/floors. | [`Task.SekhemasTrial.cs`](ForbiddenRitesSuite/ForbiddenRitesBot/Task.SekhemasTrial.cs), [`TrialOfChaosTask.cs`](ForbiddenRitesSuite/ForbiddenRitesBot/TrialOfChaosTask.cs) |
| **Ange `MerchantUI` & Whisper Trade** | Repricing decay-ladder, stash tab mapping, and whisper-trade portal safety across different leagues. | [`Poe2MarketAndMerchantEngine.cs`](ForbiddenRitesSuite/ForbiddenRitesBot/Poe2MarketAndMerchantEngine.cs), [`Task.TradeSeller.cs`](ForbiddenRitesSuite/ForbiddenRitesBot/Task.TradeSeller.cs) |
| **Auto-Crafting & Loot Triage** | `Poe2AutoCraftingEngine` and `Poe2LootTriageEngine` on non-Witch/Sorceress classes & melee/martial builds. | [`Poe2AutoCraftingEngine.cs`](ForbiddenRitesSuite/ForbiddenRitesBot/Poe2AutoCraftingEngine.cs), [`Poe2LootTriageEngine.cs`](ForbiddenRitesSuite/ForbiddenRitesBot/Poe2LootTriageEngine.cs) |
| **MarketApp Live Sniper & PoB Redux** | Live Trade2 WebSocket sniper and `pob-redux` MCP (`:7315`) upgrade scoring under real league load. | [`Trade2LiveSniper.cs`](ForbiddenRitesMarketApp/Services/Trade2LiveSniper.cs), [`PobReduxMcpClient.cs`](ForbiddenRitesMarketApp/Services/PobReduxMcpClient.cs) |

---

## 🔴 Known Issues & Help Wanted

| Issue | Details | Help Wanted |
| :--- | :--- | :--- |
| **Ultrawide World-Label Click Offset** | In ultrawide resolutions (`21:9` / `32:9`) with dark side margins, world-label clicks (`Stash`, `Checkpoints`) shift horizontally because viewport origin differs from window origin. Workaround: use `16:9` or `4:3`. | Viewport-offset math fix in world-label click helpers. |
| **BuildProfiles Coverage** | Only Witch & Sorceress profiles are included right now (`Sorceress_Spark_CoC_Stormweaver`, `Witch_ED_Contagion_Lich`, `Witch_Minion_Varashta`). | PRs adding tested `BuildProfiles/*.json` for Warrior, Ranger, Monk, and Mercenary! |
| **Non-Caster / Melee Combat Routines** | `ForbiddenRitesRoutine` is tuned primarily for Witch/Sorceress caster/minion builds. | Testing & PRs for martial/bow/crossbow/quarterstaff rotations. |
| **Optional `evidence/` Data Files** | `poe2-unique-renderart-catalog.json` and `poe2-stat-scales.json` are excluded from git; `ForbiddenRitesBot` falls back gracefully, or users can supply them in `Plugins\ForbiddenRitesBot\`. | Clean, reproducible generator script for public `RenderArt` / `stat_value_handlers` tables. |
