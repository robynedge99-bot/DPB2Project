---
name: dpb2-patch-differ
description: >-
  Unpack new DreamPoeBot2 (DPB2) ZIP releases, extract unencrypted COR20
  resources (.baml views and DreamUpdate.Apply.exe), parse ECMA-335 ClassLayout
  and FieldLayout ([FieldOffset]) tables from DreamPoeBot.dll, diff PoE2 C++
  memory offsets across game patches, and sync/diff live API documentation from
  dreampoebot.com/developers. Use whenever a new DPB2 version is released, when
  checking for upstream DPB2 updates, or when comparing PoE2 struct offsets.
---

# DPB2 Release Extractor & Offset Patch-Differ Skill (`dpb2-patch-differ`)

Use this skill whenever a new `DPB2 x.x.x.x.zip` release arrives or when you need to compare PoE2 C++ memory struct offsets across versions.

## 1. Automated Release Extraction & `[FieldOffset]` Dump (`Extract-Dpb2Release.ps1`)

Run [`scripts/Extract-Dpb2Release.ps1`](./scripts/Extract-Dpb2Release.ps1) on any `DreamPoeBot.dll` (even when protected by `.NET Reactor`) to extract its ECMA-335 `#~` `ClassLayout` (`Table 15`) and `FieldLayout` (`Table 16`) tables into a JSON database:

```powershell
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-patch-differ\scripts\Extract-Dpb2Release.ps1" `
    -DllPath "<WORKSPACE_ROOT>\extracted\DPB2_0.4.5.94\DreamPoeBot.dll" `
    -OutputJson "<WORKSPACE_ROOT>\evidence\poe2-explicit-field-offsets.json"
```

## 2. Diffing Two Versions of PoE2 Memory Offsets (`Compare-Poe2Offsets.ps1`)

Run [`scripts/Compare-Poe2Offsets.ps1`](./scripts/Compare-Poe2Offsets.ps1) to compare a baseline offset dump (`v0.4.5.94`) against a new release and identify added/removed structs and shifted `[FieldOffset(0x...)]` fields:

```powershell
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-patch-differ\scripts\Compare-Poe2Offsets.ps1" `
    -BaselineJson "<WORKSPACE_ROOT>\evidence\poe2-explicit-field-offsets.json" `
    -TargetJson "<WORKSPACE_ROOT>\evidence\poe2-explicit-field-offsets-new.json"
```

## 3. Live Web Portal Sync & API Diff (`Sync-Dpb2WebPortal.ps1`)

Even before a new `DPB2 x.x.x.x.zip` binary is dropped into `inputs/`, run [`scripts/Sync-Dpb2WebPortal.ps1`](./scripts/Sync-Dpb2WebPortal.ps1) to check `https://dreampoebot.com/developers?product=dpb2` for the latest reviewed DPB2 release version, crawl all developer-facing types, diff against local `DreamPoeBot.dll` metadata, and update `evidence/` and `knowledgebase/`:

```powershell
# Quick version & type-count check
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-patch-differ\scripts\Sync-Dpb2WebPortal.ps1" -CheckOnly

# Full crawl, binary diff, and member signature dump for new types
powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\.agents\skills\dpb2-patch-differ\scripts\Sync-Dpb2WebPortal.ps1" -CrawlNewDetails
```

## 4. Technical Notes on ECMA-335 `#~` Parsing in `DreamPoeBot.dll`

- `.NET Reactor` leaves `ClassLayout` (`0x0F`) and `FieldLayout` (`0x10`) unencrypted in the `#~` metadata stream so the CLR layout engine can marshal C++ memory structs (`StructPoe2ServerData`, `StructPoe2LocalPlayerData`, `StructElement2`, `ActorStruct137`, etc.).
- Because `DreamPoeBot.dll` has `> 8,192` `MethodDef` rows (`26,113` rows), the `MemberRefParent` and `HasDeclSecurity` coded indices use **4 bytes** (`MemberRef` = `12` bytes/row, `DeclSecurity` = `10` bytes/row).
- Remember to log the new release's SHA-256 and REA Evidence IDs in `INVESTIGATION_LEDGER.md`.

## 5. Post-Patch PoE2 Game-Data Sync (`Sync-ExileData.ps1`)

Whenever a new PoE2 game patch releases (or before a run to verify the stack is current):

1. **Check local vs. remote patch version**: Compare `evidence/exiledata/poe2/` folder names against `https://data.exiledata.dev/index.json` (`games.poe2.latest`).
2. **Sync ExileData JSONs & reference catalogs**: Run [`scripts/Sync-ExileData.ps1`](../../../scripts/Sync-ExileData.ps1) to pull SHA-256-verified GGPK tables and refresh `evidence/poe2-stat-scales.json`, `evidence/poe2-unique-renderart-catalog.json`, `crafting-reference.json`, and `areas-and-maps-reference.json`:
   ```powershell
   powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\scripts\Sync-ExileData.ps1" -Patch latest
   # Optional: also pull PoB passive tree archive (~92 MB)
   powershell -ExecutionPolicy Bypass -File "<WORKSPACE_ROOT>\scripts\Sync-ExileData.ps1" -IncludePobTree
   ```
3. **Sync runtime catalogs into `DPB2_Live` (prevent shadowing)**: `Poe2LootTriageEngine` checks `Plugins\ForbiddenRitesBot\` before `evidence\`. Always copy updated `poe2-stat-scales.json` and `poe2-unique-renderart-catalog.json` into `DPB2_Live\Plugins\ForbiddenRitesBot\` (and `extracted\DPB2_0.4.5.104\Plugins\ForbiddenRitesBot\` if present):
   ```powershell
   Copy-Item "evidence\poe2-stat-scales.json", "evidence\poe2-unique-renderart-catalog.json" -Destination "DPB2_Live\Plugins\ForbiddenRitesBot\" -Force
   ```
4. **Client integrity vs. raw GGPK inspection**: To verify/repair installed PoE2 client files, use `PackCheck.exe` (standalone) or Steam's *Verify integrity of game files*. To inspect raw `Content.ggpk` / `.datc64` tables directly, use `exiledb`, `poe2-datconverter`, `poe-dat-viewer`, or `poe2-toolkit`.

## 6. Official GGG PoE2 Forum Update & Patch-Note Sources

When checking for upcoming PoE2 updates, patch notes, item filter changes, or confirmed game bugs, always inspect these official forum sections (see [`knowledgebase/19-poe2-official-forum-directory-and-update-sources.md`]() for the full forum map):

- **Announcements & Pre-Patch Info**: `https://www.pathofexile.com/forum/view-forum/2211` (*Early Access Announcements*)
- **Patch Notes & Hotfixes**: `https://www.pathofexile.com/forum/view-forum/2212` (*Early Access Patch Notes*)
- **Major Expansion Press Releases**: `https://www.pathofexile.com/forum/view-forum/poe2-press` (*Path of Exile 2 Press Releases*)
- **Confirmed Active Game Bugs**: `https://www.pathofexile.com/forum/view-thread/3594260` (*Known Issues* in `view-forum/2214`)
