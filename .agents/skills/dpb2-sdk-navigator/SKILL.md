---
name: dpb2-sdk-navigator
description: >-
  Search and navigate the DreamPoeBot2 (DPB2) SDK, including all 219
  XML-documented public classes (2,102 members in DreamPoeBot.xml) and all
  3,770 internal TypeDefs in DreamPoeBot.dll (LokiPoe, InGameState,
  ObjectManager, SkillBarHud, ExilePather, Components, Elements, GameData). Use
  whenever looking up DPB2 API methods, properties, UI wrappers, or entity types.
---

# DPB2 SDK Navigator Skill (`dpb2-sdk-navigator`)

Use this skill to quickly find classes, methods, properties, and signatures across the `DreamPoeBot.dll` SDK without re-decompiling the binary.

## 1. Fast CLI Search Across `DreamPoeBot.xml` & `3,770` TypeDefs (`Search-Dpb2Sdk.ps1`)

Run [`scripts/Search-Dpb2Sdk.ps1`](./scripts/Search-Dpb2Sdk.ps1) or `Select-String` against `extracted/DPB2_0.4.5.104/DreamPoeBot.xml`, `evidence/excore2/dpb2-wiki-registry.json`, and the full REA managed metadata bundle (`evidence/managed-members-DreamPoeBot-FULL.bundle.json`):

> **PowerShell 5.1 Lookup Rule**: Never call `[System.Reflection.Assembly]::LoadFrom("...DreamPoeBot.dll").GetTypes()` in Windows PowerShell 5.1 (`DreamPoeBot.dll` targets `.NET 8.0` and throws `ReflectionTypeLoadException` under `.NET Framework 4.8`), and never run `ConvertFrom-Json` on `dpb2-wiki-registry.json` (which contains case-sensitive keys like `"initialize Method "` vs. `"Initialize Method "` that collide in PowerShell 5.1). Always query `DreamPoeBot.xml` and `dpb2-wiki-registry.json` via `Select-String`.

```powershell
# Search by keyword across public XML docs and internal types/methods
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-sdk-navigator\scripts\Search-Dpb2Sdk.ps1" -Query "SkillBarHud"

# Search methods/fields inside a specific type
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-sdk-navigator\scripts\Search-Dpb2Sdk.ps1" -TypeFilter "ExilePather" -IncludeMembers
```

## 2. Static Reference Files

1. **[`references/lokipoe-api-cheatsheet.md`](./references/lokipoe-api-cheatsheet.md)** — Curated API reference for `LokiPoe`, `LokiPoe.InGameState`, `LokiPoe.ObjectManager`, `LokiPoe.LocalData`, `LokiPoe.InstanceInfo`, `SkillBarHud`, `ExilePather`, `MouseManager`, and `KeyManager`.
2. **[`knowledgebase/dpb2-0.4.5.103-whats-new-and-ecosystem.md`]()** — Exact `0.4.5.94 -> 0.4.5.103` API delta (7 new types: `StashUi.RelicTab`, `GuildStashUi.RelicTab`, `RelicStashCategoryInfo`, `RelicStashCategory`, `UltimatumKey`, `UltimatumTrialHint`, `NavDataOperation`), FAQ ultrawide window click limitation, and third-party DPB2 ecosystem directory.
3. **[`knowledgebase/dpb2-web-api-catalog-1052.md`]()** — Complete categorized catalog of all `1,052` developer-facing types in `DPB2 0.4.5.103` (`586` hand-curated summaries).
4. **[`knowledgebase/dpb2-official-guides.md`]()** — Complete offline archive of all 17 official DPB2 developer guides (`/developers/learn/*?product=dpb2`).
5. **[`knowledgebase/sdk-public-api.md`]()** — Complete categorized catalog of all `219` public types and `2,102` documented members from `DreamPoeBot.xml`.
6. **`reports/03-poe2-memory-offsets-and-sdk.md`** — Namespace taxonomy and underlying C++ struct definitions.
