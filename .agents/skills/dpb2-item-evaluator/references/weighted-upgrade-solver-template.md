# C# Weighted Sum & Constrained Upgrade Evaluator Template (`Poe2ItemEvaluator.cs`)

This reference provides a zero-hover C# item scoring and upgrade solver pattern designed for `DreamPoeBot.dll` (`net10.0-windows`).

---

## 1. JSON Weight Profile Schema (`BuildWeights.json`)

You can populate these weights directly from **Path of Building 2 (`PathOfBuilding-PoE2`)** -> *Items* -> *Trade for these items* or tune them per archetype:

```json
{
  "ProfileName": "PoE2_Endgame_Life_Crit_Ranger",
  "MinUpgradePercentDelta": 5.0,
  "ResistanceCap": 75,
  "UncappedResistanceWeight": 2.5,
  "OvercappedResistanceWeight": 0.25,
  "UncappedDeficitPenaltyPerPoint": 4.0,
  "LocalDefenseWeights": {
    "Armor": 0.05,
    "Evasion": 0.12,
    "EnergyShield": 0.15
  },
  "WeaponDpsWeights": {
    "PhysicalDps": 1.5,
    "ElementalDps": 1.0
  },
  "StatWeights": {
    "base_maximum_life": 1.2,
    "base_maximum_mana": 0.4,
    "base_spirit": 3.5,
    "base_movement_velocity_+%": 2.8,
    "critical_strike_chance_+%": 1.1,
    "base_critical_strike_multiplier_+": 1.8,
    "attack_speed_+%": 2.0,
    "base_chaos_damage_resistance_%": 2.5,
    "additional_strength": 0.8,
    "additional_dexterity": 1.0,
    "additional_intelligence": 0.8
  },
  "SlotHardMinimums": {
    "Boots": {
      "base_movement_velocity_+%": 20
    }
  }
}
```

---

## 2. C# Evaluator & Constraint Solver (`Poe2ItemEvaluator.cs`)

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;

namespace Dpb2ItemIntelligence
{
    public enum ItemDisposition
    {
        IgnoreOrVendorForGold,
        SalvageForQualityOrSockets,
        DisenchantForShards,
        StashForTrade,
        AutoEquipUpgrade
    }

    public sealed class BuildWeightProfile
    {
        public string ProfileName { get; set; } = "DefaultPoE2Profile";
        public double MinUpgradePercentDelta { get; set; } = 5.0;
        public double MinTradeStashScore { get; set; } = 180.0;
        public int ResistanceCap { get; set; } = 75;
        public double UncappedResistanceWeight { get; set; } = 2.5;
        public double OvercappedResistanceWeight { get; set; } = 0.25;
        public double UncappedDeficitPenaltyPerPoint { get; set; } = 4.0;

        public double ArmorWeight { get; set; } = 0.08;
        public double EvasionWeight { get; set; } = 0.08;
        public double EnergyShieldWeight { get; set; } = 0.15;
        public double PhysicalDpsWeight { get; set; } = 1.5;

