# Build Profiles (`BuildProfiles/`)

Stage-aware Path of Exile 2 build profiles consumed by [`Poe2BuildProfileEngine.cs`](../ForbiddenRitesSuite/ForbiddenRitesBot/Poe2BuildProfileEngine.cs) to drive passive allocation, gem setups, gear scoring, and upgrade gates.

## Included Profiles

| File | Build |
| :--- | :--- |
| [`Sorceress_Spark_CoC_Stormweaver.json`](Sorceress_Spark_CoC_Stormweaver.json) | Spark + Cast on Critical Comet Stormweaver (Campaign → CI + High-ES) |
| [`Witch_ED_Contagion_Lich.json`](Witch_ED_Contagion_Lich.json) | Essence Drain + Contagion + Dark Effigy Lich |
| [`Witch_Minion_Varashta.json`](Witch_Minion_Varashta.json) | Disciple of Varashta Minion & Djinn build (Spectres + CI ES) |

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
