# POE2 Master Knowledgebase (`DreamPoeBot2` & Path of Exile 2)

Welcome to the central knowledgebase for **`DPB2Project`** (`DreamPoeBot2` & Path of Exile 2).

---

## 1. Knowledgebase Modules (`knowledgebase/`)

| Document | Contents |
| :--- | :--- |
| **[`04-dpb2-poe2-tools-and-ecosystem.md`](04-dpb2-poe2-tools-and-ecosystem.md)** | Quick-reference guide to the PoE2 external developer ecosystem, open-source repositories (`MP2-Bot`, `DPBMcpEval`, `POE2Radar`, `POE2GPS`), `MultiABF` sandboxing, and operational anti-cheat rules. |
| **[`05-poe2-item-filters-and-weighted-evaluation.md`](05-poe2-item-filters-and-weighted-evaluation.md)** | Deep-dive guide on the **3-Stage PoE2 Item Evaluation Funnel**, **Weighted Sum (V1/V2)** scoring math, **Path of Building 2 (`PathOfBuilding-PoE2`)** partial-derivative stat weights (`TradeQueryGenerator.lua`), **Exiled Exchange 2 / Sidekick** pseudo-stats, Constrained Upgrade Solving (`Attribute`, `Spirit`, and `75% Resistance Cap` guards), and DPB2 zero-hover memory inspection (`Item.Stats`, `ModAffix`, `StatTypeGGG`). |
| **[`06-poe2-data-portals-crafting-and-economy-tools.md`](06-poe2-data-portals-crafting-and-economy-tools.md)** | Live technical teardown of **PoE2DB** (`GameConstants`, 313 Augments, 50 Omens, Desecrated Mods, 27 Liquid Emotions), **RePoE PoE2** (21 JSON datasets & `stat_value_handlers`), **`poe.ninja` PoE2 Exchange API** (13 live categories), **Craft of Exile PoE2**, **`poe2.re` & `renlys.tools`** (`<250`-char regex compressors), and **`data.aurecueil.uk`** (5-window rate limiter & public currency matrix). |
| **[`07-poe2db-complete-encyclopedia-deep-dive.md`](07-poe2db-complete-encyclopedia-deep-dive.md)** | Exhaustive section-by-section encyclopedia reference for **`https://poe2db.tw/us/`** (`424+` routes, `5` global navbar hubs, `17` league/endgame mechanics hubs, `52` item sub-sections, `93` Reforging Bench recipes, `104` permanent quest stat rewards, `41` Keystones, `7` Area-Level Resistance Penalty brackets). |
| **[`08-poe2-campaign-speedrun-and-routing-guide.md`](08-poe2-campaign-speedrun-and-routing-guide.md)** | Complete **Path of Exile 2 Campaign Speedrun & Optimal Leveling Route Guide**: mobility, weapon/flask breakpoints, Lv 28 Deshar Ascendancy skip, Soul Core dodge-cancel, 20 deterministic in-zone visual navigation cues, Act I–IV + Interlude routing, and all permanent stat/bench rewards (`24` Skill Points, `+100` Spirit, Resistances). |
| **[`09-poe2-complete-boss-encyclopedia-and-bot-combat-guide.md`](09-poe2-complete-boss-encyclopedia-and-bot-combat-guide.md)** | Complete **Path of Exile 2 Boss Encyclopedia & Bot Boss-Killing Guide** (Acts I–VI, Atlas, Trial of the Sekhemas, Trial of Chaos, Ritual, Delirium [*The Raven Trickster*], Breach, Abyss, Atziri's Temple, Precursor Fortress [*The Arbiter of Divinity*], Conquerors Strongholds [*The Shackled Horror*, *Sevira, Sovereign of Silas*], and Expedition): locations, `.tdt` arena tiles, resistances, debuffs, telegraphs, and boss-killing profiles. |
| **[`10-dpb2-core-devtools-and-expedition-solver.md`](10-dpb2-core-devtools-and-expedition-solver.md)** | Complete technical breakdown of the **4 Core DPB2 Developer Tools (`plg_DevTab`, `plg_UIScrapper`, `plg_ObjectExplorer`, `plg_PatherExplorer`)** and the **Expedition Explosive Placement Engine** (`LokiPoe.InstanceInfo.Expedition`, `ExplosivePlacementUi`). |
| **[`11-poe2-trade2-deep-dive-and-market-app.md`](11-poe2-trade2-deep-dive-and-market-app.md)** | Deep dive into PoE2 Trade2 search architecture, rate limits, Instant Buyout (`securable`) queries, and `ForbiddenRitesMarketApp` design. |
| **[`12-poe2-build-theory-and-information-ecosystem.md`](12-poe2-build-theory-and-information-ecosystem.md)** | First-principles guide to PoE2 build quality, defensive shells (`CI`, `Evasion + Deflection`, `MoM + EB`, `Runic Ward`), a **Bot-Friendliness Rubric**, and the PoE2 build/database ecosystem directory. |
| **[`12-poe2-currency-marketplaces-price-check.md`](12-poe2-currency-marketplaces-price-check.md)** | Overview of PoE2 currency marketplaces and live price-checking endpoints. |
| **[`13-poe2-top-builds-and-starter-to-endgame-transitions.md`](13-poe2-top-builds-and-starter-to-endgame-transitions.md)** | Live ladder snapshot and stage-by-stage **Campaign -> Early Maps -> Mid CI/Defense Pivot -> Endgame Min-Max** transition roadmaps. |
| **[`14-pob2-internals-and-bot-progression-blueprint.md`](14-pob2-internals-and-bot-progression-blueprint.md)** | Technical teardown of [`PathOfBuilding-PoE2`](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2) (`TreeData`, `HeadlessWrapper.lua`, `TradeQueryGenerator.lua`, `BuildExportPoE2.lua`) and **Build-Driven Autonomous Bot Progression Blueprint**. |
| **[`15-poe2-waystones-and-endgame-deep-dive.md`](15-poe2-waystones-and-endgame-deep-dive.md)** | Complete **PoE2 1.0 ("Conquerors of Wraeclast") Endgame Atlas Deep Dive**: Acts 1–6 entry -> `G_Endgame_Town`, `T1`–`T16` Waystones & 6 failable maps, 75-pt Core Atlas Tree, 4-active Atlas Masters, 4-slot Tablets, 13 Biomes, all 6 Core Leagues & Hubs, Conquerors Strongholds, Reliquary Vault (`2,259` foiled uniques), and DPB2 `0.4.6.10` SDK contracts. |
| **[`16-dpb2-endgame-waystone-bot-plan.md`](16-dpb2-endgame-waystone-bot-plan.md)** | **Persistent Stack Implementation Plan** mapping PoE2 1.0 Endgame & DPB2 `0.4.6.10` SDK updates across all 7 workspace components (`ForbiddenRitesBot`, `ForbiddenRitesRoutine`, `ForbiddenRitesMover`, `Dpb2Supervisor`, `DPBMcpEval`, `ForbiddenRitesMarketApp`, `pob-redux`). |
| **[`18-poe2-complete-crafting-encyclopedia-and-bot-engine.md`](18-poe2-complete-crafting-encyclopedia-and-bot-engine.md)** | **PoE2 Crafting Encyclopedia, EV Math & DPB2 Bot Crafting Blueprint** covering Craft of Exile 2, PoE2DB subsystems, and native `DPB2 0.4.5.106` C# crafting automation. |
| **[`19-poe2-official-forum-directory-and-update-sources.md`](19-poe2-official-forum-directory-and-update-sources.md)** | Directory of **`https://www.pathofexile.com/forum`** (`2211` Early Access Announcements, `2212` Patch Notes, `2214` Bug Reports, `2216` PoE2 Builds, `poe2-press`). |
| **[`20-poe2-3tier-pricing-and-whisper-trade.md`](20-poe2-3tier-pricing-and-whisper-trade.md)** | 3-tier dynamic loot pricing, Ange `MerchantUI` decay-ladder repricing, and whisper trade safety guards. |
| **[`21-eoddb-economy-arbitrage-and-crafting.md`](21-eoddb-economy-arbitrage-and-crafting.md)** | EODDB empirical arbitrage models (`FlipScannerService`), Faustus currency arbitrage, and weighted reforge/extraction EV models. |
| **[`22-poe2-conquerors-and-strongholds-guide.md`](22-poe2-conquerors-and-strongholds-guide.md)** | **PoE2 1.0 Conquerors of Wraeclast & Strongholds Guide**: Ezomyte/Maraketh/Karui (`105` troops, `69` buildings), Castle Sieges, 3 Commanders, Forgemarks/Bloodvials, and DPB2 `0.4.6.10` `BattlefieldUi`/`MissionsUi`/`ItemContainerUi` contracts. |
| **[`dpb2-0.4.5.103-whats-new-and-ecosystem.md`](dpb2-0.4.5.103-whats-new-and-ecosystem.md)** | **`DPB2 0.4.5.94 -> 0.4.5.103` API Diff** (`StashUi.RelicTab`, `GuildStashUi.RelicTab`, `RelicStashCategoryInfo`, `UltimatumKey`, `NavDataOperation`) and official FAQ known limitations. |
| **[`dpb2-web-api-catalog-1052.md`](dpb2-web-api-catalog-1052.md)** | Offline catalog of **`1,052` developer-facing types** in `DPB2 0.4.5.103` across all 8 official portal categories. |
| **[`dpb2-official-guides.md`](dpb2-official-guides.md)** | Archive of **17 official DPB2 developer guides** (`dreampoebot.com/developers/learn/*?product=dpb2`), checkpoints, lifecycle contracts, and code recipes. |
| **[`sdk-public-api.md`](sdk-public-api.md)** | Index of **`219` public SDK classes** and **`2,102` documented members** (`LokiPoe`, `InGameState`, `ObjectManager`, `ExilePather`, `SkillBarHud`, `BotManager`, `Coroutine`). |
| **[`poe2-memory-offsets-cheatsheet.md`](poe2-memory-offsets-cheatsheet.md)** | Reference byte offset tables for **`95` explicit-layout C++ structs** and core STL containers. |
| **[`baml-ui-views-inventory.md`](baml-ui-views-inventory.md)** | Inventory of the **24 WPF `.baml` views**, icons, and JSON resources from DPB2. |
| **[`poe2-crafting-0.5-mdp-notes.md`](poe2-crafting-0.5-mdp-notes.md)** & **[`poe2-datc64-format.md`](poe2-datc64-format.md)** | Crafting MDP notes and `.datc64` binary table format reference. |

---

## 2. Workspace Skills (`.agents/skills/`)

| Skill ID | Skill Path | Purpose & Scripts |
| :--- | :--- | :--- |
| **`dpb2-extension-dev`** | [`dpb2-extension-dev`](../.agents/skills/dpb2-extension-dev/SKILL.md) | Scaffold and compile C# `IBot`, `IRoutine`, `IPlayerMover`, `IPlugin`, and `ITask` extensions via [`Compile-Dpb2Extension.ps1`](../.agents/skills/dpb2-extension-dev/scripts/Compile-Dpb2Extension.ps1). |
| **`dpb2-sdk-navigator`** | [`dpb2-sdk-navigator`](../.agents/skills/dpb2-sdk-navigator/SKILL.md) | Search `DreamPoeBot.xml` (`2,102` members) and `DreamPoeBot.dll` (`3,770` types) via [`Search-Dpb2Sdk.ps1`](../.agents/skills/dpb2-sdk-navigator/scripts/Search-Dpb2Sdk.ps1). |
| **`dpb2-patch-differ`** | [`dpb2-patch-differ`](../.agents/skills/dpb2-patch-differ/SKILL.md) | Extract new `DPB2` releases ([`Extract-Dpb2Release.ps1`](../.agents/skills/dpb2-patch-differ/scripts/Extract-Dpb2Release.ps1)) and diff `[FieldOffset]` shifts across patches ([`Compare-Poe2Offsets.ps1`](../.agents/skills/dpb2-patch-differ/scripts/Compare-Poe2Offsets.ps1)). |
| **`poe2-forum-intel`** | [`poe2-forum-intel`](../.agents/skills/poe2-forum-intel/SKILL.md) | Monitor & triage official GGG PoE2 forums via [`poe2_forum_audit_workflow.py`](../.agents/skills/poe2-forum-intel/workflows/poe2_forum_audit_workflow.py). |
| **`dpb2-memory-inspector`** | [`dpb2-memory-inspector`](../.agents/skills/dpb2-memory-inspector/SKILL.md) | Inspect PoE2 C++ memory structs, `.dat64` layouts, and native bridge internals. |
| **`dpb2-ecosystem-and-ops`** | [`dpb2-ecosystem-and-ops`](../.agents/skills/dpb2-ecosystem-and-ops/SKILL.md) | Validate `DreamPoeBot.exe` CLI flags, exit codes, and multi-client sandboxing via [`Verify-Dpb2Ecosystem.ps1`](../.agents/skills/dpb2-ecosystem-and-ops/scripts/Verify-Dpb2Ecosystem.ps1). |
| **`dpb2-item-evaluator`** | [`dpb2-item-evaluator`](../.agents/skills/dpb2-item-evaluator/SKILL.md) | PoE2 ground filters, Weighted Sum V1/V2 item scoring, and constrained upgrade solvers via [`weighted-upgrade-solver-template.md`](../.agents/skills/dpb2-item-evaluator/references/weighted-upgrade-solver-template.md). |
| **`dpb2-crafting-and-economy`** | [`dpb2-crafting-and-economy`](../.agents/skills/dpb2-crafting-and-economy/SKILL.md) | `ReforgingBenchUi`, Omen/Essence/Desecration crafting loops, and live `CurrencyExchangeUi` pricing via [`Fetch-Poe2EconomySnapshot.ps1`](../.agents/skills/dpb2-crafting-and-economy/scripts/Fetch-Poe2EconomySnapshot.ps1). |
| **`poe2-crafting-agent`** | [`poe2-crafting-agent`](../.agents/skills/poe2-crafting-agent/SKILL.md) | Offline EV/weight solver ([`Poe2CraftAdvisor.py`](../.agents/skills/poe2-crafting-agent/scripts/Poe2CraftAdvisor.py) + [`poe2_mod_weights_82.json`](../.agents/skills/poe2-crafting-agent/data/poe2_mod_weights_82.json)) and [`stash_craft_audit_workflow.py`](../.agents/skills/poe2-crafting-agent/workflows/stash_craft_audit_workflow.py). |
| **`dpb2-stack-verification`** | [`dpb2-stack-verification`](../.agents/skills/dpb2-stack-verification/SKILL.md) | Full-stack verification pipeline (`Verify-Dpb2Stack.ps1`, `Test-R1Boundary.ps1`, `Test-DeploymentSmoke.ps1`, xUnit, `EmpiricalTests`) including `-NoDeploy` mode. |
| **`dpb2-whisper-trade-and-pricing`** | [`dpb2-whisper-trade-and-pricing`](../.agents/skills/dpb2-whisper-trade-and-pricing/SKILL.md) | 3-tier loot triage, Ange `MerchantUI` decay-ladder + jackpot hold, and Whisper-Trade selling (`TradeSellerTask`, `MapPortalSafetyGuard`). |
| **`poe2-mobalytics-builds`** | [`poe2-mobalytics-builds`](../.agents/skills/poe2-mobalytics-builds/SKILL.md) | Scrape and diff all variant tabs of Mobalytics PoE2 build guides (`window.__PRELOADED_STATE__`). |
| **`poe2-ninja-builds`** | [`poe2-ninja-builds`](../.agents/skills/poe2-ninja-builds/SKILL.md) | Inspect `poe.ninja/poe2/builds` meta consensus, support/spirit gems, uniques, and PoB2 codes. |
| **`poe2-pob-redux`** | [`poe2-pob-redux`](../.agents/skills/poe2-pob-redux/SKILL.md) | Connect to local PoB Redux MCP (`127.0.0.1:7315/mcp`) for DPS/EHP/Spirit/Resist calcs and stage-aware `BuildProfile` export. |
| **`poe2-trade2-flipping`** | [`poe2-trade2-flipping`](../.agents/skills/poe2-trade2-flipping/SKILL.md) | Instant Buyout (`securable`) searches, PoB Redux upgrade evaluation, flip scanning, and Faustus Currency Exchange arbitrage. |
| **`poe2-trade-agent`** | [`poe2-trade-agent`](../.agents/skills/poe2-trade-agent/SKILL.md) | Trade2 Weighted Sum/Count/Not/Pseudo bargain searches, 5-window rate limits, swap-loss guards, and `ForbiddenRitesMarketApp` proxy queries. |
| **`poe2-trial-of-the-sekhemas`** | [`poe2-trial-of-the-sekhemas`](../.agents/skills/poe2-trial-of-the-sekhemas/SKILL.md) | Automate Trial of the Sekhemas (`G2_13`) Honour/Water/Relic/Room priority via `RelicAltarUi`, `RelicLockerUi`, and `TrialOfSeckhemasConnection`. |

---

## 3. Additional Reference

| Document | Contents |
| :--- | :--- |
| **[`17-poefixer-ecosystem-and-plugin-patterns.md`](17-poefixer-ecosystem-and-plugin-patterns.md)** | Isolated reference covering open-source PoE2 plugin patterns, metadata paths, UI control names, and scoring catalogs. |
