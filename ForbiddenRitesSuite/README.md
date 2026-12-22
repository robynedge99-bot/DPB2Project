# ForbiddenRitesSuite

The core **DreamPoeBot2 (DPB2)** C# extension suite for **Path of Exile 2 (PoE2)**, targeting `net10.0-windows` (`x64`).

## Projects

| Project | Interface | Purpose |
| :--- | :--- | :--- |
| **`ForbiddenRitesBot/`** | `IBot` + `ITask` pipeline | Master bot orchestrator: campaign progression, endgame mapping, loot triage, auto-crafting, skill/gem engraving, passive allocation, Trial of the Sekhemas, Trial of Chaos, Expedition, `PartyFollow`, and Ange `MerchantUI` / whisper trade. |
| **`ForbiddenRitesRoutine/`** | `IRoutine` | Witch combat rotation (ED/Contagion/Minion), PoE2 invincible daemon filtering, ThreatSense explosion dodge-roll evasion, and spirit/curse guards. |
| **`SquirechairRoutine/`** | `IRoutine` | Dedicated Duelist Squirechair Autobomber routine (1–40 Bloodied Blade/Charged Slash → 41–55 Eviscerate → 56+ Summon Squire + Holyflame Link + Banners). |
| **`ForbiddenRitesMover/`** | `IPlayerMover` | `ExilePather` navigation, dodge-roll traversal, and stuck recovery. |

---

## Inside `ForbiddenRitesBot/`

### Core & Settings
- [`ForbiddenRitesBot.cs`](ForbiddenRitesBot/ForbiddenRitesBot.cs) — Main `IBot` lifecycle, task manager registration, and `ProcessHookManager` session owner.
- [`ForbiddenRitesSettings.cs`](ForbiddenRitesBot/ForbiddenRitesSettings.cs) — User-configurable bot settings (league, merchant tab, stock caps, build profile, crafting toggles).
- [`WorkspacePathResolver.cs`](ForbiddenRitesBot/WorkspacePathResolver.cs) — Resolves `BuildProfiles/` and optional data files via `DPB2_WORKSPACE` or parent directory discovery.
- [`Humanizer.cs`](ForbiddenRitesBot/Humanizer.cs) & [`LoopWatchdog.cs`](ForbiddenRitesBot/LoopWatchdog.cs) — Humanized input & timing (`GaussianSleepAsync`, uniform jitter, 4–8 step quadratic Bezier mouse paths in `HumanClickLmbAsync`, `HideoutMicroBreakTracker` 5–20s breaks every 15–30 min) and stuck-loop protection.

### Engines & Services
- [`Poe2BuildProfileEngine.cs`](ForbiddenRitesBot/Poe2BuildProfileEngine.cs) — Loads stage-aware JSON profiles from [`../BuildProfiles/`](../BuildProfiles/).
- [`Poe2LootTriageEngine.cs`](ForbiddenRitesBot/Poe2LootTriageEngine.cs) — `RenderArt` unique identification, RePoE stat normalization, and swap-constraint upgrade checks.
- [`Poe2AutoCraftingEngine.cs`](ForbiddenRitesBot/Poe2AutoCraftingEngine.cs) & [`Poe2CraftingAndTownLogistics.cs`](ForbiddenRitesBot/Poe2CraftingAndTownLogistics.cs) — Automated PoE2 currency/reforging/instilling crafting and town logistics.
- [`Poe2MarketAndMerchantEngine.cs`](ForbiddenRitesBot/Poe2MarketAndMerchantEngine.cs), [`MarketBridgeService.cs`](ForbiddenRitesBot/MarketBridgeService.cs), & [`WhisperTradeListener.cs`](ForbiddenRitesBot/WhisperTradeListener.cs) — Ange `MerchantUI` repricing ladder, market bridge, and whisper trade listener.
- [`Poe2CampaignSpeedrunRouter.cs`](ForbiddenRitesBot/Poe2CampaignSpeedrunRouter.cs) & [`Service.Poe2RadarLandmarkScanner.cs`](ForbiddenRitesBot/Service.Poe2RadarLandmarkScanner.cs) — Act 1–6 campaign routing and landmark discovery.
- [`AtlasProgressionService.cs`](ForbiddenRitesBot/AtlasProgressionService.cs), [`WaystoneManager.cs`](ForbiddenRitesBot/WaystoneManager.cs), [`TabletManager.cs`](ForbiddenRitesBot/TabletManager.cs), [`MapSessionStateStore.cs`](ForbiddenRitesBot/MapSessionStateStore.cs), & [`MapPortalSafetyGuard.cs`](ForbiddenRitesBot/MapPortalSafetyGuard.cs) — Endgame Atlas, Waystone/Tablet management, and portal safety.

