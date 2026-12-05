# Quick-Lookup PoE2 C++ Memory Offsets Cheatsheet (`v0.4.5.94`)

> Full machine-readable database (`334` `ClassLayout` rows, `626` `FieldLayout` rows): `evidence/poe2-explicit-field-offsets.json`

---

## 1. High-Frequency Engine Offsets

### `StructPoe2ServerData` (`0x020000d6`)
- `0x0060`: `LocalPlayerData` (`IntPtr` -> `StructPoe2LocalPlayerData`)
- `0x2160`: `LeagueName` (`NativeStringWCustom`)
- `0x2180`: `InstanceId` (`int`)
- `0x21C8`: `minimapIconNativeVector` (`NativeVector`)
- `0x2248`: `ClientTickSnapshot` / `ClientTickSnapshot64`
- `0x2258`: `ServerTick` / `ServerTick64`
- `0x2260`: `LatencyAverage` (`int`)
- `0x2270`: `NetworkState` (`byte`)
- `0x227C`: `PartyAllocationType` (`byte`)
- `0x227D`: `LevelDownscaling` (`byte`)
- `0x22A0`: `PartyDescription` (`NativeStringWCustom`)
- `0x22C0`: `PartyLeaderName` (`NativeStringWCustom`)
- `0x2300`: `PartyMembers` (`NativeVector`)
- `0x2318`: `ActiveWaypoints` (`NativeVector`)
- `0x2348`: `AreaMonsterNames` (`NativeVector`)
- `0x2690`: `AzmeriControllerPointer` (`IntPtr`)
- `0x2728`: `MonsterLevel` (`byte`)
- `0x2729`: `MonsterRemaining` (`byte`)
- `0x27D8`: `PlayerEntriesVec` (`NativeVector`)
- `0x2880`: `StructRitualMain` (`48` B)

### `StructPoe2LocalPlayerData` (`0x020000d7`) & `StructPoe2LocalPlayerDataExtra` (`0x020000d8`)
- `0x0320`: `PlayerInventoriesVector` (`NativeVector`)
- `0x04C0`: `TradeInventoriesVector` (`NativeVector`)
- `0x7620`: `PendingPartyInvite` (`NativeVector`)
- `0x78C0`: `CrossbowAmmoMap` (`NativeHashMap` of `AmmoTreeNode`)
- `0x7980`: `ShapeshiftSkill1` (`ushort`)
- `0x7990`: `ShapeshiftSkill2` (`ushort`)
- `0x79A0`: `ShapeshiftSkill3` (`ushort`)
- `0x79B0`: `WorldMousePosition` (`Vector2`)
- `0x8150`: `int_DialogDepth` (`int`)
- `0x8440`: `DeliriumBarProgress` (`float`)
- `0x84C0`: `DeliriumEnconterRewardData` (`NativeVector`)
- *(Extra)* `0x3A58`: `PlayerCurrencyExchangeOrders` (`NativeVector`)
- *(Extra)* `0x3A90`: `PlayerStashTabs` (`NativeVector`)
- *(Extra)* `0x3AA8`: `GuildStashTabs` (`NativeVector`)
- *(Extra)* `0x3D00`: `GuildInventoriesVector` (`NativeVector`)
- *(Extra)* `0x3D38`: `PlayerStashAffinityNativeHashMap` (`NativeHashMap`)
- *(Extra)* `0x3D78`: `GuidStashAffinityNativeHashMap` (`NativeHashMap`)
- *(Extra)* `0x4020`: `GuidDataPtr` (`IntPtr`)

### `StructElement2` (`0x02000062`, UI Widget Base)
- `0x0000`: `vTable` (`IntPtr`)
- `0x0008`: `self_Pointer` (`IntPtr`)
- `0x0010`: `Vector_child1` (`NativeVector`)
- `0x0048`: `Vector_child2` (`NativeVector`)
- `0x0088`: `int0_ControlType` (`int`)
- `0x0098`: `label` (`NativeStringWCustom`)
- `0x00B8`: `parent` (`IntPtr`)
- `0x0100`: `position` (`Vector2`)
- `0x0108`: `deltaX` (`float`)
- `0x010C`: `deltaY` (`float`)
- `0x0118`: `elementZoom` (`float`)
- `0x0120`: `Vector_tooltips` (`NativeVector`)
- `0x0168`: `elementFlags` (`ushort`)
- `0x0177`: `isEnable` (`byte`)
- `0x0270`: `Size` (`Vector2`)
- `0x0350`: `isHighlighted` (`byte`)
- `0x04C0`: `ElementText` (`NativeStringWCustom`)

### High-Value ECS Components (`DreamPoeBot.Loki.Components`)
- **`Actor` (`ActorStruct137`)**: `0x0008` `Owner`, `0x0238` `ActionWrapper`, `0x0240` `ActionWrapperMoveOnly`, `0x0270` `EffectsVec`, `0x02A0` `Flags`, `0x02B0` `TimeSinceLastAction`, `0x02BC` `TimeSinceLastMove`, `0x0B08` `AvailableSkillsVec`, `0x0B20` `CoolDownSkillsVec`, `0x0B38` `VaalSkillsVec`, `0x0C28` `DeployedObjectsVec`
- **`Life` (`0x02000713` + `0x02000710`)**: `0x01A8` `Mana` (`40` B), `0x0200` `EnergyShield` (`40` B), `0x0240` `Health` (`40` B), `0x0308` `Spirit` (`40` B); inside each `40`-byte struct: `+0x08` `Regen`, `+0x10` `Max`, `+0x18` `Current`, `+0x1C` `ReservedFlat`, `+0x20` `ReservedPercent`
- **`Positioned` (`0x02000751`)**: `0x01E0` `Reaction` (`byte`), `0x01F8` `ObjectSize` (`sbyte`), `0x0444` `MapPosition` (`Vector2i`), `0x044C` `Rotation` (`float`), `0x046C` `Size`, `0x0470` `SizeScale`, `0x0490` `WorldPosition` (`Vector2`)
- **`Targetable` (`0x02000783`)**: `0x0069` `CanTarget` (`byte`), `0x006A` `CanHighlight` (`byte`), `0x006B` `IsTargeted` (`byte`)
- **`ObjectMagicProperties` (`0x02000745`)**: `0x0140` `IsIdentified`, `0x0144` `Rarity`, `0x0150` `ImplicitModsVec`, `0x0168` `ExplicitModsVec`, `0x01F8` `StatDictVec`, `0x0228` `MonsterVarietyVec`, `0x02D0` `Corrupted`
- **`Pathfinding` (`0x02000749`)**: `0x00D4` `WasInThisPosition`, `0x0518` `DestinationNodes`, `0x0560` `IsMoving`, `0x0568` `WantMoveToPosition`, `0x0574` `StayTime`
- **`Stats` (`0x0200077c`)**: `0x0160` `StatsDictionaryStructure`, `0x01C8` `Stats2DictionaryStructure` (`+0x00F8` `StatsDictionaryVector`)
- **`Buffs` (`0x020006d1`)**: `0x0160` `BuffVector` (`BuffOffsets`: `0x00` `Name`, `0x10` `MaxTime`/`IsInvisible`, `0x11` `IsRemovable`, `0x14` `Timer`, `0x3E` `Charges`)
