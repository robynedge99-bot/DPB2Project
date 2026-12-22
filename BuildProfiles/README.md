# Build Profiles (`BuildProfiles/`)

Stage-aware Path of Exile 2 build profiles consumed by [`Poe2BuildProfileEngine.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/Poe2BuildProfileEngine.cs) to drive passive allocation, gem setups, gear scoring, and upgrade gates.

## Included Profiles & Routines by Character Build Type

### 1. Witch — Chaos DoT & Minion (`ForbiddenRitesRoutine`)
Use with **`--routine:ForbiddenRitesRoutine`**.

| File | Build |
| :--- | :--- |
| [`Witch_ED_Contagion_Lich_1_0.json`](Witch_ED_Contagion_Lich_1_0.json) | PoE2 1.0 Essence Drain + Contagion + Dark Effigy Lich (Campaign → Endgame CI) |
| [`Witch_ED_Contagion_Lich.json`](Witch_ED_Contagion_Lich.json) | Classic Essence Drain + Contagion + Dark Effigy Lich |
| [`Witch_Minion_Varashta.json`](Witch_Minion_Varashta.json) | Disciple of Varashta Minion & Djinn build (Spectres + CI ES) |

### 2. Duelist — Squirechair Autobomber (`SquirechairRoutine`)
Use with **`--routine:SquirechairRoutine`** ([`SquirechairRoutine.cs`](../ForbiddenRitesSuite/SquirechairRoutine/SquirechairRoutine.cs)), completely separate from `ForbiddenRitesRoutine`.

- **Stages**: Leveling 1–40 (`Bloodied Blade` / `Charged Slash`) → 41–55 (`Eviscerate`) → 56+ (`Summon Squire` + `Holyflame Link` + Banners + `Engage` / `Freezing Mark` boss burst).

### 3. Other Class & Archetype Profiles
| Class | File | Build |
| :--- | :--- | :--- |
| **Sorceress** | [`Sorceress_Spark_CoC_Stormweaver.json`](Sorceress_Spark_CoC_Stormweaver.json) | Spark + Cast on Critical Comet Stormweaver (Campaign → CI + High-ES) |
| **Ranger** | [`Ranger_LightningArrow_Deadeye.json`](Ranger_LightningArrow_Deadeye.json) | Lightning Arrow Deadeye |
| **Monk** | [`Monk_TempestFlurry_Invoker.json`](Monk_TempestFlurry_Invoker.json) | Tempest Flurry Invoker |
| **Mercenary** | [`Mercenary_Crossbow_Witchhunter.json`](Mercenary_Crossbow_Witchhunter.json) | Crossbow Witchhunter |
| **Warrior** | [`Warrior_Sunder_Titan.json`](Warrior_Sunder_Titan.json) | Sunder Titan |

## Profile Schema Overview

- **`ProfileName` / `Class` / `Ascendancy`**: Metadata and class matching.
- **`PassiveTargetNotables`**: Ordered list of notable/keystone names for [`Task.AutoAllocatePassives.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/Task.AutoAllocatePassives.cs).
- **`Stages[]`**: Level-bracketed stages (`MinLevel`, `MaxLevel`):
  - `RequiresChaosInoculation` / `TargetMinEnergyShieldForCI`: Prevents premature CI allocation before reaching the ES threshold.
  - `TargetUniques`: Uniques prioritized for looting/equipping.
  - `PreferredWeaponClasses` / `PreferredArmourDefense`: Base-type and defense-layer preferences.
  - `SlotMinGates`: Minimum slot requirements (e.g. `Boots.MovementSpeed`).
  - `StatWeights`: Weighted-sum multipliers used by `Poe2LootTriageEngine` and `ForbiddenRitesMarketApp`.

## Generate a Profile from Any PoB2 Share Code

```powershell
.\scripts\Export-Pob2BuildProfile.ps1 -PobCode "<Your_PoB2_Share_Code>" -ProfileName "My_Build"
```