### Task Pipeline (`Task.*.cs`)
- **Combat & Survival**: [`Task.Combat.cs`](ForbiddenRitesBot/Task.Combat.cs), [`Task.FlaskAndDefense.cs`](ForbiddenRitesBot/Task.FlaskAndDefense.cs), [`Task.Resurrection.cs`](ForbiddenRitesBot/Task.Resurrection.cs)
- **Exploration & Looting**: [`Task.ZoneExplorer.cs`](ForbiddenRitesBot/Task.ZoneExplorer.cs), [`Task.LootAndInteract.cs`](ForbiddenRitesBot/Task.LootAndInteract.cs)
- **Town, Quest & Character**: [`Task.TownQuest.cs`](ForbiddenRitesBot/Task.TownQuest.cs), [`Task.NpcDialog.cs`](ForbiddenRitesBot/Task.NpcDialog.cs), [`Task.TownVendorAndStash.cs`](ForbiddenRitesBot/Task.TownVendorAndStash.cs), [`Task.AutoIdentifyAndEquip.cs`](ForbiddenRitesBot/Task.AutoIdentifyAndEquip.cs), [`Task.AutoAllocatePassives.cs`](ForbiddenRitesBot/Task.AutoAllocatePassives.cs), [`Task.EngraveUncutGem.cs`](ForbiddenRitesBot/Task.EngraveUncutGem.cs), [`Task.AutoBindSkillBar.cs`](ForbiddenRitesBot/Task.AutoBindSkillBar.cs)
- **Endgame & League Mechanics**: [`EndgameMapTask.cs`](ForbiddenRitesBot/EndgameMapTask.cs), [`MapDeviceTask.cs`](ForbiddenRitesBot/MapDeviceTask.cs), [`Task.EndgameHubUnlock.cs`](ForbiddenRitesBot/Task.EndgameHubUnlock.cs), [`Task.SekhemasTrial.cs`](ForbiddenRitesBot/Task.SekhemasTrial.cs), [`TrialOfChaosTask.cs`](ForbiddenRitesBot/TrialOfChaosTask.cs), [`Task.ExpeditionRuneshape.cs`](ForbiddenRitesBot/Task.ExpeditionRuneshape.cs), [`Task.VaalTemple.cs`](ForbiddenRitesBot/Task.VaalTemple.cs), [`Task.TradeSeller.cs`](ForbiddenRitesBot/Task.TradeSeller.cs), [`Task.PartyFollow.cs`](ForbiddenRitesBot/Task.PartyFollow.cs)

---

## Key User Settings (`ForbiddenRitesSettings.cs`)

Configure these inside DPB2's Settings UI for `ForbiddenRitesBot`:

| Setting | Purpose |
| :--- | :--- |
| `AutoExploreZone` / `TakeAreaTransitionsWhenExplored` | Zone exploration & automatic area transitions |
| `LifeFlaskPercent` / `ManaFlaskPercent` / `EnergyShieldSkillPercent` | Survival flask & ES skill thresholds |
| `AutoAllocatePassives` / `AutoStashAndVendorInTown` | Automatic passive tree allocation & town vendor/stash |
| `EnablePhilter2UniqueFilter` / `MinUniqueExaltValue` / `MinKeepRareScore` | Ground unique `RenderArt` discrimination & rare item keep threshold |
| `EnableMarketAndMerchantAutomation` / `ActiveTrade2League` / `MerchantTabIndex` | Ange `MerchantUI` & Trade2 automation for your league |
| `EnableShopRepricingLadder` / `RepriceIntervalMinutes` / `RepriceMarkdownPercent` | Automatic merchant tab decay-ladder repricing |
| `MaxWaystoneStockPerTier` / `MaxTabletStockPerType` | Endgame Waystone & Tablet stash caps |
| `EnableAutonomousTrade2HttpBuyer` / `Trade2PoeSessId` | Optional Trade2 HTTP buyer (stored locally in your DPB2 `Settings/`, never committed) |

---

## Building

```powershell
# Default (expects DreamPoeBot.dll in ..\DPB2_Live\)
dotnet build ForbiddenRitesSuite.sln -c Release

# Custom DPB2 path
dotnet build ForbiddenRitesSuite.sln -c Release -p:DpbDirectory="C:\Path\To\Your\DPB2"
```

See [`Directory.Build.props`](Directory.Build.props) for assembly reference and post-build plugin deployment settings.
