---
trigger: model_decision
description: Reverse engineering, patch-diffing, SHA-256 / REA evidence ledger discipline, and local PoE2/DPB2 knowledgebase & offset catalog lookup rules.
---

# REA Project Investigation & Patch-Diffing Protocol

This workspace (`<WORKSPACE_ROOT>`) is a dedicated reverse-engineering and bot development project powered by `morluto/rea` (`v6.8.0`).

## Central Knowledge Base & Playbooks
Before running domain-specific analysis, consult the master playbooks in the central **Reverse Engineer Knowledge Base HQ** (`%USERPROFILE%\Documents\POE Antigravity\Reverse Engineer`):
- Native Binaries & Games (Ghidra 12.1.4 / Rizin / Go / Rust / Unity IL2CPP / Godot): `<RE_PLAYBOOKS_ROOT>\01-native-binaries-and-games.md`
- Electron & JavaScript Applications (ASAR / AST Graph / Fuses / IPC): `<RE_PLAYBOOKS_ROOT>\02-electron-and-javascript-apps.md`
- Web Apps, Network Captures & RL Environments (CDP / HAR / SAZ / Wireshark PCAP / AgentEnv): `<RE_PLAYBOOKS_ROOT>\03-web-apps-network-and-rl-envs.md`
- .NET Managed Assemblies & NativeAOT (ECMA-335 CIL / P/Invoke / RTR): `<RE_PLAYBOOKS_ROOT>\04-dotnet-and-nativeaot.md`
- Android APKs, Flutter & ADB (JADX 0.7.1 / Apktool 3.0.3 / ADB): `<RE_PLAYBOOKS_ROOT>\05-android-and-flutter-mobile.md`
- Clean-Room Reconstruction & Verification (`verify_reconstruction`): `<RE_PLAYBOOKS_ROOT>\06-reconstruction-and-verification.md`
- WSL2 Linux Expansion (Binwalk / Unblob / Wakaru / pwntools): `<RE_PLAYBOOKS_ROOT>\07-wsl2-linux-expansion.md`

## Epistemological & Patch-Diffing Discipline
1. **Maintain the Investigation Ledger**:
   - Every binary artifact analyzed in this workspace must be logged by its **SHA-256** digest and **REA Evidence ID** (`ev_<64-hex>`) in `INVESTIGATION_LEDGER.md`.
   - For packed or obfuscated binaries (`DreamPoeBot.exe`, `SoftMagic.dll`), always document **both** the raw on-disk file SHA-256 and the unpacked payload SHA-256 to prevent verification ambiguity.
   - Explicitly separate **Observations**, **Derivations/Inferences**, and **Unknowns** (`record_unknown`), and export session evidence to `evidence/` (`export_evidence_bundle`) before calling `close_binary`.
   - **REA MCP Windows Path Format**: `rea` tools validate `path` against `^\/` and resolve it relative to `C:\` on Windows. Always pass `/Users/<user>/...` (never `/mnt/c/...`, which resolves to `C:\mnt\c\...`).
   - **Large Native C++ Binary Fast-Path (`>=5 MB`)**: Avoid `rea` Ghidra `binary_overview` / `search_strings` on large unpacked native C++ DLLs (e.g., `ExiledBot2Free.dll`, `SoftMagic.dll`), as initial Ghidra auto-analysis can exceed the `3m0s` MCP timeout. Instead, use a Python PE/RIP-relative xref scan (`48 8D` / `4C 8D`, `modrm & 0xC7 == 0x05`) + targeted `rizin -q -c "s <va>; pd <n>"` (without `aaa`). For smaller binaries where `rea:search_strings` is used, pass `{"pattern": "..."}` (never `query`/`limit`).
     - **`.pdata` Patch-Diff Fast-Path**: When diffing minor updates of large native C++ binaries (`>=5 MB`), extract PE `.pdata` `RUNTIME_FUNCTION` `(BeginAddress, EndAddress - BeginAddress)` tuples and diff function sizes with `difflib.SequenceMatcher` before disassembling only the changed VA ranges with `rizin -q -c "s <va>; pd <n>"`.
2. **Use Local Knowledgebase & Evidence First**:
   - Before running expensive decompilation passes, consult:
     - [`knowledgebase/README.md`]() (Master index of SDK APIs, PoE2 memory offsets, and UI views)
     - [`knowledgebase/04-dpb2-poe2-tools-and-ecosystem.md`]() and `reports/04-dpb2-poe2-external-ecosystem-and-tools.md` (33 verified PoE2 tools, 27 CLI flags, 12 exit codes, MCP bridges, and anti-cheat opsec)
     - [`knowledgebase/05-poe2-item-filters-and-weighted-evaluation.md`](), [`knowledgebase/06-poe2-data-portals-crafting-and-economy-tools.md`](), and [`knowledgebase/12-poe2-currency-marketplaces-price-check.md`]()
     - [`knowledgebase/07-poe2db-complete-encyclopedia-deep-dive.md`]() and `evidence/poe2db-complete-catalog.json`
     - [`knowledgebase/dpb2-0.4.5.103-whats-new-and-ecosystem.md`](), [`knowledgebase/dpb2-web-api-catalog-1052.md`](), and [`knowledgebase/dpb2-official-guides.md`]()
     - `evidence/poe2-explicit-field-offsets.json` (`334` `ClassLayout` rows and `626` explicit `[FieldOffset]` C++ offsets) and `evidence/excore2`
     - `reports/01-dpb2-architecture-teardown.md`, `reports/02-softmagic-and-reactor-internals.md`, and `reports/03-poe2-memory-offsets-and-sdk.md`.
3. **Keep Live Web API & Release Docs Synchronized**:
   - To check if a newer DPB2 release or API update has been published on `dreampoebot.com/developers` (even before a new `.zip` binary is placed in `inputs/`), run [`.agents/skills/dpb2-patch-differ/scripts/Sync-Dpb2WebPortal.ps1`]().
   - To check for PoE2 game updates, patch notes, upcoming features, and confirmed game bugs, consult the official GGG PoE2 forums: [`view-forum/2211`](https://www.pathofexile.com/forum/view-forum/2211) (*Early Access Announcements*), [`view-forum/2212`](https://www.pathofexile.com/forum/view-forum/2212) (*Early Access Patch Notes*), [`view-forum/poe2-press`](https://www.pathofexile.com/forum/view-forum/poe2-press), and [`view-thread/3594260`](https://www.pathofexile.com/forum/view-thread/3594260) (*Known Issues*), cataloged in [`knowledgebase/19-poe2-official-forum-directory-and-update-sources.md`]().
   - Keep general RE methodology in `<RE_PLAYBOOKS_ROOT>\` and PoE2/DPB2-specific artifacts in `POE2`.
