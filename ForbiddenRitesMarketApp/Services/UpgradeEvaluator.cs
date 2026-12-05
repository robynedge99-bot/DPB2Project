using System.Text.RegularExpressions;
using ForbiddenRitesMarketApp.Models;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// Constraint-aware Cost-vs-Improvement evaluator synced with ForbiddenRitesBot's active
    /// Poe2BuildProfileEngine stage weights, TargetUniques, Spirit budget, combat-zone 75% Resistance cap,
    /// campaign/endgame Gold reserve floor, and exact currency-owned checks.
    /// </summary>
    public sealed class UpgradeEvaluator
    {
        private static readonly Regex NumberRegex = new(@"([+-]?\d+(?:\.\d+)?)", RegexOptions.Compiled);

        public List<CandidateUpgradeResult> EvaluateAndRank(
            LiveCharacterSnapshot character,
            EquippedSlotSnapshot slot,
            IEnumerable<Trade2ListingItem> listings,
            EconomyRateService rates,
            string searchUrl = "",
            int? goldReserveFloorOverride = null)
        {
            int goldFloor = goldReserveFloorOverride ?? character.EffectiveGoldReserveFloor;
            var baseWeights = character.ActiveStatWeights ?? new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var weights = new Dictionary<string, double>(baseWeights, StringComparer.OrdinalIgnoreCase);

            // Deficit-aware dynamic resistance weighting: prioritize uncapped resistances, de-prioritize overcapped ones
            int resPenalty = character.CombatZoneResPenalty;
            int fireDef = Math.Max(0, 75 + resPenalty - character.TotalFireRes);
            int coldDef = Math.Max(0, 75 + resPenalty - character.TotalColdRes);
            int lightDef = Math.Max(0, 75 + resPenalty - character.TotalLightningRes);
            weights["FireResist"] = fireDef > 0 ? Math.Max(weights.GetValueOrDefault("FireResist", 3.5), 3.5 + Math.Min(2.0, fireDef / 30.0)) : 0.25;
            weights["ColdResist"] = coldDef > 0 ? Math.Max(weights.GetValueOrDefault("ColdResist", 2.5), 2.5 + Math.Min(2.0, coldDef / 30.0)) : 0.25;
            weights["LightningResist"] = lightDef > 0 ? Math.Max(weights.GetValueOrDefault("LightningResist", 3.5), 3.5 + Math.Min(2.0, lightDef / 30.0)) : 0.25;

            var targetUniques = character.TargetUniques ?? new List<string>();
            var results = new List<CandidateUpgradeResult>();

            foreach (var item in listings)
            {
                double priceEx = rates.ToExaltedOrbs(item.PriceAmount, item.PriceCurrency);
                bool isTargetUnique = !string.IsNullOrWhiteSpace(item.Name) &&
                    targetUniques.Any(u => string.Equals(u, item.Name.Trim(), StringComparison.OrdinalIgnoreCase));

                var (score, spirit, fireRes, coldRes, lightRes) = ScoreTrade2Item(item, slot.TradeCategory, weights);
                if (isTargetUnique)
                    score += 150.0;

                double delta = Math.Round(score - slot.EquippedScore, 1);

                var failures = new List<string>();
                if (item.ReqLevel > character.Level) failures.Add($"Lv {item.ReqLevel}>{character.Level}");
                if (item.ReqStr > slot.MaxUsableStr) failures.Add($"Str {item.ReqStr}>{slot.MaxUsableStr}");
                if (item.ReqDex > slot.MaxUsableDex) failures.Add($"Dex {item.ReqDex}>{slot.MaxUsableDex}");
                if (item.ReqInt > slot.MaxUsableInt) failures.Add($"Int {item.ReqInt}>{slot.MaxUsableInt}");
                if (spirit < slot.RequiredMinSpirit) failures.Add($"Spirit {spirit}<{slot.RequiredMinSpirit}");

                // Combat-zone 75% elemental resistance cap check (only fail if swap drops an already-capped or high-res slot below 75% net)
                int penalty = character.CombatZoneResPenalty;
                if (character.Level >= 20 && penalty > 0)
                {
                    int preFire = character.TotalFireRes - penalty;
                    int postFire = character.TotalFireRes - slot.GrantedFireRes + fireRes - penalty;
                    if (preFire >= 75 && postFire < 75) failures.Add($"FireRes {postFire}%<75%");

                    int preCold = character.TotalColdRes - penalty;
                    int postCold = character.TotalColdRes - slot.GrantedColdRes + coldRes - penalty;
                    if (preCold >= 75 && postCold < 75) failures.Add($"ColdRes {postCold}%<75%");

                    int preLight = character.TotalLightningRes - penalty;
                    int postLight = character.TotalLightningRes - slot.GrantedLightningRes + lightRes - penalty;
                    if (preLight >= 75 && postLight < 75) failures.Add($"LightRes {postLight}%<75%");
                }
                else
                {
                    int totalRes = fireRes + coldRes + lightRes;
                    if (slot.RequiredMinTotalResist > 0 && totalRes < slot.RequiredMinTotalResist)
                        failures.Add($"Res {totalRes}%<{slot.RequiredMinTotalResist}%");
                }

                if (item.GoldFee > 0 && character.Bankroll.Gold - item.GoldFee < goldFloor)
                    failures.Add($"GoldFee {item.GoldFee} breaches {goldFloor:N0} reserve");
                if (!HasEnoughCurrency(character.Bankroll, item.PriceAmount, item.PriceCurrency, out int ownedAmt))
                    failures.Add($"Need {item.PriceAmount:0.##} {item.PriceCurrency} (have {ownedAmt})");

                bool passes = failures.Count == 0 && (delta > 0 || isTargetUnique);
                double roi = delta / Math.Max(0.25, priceEx);

                string summary = failures.Count == 0
                    ? (isTargetUnique ? "OK ★ TARGET UNIQUE" : "OK")
                    : string.Join(", ", failures);

                results.Add(new CandidateUpgradeResult
                {
                    Listing = item,
                    SlotName = slot.SlotName,
                    NormalizedPriceEx = Math.Round(priceEx, 2),
                    EquippedScore = slot.EquippedScore,
                    CandidateScore = Math.Round(score, 1),
                    ScoreDelta = delta,
                    RoiPerExalt = Math.Round(roi, 2),
                    PassesConstraints = passes,
                    IsTargetUnique = isTargetUnique,
                    ConstraintSummary = summary,
                    SearchUrl = searchUrl
                });
            }

            return results
                .OrderByDescending(r => r.PassesConstraints)
                .ThenByDescending(r => r.IsTargetUnique)
                .ThenByDescending(r => r.RoiPerExalt)
                .ThenByDescending(r => r.ScoreDelta)
                .ToList();
        }

        private static bool HasEnoughCurrency(StashBankrollSnapshot b, double requiredAmount, string currency, out int owned)
        {
            owned = 0;
            if (b == null || requiredAmount <= 0) return true;
            string c = (currency ?? string.Empty).Trim().ToLowerInvariant();

            if (c.Contains("exalt")) owned = b.ExaltedOrbs;
            else if (c.Contains("divine")) owned = b.DivineOrbs;
            else if (c.Contains("chaos")) owned = b.ChaosOrbs;
            else if (c.Contains("regal")) owned = b.RegalOrbs;
            else if (c.Contains("alch")) owned = b.AlchemyOrbs;
            else if (c.Contains("annul")) owned = b.AnnulmentOrbs;
            else if (c.Contains("transmute")) owned = b.TransmutationOrbs;
            else if (c.Contains("aug")) owned = b.AugmentationOrbs;
            else if (c.Contains("vaal")) owned = b.VaalOrbs;
            else return true;

            return owned >= Math.Ceiling(requiredAmount);
        }

        private static double GetWeight(Dictionary<string, double> weights, string key, double fallback)
            => weights != null && weights.TryGetValue(key, out double w) ? w : fallback;

        private static (double Score, int Spirit, int FireRes, int ColdRes, int LightRes) ScoreTrade2Item(
            Trade2ListingItem item,
            string tradeCategory,
            Dictionary<string, double> weights)
        {
            int rarityMult = item.Rarity.Equals("Unique", StringComparison.OrdinalIgnoreCase) ? 3 :
                             item.Rarity.Equals("Rare", StringComparison.OrdinalIgnoreCase) ? 2 : 1;

            double score = (rarityMult * 12.0) + (item.ItemLevel * 1.5) + item.ReqLevel;
            if (tradeCategory.Contains("sceptre", StringComparison.OrdinalIgnoreCase))
                score += 120.0;

            double wEs = GetWeight(weights, "EnergyShield", 1.8);
            score += item.BaseEnergyShield * (wEs * 0.25);
            score += item.BaseArmour * 0.12;
            score += item.BaseEvasion * 0.10;

            int spirit = tradeCategory.Contains("sceptre", StringComparison.OrdinalIgnoreCase) ? 100 : 0;
            int fireRes = 0, coldRes = 0, lightRes = 0;

            foreach (string mod in item.AllMods)
            {
                string low = mod.ToLowerInvariant();
                var m = NumberRegex.Match(mod);
                double val = m.Success && double.TryParse(m.Groups[1].Value, out double n) ? Math.Abs(n) : 0;
                if (val <= 0) continue;

                if (low.Contains("level of all") && low.Contains("chaos"))
                    score += val * GetWeight(weights, "ChaosSpell", 45.0);
                else if (low.Contains("level of all") && low.Contains("minion"))
                    score += val * GetWeight(weights, "MinionSkill", 45.0);
                else if (low.Contains("level of all") && low.Contains("spell"))
                    score += val * GetWeight(weights, "AllSpell", 45.0);
                else if (low.Contains("allies in your presence deal") && low.Contains("damage"))
                    score += val * 2.5;
                else if (low.Contains("allies in your presence regenerate"))
                    score += val * 15.0;
                else if (low.Contains("minion") || low.Contains("allies"))
                    score += val * 1.5;
                else if (low.Contains("spirit"))
                {
                    spirit += (int)val;
                    score += val * GetWeight(weights, "Spirit", 4.5);
                }
                else if (low.Contains("movement speed"))
                    score += val * GetWeight(weights, "MovementSpeed", 3.5);
                else if (low.Contains("to all elemental resistances"))
                {
                    fireRes += (int)val;
                    coldRes += (int)val;
                    lightRes += (int)val;
                    score += val * GetWeight(weights, "AllResist", 7.5);
                }
                else if (low.Contains("fire resistance"))
                {
                    fireRes += (int)val;
                    score += val * GetWeight(weights, "FireResist", 2.5);
                }
                else if (low.Contains("cold resistance"))
                {
                    coldRes += (int)val;
                    score += val * GetWeight(weights, "ColdResist", 2.5);
                }
                else if (low.Contains("lightning resistance"))
                {
                    lightRes += (int)val;
                    score += val * GetWeight(weights, "LightningResist", 2.5);
                }
                else if (low.Contains("resistance"))
                {
                    score += val * 2.5;
                }
                else if (low.Contains("energy shield"))
                    score += val * wEs;
                else if (low.Contains("maximum life"))
                    score += val * GetWeight(weights, "Life", 1.4);
                else if (low.Contains("chaos damage"))
                    score += val * GetWeight(weights, "ChaosDamage", 1.8);
                else if (low.Contains("damage over time"))
                    score += val * GetWeight(weights, "DamageOverTime", 2.0);
                else if (low.Contains("cast speed"))
                    score += val * GetWeight(weights, "CastSpeed", 1.8);
                else if (low.Contains("spell damage") || low.Contains("critical"))
                    score += val * GetWeight(weights, "SpellDamage", 1.5);
                else if (low.Contains("intelligence"))
                    score += val * GetWeight(weights, "Intelligence", 1.2);
                else if (low.Contains("strength") || low.Contains("dexterity") || low.Contains("maximum mana"))
                    score += val * 0.8;
            }

            return (score, spirit, fireRes, coldRes, lightRes);
        }
    }
}