        // Keyed by StatTypeGGG enum name or internal stat string
        public Dictionary<string, double> StatWeights { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Dictionary<string, int>> SlotHardMinimums { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class UpgradeEvaluationResult
    {
        public ItemDisposition Disposition { get; init; }
        public double CandidateScore { get; init; }
        public double EquippedScore { get; init; }
        public double ScoreDelta => CandidateScore - EquippedScore;
        public bool PassedHardMinimums { get; init; }
        public bool PassedAttributeConstraints { get; init; }
        public bool PassedSpiritConstraint { get; init; }
        public string Reason { get; init; } = string.Empty;
    }

    public static class Poe2ItemEvaluator
    {
        /// <summary>
        /// Stage 1: Fast pre-pickup check on a ground WorldItem without hovering.
        /// </summary>
        public static bool ShouldPickUpGroundItem(WorldItem worldItem, int minRareIlvl = 65)
        {
            if (worldItem == null || !worldItem.IsValid) return false;
            Item item = worldItem.Item;
            if (item == null || !item.IsValid) return false;

            // 1. Always pick up Currency, Gems, Uniques, Ultimatum Keys, Waystones/Tablets
            if (item.Rarity == Rarity.Currency || item.Rarity == Rarity.Gem || item.Rarity == Rarity.Unique)
                return true;

            if (item.Components?.UltimatumKeyComponent != null)
                return true;

            // 2. Salvage bench fodder: Socketed or Quality items grant Artificer's Orbs / Quality currency
            if (item.SocketCount >= 1 || item.Quality >= 10)
                return true;

            // 3. High-ilvl Rares for Weighted Sum evaluation after identification
            if (item.Rarity == Rarity.Rare && item.ItemLevel >= minRareIlvl)
                return true;

            return false;
        }

        /// <summary>
        /// Stage 2: Computes the raw Weighted Sum score of an identified Item directly from memory.
        /// </summary>
        public static double ComputeWeightedScore(Item item, BuildWeightProfile profile, string slotCategory, out bool passedHardMinimums)
        {
            passedHardMinimums = true;
            if (item == null || !item.IsValid || !item.IsIdentified)
            {
                passedHardMinimums = false;
                return 0.0;
            }

            double score = 0.0;

            // 1. Local Defense Contribution
            score += item.ArmorValue * profile.ArmorWeight;
            score += item.BaseEvasion * profile.EvasionWeight;
            score += item.BaseEnergyShield * profile.EnergyShieldWeight;

            // 2. Local Weapon Physical DPS Contribution
            if (item.AttacksPerSecond > 0 && item.BaseMaxPhysicalDamage > 0)
            {
                double avgPhys = (item.BaseMinPhysicalDamage + item.BaseMaxPhysicalDamage) * 0.5;
                double pdps = avgPhys * item.AttacksPerSecond;
                score += pdps * profile.PhysicalDpsWeight;
            }

            // 3. Explicit / Implicit Stat Dictionary Lookup (Zero-Hover)
            Dictionary<StatTypeGGG, int> itemStats = item.Stats;
            if (itemStats != null)
            {
                // Check Weighted Sum V1 hard minimums for the slot (e.g. Movement Speed on Boots)
                if (!string.IsNullOrEmpty(slotCategory) &&
                    profile.SlotHardMinimums.TryGetValue(slotCategory, out var minimums))
                {
                    foreach (var req in minimums)
                    {
                        if (LokiPoe.StringStatTypeGGG != null &&
                            LokiPoe.StringStatTypeGGG.TryGetValue(req.Key, out StatTypeGGG reqStat))
                        {
                            if (!itemStats.TryGetValue(reqStat, out int actualVal) || actualVal < req.Value)
                            {
                                passedHardMinimums = false;
                            }
                        }
                    }
                }

                // Sum weighted stats
                foreach (KeyValuePair<StatTypeGGG, int> kvp in itemStats)
                {
                    string statKey = kvp.Key.ToString();
                    if (profile.StatWeights.TryGetValue(statKey, out double weight))
                    {
                        score += kvp.Value * weight;
                    }
                }
            }

            return score;
        }

        /// <summary>
        /// Stage 3: Evaluates whether an identified candidate item upgrades the currently equipped item
        /// while respecting PoE2 Spirit reservation and Attribute requirements.
        /// </summary>
        public static UpgradeEvaluationResult EvaluateCandidate(
            Item candidate,
            Item currentlyEquipped,
            BuildWeightProfile profile,
            string slotCategory,
            int spiritGrantedByCandidate = 0,
            int spiritGrantedByEquipped = 0)
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || candidate == null || !candidate.IsValid)
            {
                return new UpgradeEvaluationResult
                {
                    Disposition = ItemDisposition.IgnoreOrVendorForGold,
                    Reason = "Not in game or invalid item."
                };
            }

            double candidateScore = ComputeWeightedScore(candidate, profile, slotCategory, out bool passedMins);
            double equippedScore = currentlyEquipped != null && currentlyEquipped.IsValid
                ? ComputeWeightedScore(currentlyEquipped, profile, slotCategory, out _)
                : 0.0;

            // Check PoE2 Spirit Reservation Constraint (LokiPoe.Me.Spirit)
            var spiritSnapshot = LokiPoe.Me.Spirit;
            int postSwapSpirit = spiritSnapshot.Total - spiritGrantedByEquipped + spiritGrantedByCandidate;
            bool spiritOk = postSwapSpirit >= spiritSnapshot.Reserved;

            // Check Player Level & Attribute Requirements via PlayerComponent
            int reqLevel = candidate.RequiredLevel;
            bool levelOk = LokiPoe.Me.Level >= reqLevel;
            var pComp = LokiPoe.Me.Components?.PlayerComponent;
            bool attrsOk = levelOk && candidate.FitsEquipRequirements && (pComp == null || (
                pComp.Strength >= candidate.RequiredStr &&
                pComp.Dexterity >= candidate.RequiredDex &&
                pComp.Intelligence >= candidate.RequiredInt));

            double minRequiredUpgradeScore = equippedScore * (1.0 + (profile.MinUpgradePercentDelta / 100.0));

            if (passedMins && spiritOk && attrsOk && candidateScore > minRequiredUpgradeScore)
            {
                return new UpgradeEvaluationResult
                {
                    Disposition = ItemDisposition.AutoEquipUpgrade,
                    CandidateScore = candidateScore,
                    EquippedScore = equippedScore,
                    PassedHardMinimums = true,
                    PassedAttributeConstraints = attrsOk,
                    PassedSpiritConstraint = spiritOk,
                    Reason = $"Upgrades {slotCategory} (+{candidateScore - equippedScore:F1} weighted score)."
                };
            }

            if (candidateScore >= profile.MinTradeStashScore)
            {
                return new UpgradeEvaluationResult
                {
                    Disposition = ItemDisposition.StashForTrade,
                    CandidateScore = candidateScore,
                    EquippedScore = equippedScore,
                    PassedHardMinimums = passedMins,
                    PassedAttributeConstraints = attrsOk,
                    PassedSpiritConstraint = spiritOk,
                    Reason = $"High trade value score ({candidateScore:F1} >= {profile.MinTradeStashScore:F1})."
                };
            }

            if (candidate.SocketCount >= 1 || candidate.Quality > 0)
            {
                return new UpgradeEvaluationResult
                {
                    Disposition = ItemDisposition.SalvageForQualityOrSockets,
                    CandidateScore = candidateScore,
                    EquippedScore = equippedScore,
                    Reason = "Route to SalvageBenchUi for Artificer/Quality currency."
                };
            }

            return new UpgradeEvaluationResult
            {
                Disposition = ItemDisposition.IgnoreOrVendorForGold,
                CandidateScore = candidateScore,
                EquippedScore = equippedScore,
                Reason = "Below upgrade and trade thresholds; sell for Gold or Disenchant."
            };
        }
    }
}
```
