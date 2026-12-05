---
name: dpb2-memory-inspector
description: >-
  Inspect Path of Exile 2 C++ memory structures (StructPoe2ServerData,
  StructPoe2LocalPlayerData, StructElement2, POE2MainFileTable, .dat64 tables)
  and SoftMagic.dll native bridge internals ('SMB2' Named Pipe lease protocol,
  'DLS2' shared-memory seqlock header, 7 dynamic patch offsets, and OLLVM
  trampoline decoding). Use when analyzing PoE2 game memory layouts or
  SoftMagic.dll native functions.
---

# DPB2 & PoE2 Memory Inspector Skill (`dpb2-memory-inspector`)

Use this skill when working with Path of Exile 2 C++ memory layouts, `.dat64` file structures, or `SoftMagic.dll` native internals.

## 1. Quick Reference Files

1. **[`references/softmagic-and-dls2-spec.md`](./references/softmagic-and-dls2-spec.md)** — Complete specification of `SoftMagic.dll`'s 13 exports, OLLVM constant-unfolding formula, the `'SMB2'` (`0x32424d53`) Named Pipe RSA-3072 lease handshake, the `'DLS2'` (`0x32534c44`) shared-memory seqlock header at `[base + 0x6c0]`, and the 7 dynamic patch offsets at `0x18020d240`.
2. **[`knowledgebase/poe2-memory-offsets-cheatsheet.md`]()** — Fast lookup tables for `StructPoe2ServerData`, `StructPoe2LocalPlayerData`, `StructPoe2LocalPlayerDataExtra`, `StructElement2`, `POE2MainFileTable`, `POE2SmallFileTable`, `NativeVector`, `NativeHashMap`, and 31 ECS Components.
3. **`evidence/poe2-explicit-field-offsets.json`** — All `334` `ClassLayout` rows and `626` explicit `[FieldOffset]` entries in JSON format.

## 2. Resolving OLLVM Indirect Call Trampolines in `SoftMagic.dll`

Every exported function in `SoftMagic.dll` is a 16-byte indirect jump trampoline using `.data` qwords (`0x18018ffe8`..`0x180190228`):
```text
real_target_va = uint64_t( *(uint64_t*)(data_qword_va) + imm64_constant )
```
To resolve any trampoline in Rizin:
```powershell
& "%USERPROFILE%\AppData\Local\Programs\rizin\bin\rizin.exe" -q -c "pxq 8 @ <data_qword_va>; pd 12 @ <export_va>" "<WORKSPACE_ROOT>\extracted\DPB2_0.4.5.94\SoftMagic.dll"
```
