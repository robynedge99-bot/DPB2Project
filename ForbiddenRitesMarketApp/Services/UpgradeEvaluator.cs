using System.Text.RegularExpressions;
using ForbiddenRitesMarketApp.Models;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// Constraint-aware Cost-vs-Improvement evaluator synced with ForbiddenRitesBot's active
    /// Poe2BuildProfileEngine stage weights, TargetUniques, SlotMinGates, Eternal Life / CI guardrails,
    /// Exalt/Divine budget caps, Spirit budget, combat-zone 75% Resistance cap,
    /// campaign/endgame Gold reserve floor, and exact currency-owned checks.
    /// </summary>
    public sealed class UpgradeEvaluator
    {
        private static readonly Regex NumberRegex = new(@"([+-]?\d+(?:\.\d+)?)", RegexOptions.Compiled);

        private sealed class ParsedItemMetrics
        {
            public double Score { get; set; }
            public int Spirit { get; set; }
            public int FireRes { get; set; }
            public int ColdRes { get; set; }
            public int LightRes { get; set; }
            public int ChaosRes { get; set; }
            public double MoveSpeed { get; set; }
            public double EnergyShield { get; set; }
            public double AllSpell { get; set; }
            public double ChaosSpell { get; set; }
            public double Life { get; set; }
        }

        public List<CandidateUpgradeResult> EvaluateAndRank(
            LiveCharacterSnapshot character,
            EquippedSlotSnapshot slot,
            IEnumerable<Trade2ListingItem> listings,
            EconomyRateService rates,
            string searchUrl = "",
            int? goldReserveFloorOverride = null)
        {
            return EvaluateAndRank(
                character,
                slot,
                listings,
                rates,
                new UpgradeEvaluationOptions
                {
                    SearchUrl = searchUrl ?? string.Empty,
                    GoldReserveFloorOverride = goldReserveFloorOverride
                });
        }

        public List<CandidateUpgradeResult> EvaluateAndRank(
            LiveCharacterSnapshot character,
            EquippedSlotSnapshot slot,
            IEnumerable<Trade2ListingItem> listings,
            EconomyRateService rates,
            UpgradeEvaluationOptions options)
        {
            character ??= new LiveCharacterSnapshot();
            slot ??= new EquippedSlotSnapshot();
            rates ??= new EconomyRateService();
            options ??= new UpgradeEvaluationOptions();
            string searchUrl = options.SearchUrl ?? string.Empty;

            int goldFloor = options.GoldReserveFloorOverride ?? character.EffectiveGoldReserveFloor;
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

            if (listings == null)
                return results;

            foreach (var item in listings)
            {
                if (item == null)
                    continue;

                double priceEx = rates.ToExaltedOrbs(item.PriceAmount, item.PriceCurrency);
                bool isTargetUnique = !string.IsNullOrWhiteSpace(item.Name) &&
                    targetUniques.Any(u => string.Equals(u, item.Name.Trim(), StringComparison.OrdinalIgnoreCase));

                var metrics = ScoreTrade2ItemMetrics(item, slot.TradeCategory, weights);
                double score = metrics.Score;
                if (isTargetUnique)
                    score += 150.0;

                double delta = Math.Round(score - slot.EquippedScore, 1);

                var failures = new List<string>();
                if (item.ReqLevel > character.Level) failures.Add($"Lv {item.ReqLevel}>{character.Level}");
                if (item.ReqStr > slot.MaxUsableStr) failures.Add($"Str {item.ReqStr}>{slot.MaxUsableStr}");
                if (item.ReqDex > slot.MaxUsableDex) failures.Add($"Dex {item.ReqDex}>{slot.MaxUsableDex}");
                if (item.ReqInt > slot.MaxUsableInt) failures.Add($"Int {item.ReqInt}>{slot.MaxUsableInt}");
                if (metrics.Spirit < slot.RequiredMinSpirit) failures.Add($"Spirit {metrics.Spirit}<{slot.RequiredMinSpirit}");

                // 1.0 Guardrail: Never equip/buy Atziri's Disdain without Eternal Life allocated
                if (IsAtzirisDisdainBlocked(item, character))
                {
                    failures.Add(character.ChaosInoculationAllocated
                        ? "Atziri's Disdain blocked: CI without Eternal Life"
                        : "Atziri's Disdain blocked: Eternal Life not allocated");
                }

                // 1.0 Guardrail: Active BuildProfile Stage SlotMinGates
                if (!MeetsActiveSlotMinGates(item, slot, character, metrics, out string gateFail))
                    failures.Add(gateFail);

                // Combat-zone 75% elemental resistance cap check (fail if swap drops an already-capped slot below 75% net)
                int penalty = character.CombatZoneResPenalty;
                if (character.Level >= 20 && penalty > 0)
                {
                    int preFire = character.TotalFireRes - penalty;
                    int postFire = character.TotalFireRes - slot.GrantedFireRes + metrics.FireRes - penalty;
                    if (preFire >= 75 && postFire < 75) failures.Add($"FireRes {postFire}%<75%");

                    int preCold = character.TotalColdRes - penalty;
                    int postCold = character.TotalColdRes - slot.GrantedColdRes + metrics.ColdRes - penalty;
                    if (preCold >= 75 && postCold < 75) failures.Add($"ColdRes {postCold}%<75%");

                    int preLight = character.TotalLightningRes - penalty;
                    int postLight = character.TotalLightningRes - slot.GrantedLightningRes + metrics.LightRes - penalty;
                    if (preLight >= 75 && postLight < 75) failures.Add($"LightRes {postLight}%<75%");
                }
                else
                {
                    int totalRes = metrics.FireRes + metrics.ColdRes + metrics.LightRes;
                    if (slot.RequiredMinTotalResist > 0 && totalRes < slot.RequiredMinTotalResist)
                        failures.Add($"Res {totalRes}%<{slot.RequiredMinTotalResist}%");
                }

                // Configurable Exalt & Divine budget caps
                if (!IsWithinBudget(item, priceEx, options.MaxExaltBudget, options.MaxDivineBudget, out string budgetFail, rates.DivineToExaltRate))
                    failures.Add(budgetFail);

                // Gold reserve floor check
                if (item.GoldFee > 0 && character.Bankroll.Gold - item.GoldFee < goldFloor)
                    failures.Add($"GoldFee {item.GoldFee} breaches {goldFloor:N0} reserve");
                else if (character.Bankroll.Gold > 0 && character.Bankroll.Gold - item.GoldFee < goldFloor)
                    failures.Add($"Gold {character.Bankroll.Gold:N0} below {goldFloor:N0} reserve");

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

        public static bool IsAtzirisDisdainBlocked(Trade2ListingItem item, LiveCharacterSnapshot character)
        {
            if (item == null || character == null)
                return false;

            string combined = $"{item.Name} {item.TypeLine} {item.BaseType}".Trim();
            bool isDisdain = combined.Contains("Atziri's Disdain", StringComparison.OrdinalIgnoreCase) ||
                             combined.Contains("Atziris Disdain", StringComparison.OrdinalIgnoreCase);

            return isDisdain && !character.EternalLifeAllocated;
        }

        public static bool IsWithinBudget(
            Trade2ListingItem item,
            double normalizedPriceEx,
            double? maxExaltBudget,
            double? maxDivineBudget,
            out string failReason,
            double divineToExaltRate = 380.0)
        {
            failReason = string.Empty;
            if (item == null)
                return false;

            string currency = (item.PriceCurrency ?? string.Empty).Trim().ToLowerInvariant();
            bool isDivine = currency.Contains("divine");

            if (isDivine)
            {
                if (maxDivineBudget.HasValue)
                {
                    if (item.PriceAmount > maxDivineBudget.Value)
                    {
                        failReason = $"Price {item.PriceAmount:0.##} Div > MaxDiv {maxDivineBudget.Value:0.##}";
                        return false;
                    }
                    return true;
                }

                if (maxExaltBudget.HasValue && normalizedPriceEx > maxExaltBudget.Value)
                {
                    failReason = $"Price {normalizedPriceEx:0.##} Ex > MaxEx {maxExaltBudget.Value:0.##}";
                    return false;
                }
                return true;
            }

            // Non-Divine listings:
            // When maxDivineBudget > 0 and maxExaltBudget == 0 (or unset), treat as Divine-equivalent budget.
            if (maxDivineBudget.HasValue && maxDivineBudget.Value > 0 && (!maxExaltBudget.HasValue || maxExaltBudget.Value <= 0))
            {
                double maxExEquiv = maxDivineBudget.Value * Math.Max(1.0, divineToExaltRate);
                if (normalizedPriceEx > maxExEquiv)
                {
                    failReason = $"Price {normalizedPriceEx:0.##} Ex > MaxDivEquiv {maxExEquiv:0.##} Ex";
                    return false;
                }
                return true;
            }

            if (maxExaltBudget.HasValue && normalizedPriceEx > maxExaltBudget.Value)
            {
                failReason = $"Price {normalizedPriceEx:0.##} Ex > MaxEx {maxExaltBudget.Value:0.##}";
                return false;
            }

            return true;
        }

        public static bool MeetsActiveSlotMinGates(
            Trade2ListingItem item,
            EquippedSlotSnapshot slot,
            LiveCharacterSnapshot character,
            out string failReason)
        {
            var metrics = ScoreTrade2ItemMetrics(
                item ?? new Trade2ListingItem(),
                slot?.TradeCategory ?? string.Empty,
                character?.ActiveStatWeights ?? new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase));
            return MeetsActiveSlotMinGates(item, slot, character, metrics, out failReason);
        }

        private static bool MeetsActiveSlotMinGates(
            Trade2ListingItem item,
            EquippedSlotSnapshot slot,
            LiveCharacterSnapshot character,
            ParsedItemMetrics metrics,
            out string failReason)
        {
            failReason = string.Empty;
            if (item == null || character?.ActiveSlotMinGates == null || character.ActiveSlotMinGates.Count == 0)
                return true;

            var candidateKeys = ResolveSlotGateKeys(slot, item);
            foreach (string key in candidateKeys)
            {
                if (!character.ActiveSlotMinGates.TryGetValue(key, out var gates) || gates == null || gates.Count == 0)
                    continue;

                foreach (var kvp in gates)
                {
                    if (kvp.Value <= 0)
                        continue;

                    double actual = GetMetricValueForGate(kvp.Key, metrics);
                    if (actual + 1e-6 < kvp.Value)
                    {
                        failReason = $"SlotMinGate {key}.{kvp.Key} {actual:0.#}<{kvp.Value:0.#}";
                        return false;
                    }
                }
            }

            return true;
        }

        private static IEnumerable<string> ResolveSlotGateKeys(EquippedSlotSnapshot slot, Trade2ListingItem item)
        {
            var keys = new List<string>();
            string slotName = slot?.SlotName ?? string.Empty;
            string cat = (slot?.TradeCategory ?? string.Empty).ToLowerInvariant();
            string itemType = $"{item?.BaseType} {item?.TypeLine}".ToLowerInvariant();

            if (!string.IsNullOrWhiteSpace(slotName))
                keys.Add(slotName);

            if (cat == "armour.boots" || slotName.Equals("Boots", StringComparison.OrdinalIgnoreCase))
                keys.Add("Boots");
            else if (cat == "armour.chest" || slotName.Equals("Chest", StringComparison.OrdinalIgnoreCase))
                keys.Add("BodyArmour");
            else if (cat == "armour.gloves" || slotName.Equals("Gloves", StringComparison.OrdinalIgnoreCase))
                keys.Add("Gloves");
            else if (cat == "armour.helmet" || slotName.Equals("Head", StringComparison.OrdinalIgnoreCase))
                keys.Add("Helmet");
            else if (cat == "armour.focus" || (slotName.Equals("PrimaryOffHand", StringComparison.OrdinalIgnoreCase) && itemType.Contains("focus")))
                keys.Add("Focus");
            else if (cat == "weapon.wand" || slotName.Equals("PrimaryMainHand", StringComparison.OrdinalIgnoreCase))
                keys.Add("Wand");
            else if (cat == "accessory.amulet" || slotName.Equals("Neck", StringComparison.OrdinalIgnoreCase))
                keys.Add("Amulet");
            else if (cat == "accessory.belt" || slotName.Equals("Belt", StringComparison.OrdinalIgnoreCase))
                keys.Add("Belt");
            else if (cat == "accessory.ring" || slotName.Contains("Ring", StringComparison.OrdinalIgnoreCase))
                keys.Add("Ring");

            return keys.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static double GetMetricValueForGate(string gateKey, ParsedItemMetrics m)
        {
            if (string.IsNullOrWhiteSpace(gateKey))
                return 0.0;

            string k = gateKey.Trim();
            if (k.Equals("MovementSpeed", StringComparison.OrdinalIgnoreCase) ||
                k.Equals("MovementVelocity", StringComparison.OrdinalIgnoreCase))
                return m.MoveSpeed;
            if (k.Equals("EnergyShield", StringComparison.OrdinalIgnoreCase))
                return m.EnergyShield;
            if (k.Equals("AllSpell", StringComparison.OrdinalIgnoreCase) ||
                k.Equals("GemLevel", StringComparison.OrdinalIgnoreCase))
                return m.AllSpell + m.ChaosSpell;
            if (k.Equals("ChaosSpell", StringComparison.OrdinalIgnoreCase))
                return m.ChaosSpell;
            if (k.Equals("Spirit", StringComparison.OrdinalIgnoreCase))
                return m.Spirit;
            if (k.Equals("Life", StringComparison.OrdinalIgnoreCase))
                return m.Life;
            if (k.Equals("FireResist", StringComparison.OrdinalIgnoreCase))
                return m.FireRes;
            if (k.Equals("ColdResist", StringComparison.OrdinalIgnoreCase))
                return m.ColdRes;
            if (k.Equals("LightningResist", StringComparison.OrdinalIgnoreCase))
                return m.LightRes;
            if (k.Equals("ChaosResist", StringComparison.OrdinalIgnoreCase))
                return m.ChaosRes;
            return 0.0;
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

        private static ParsedItemMetrics ScoreTrade2ItemMetrics(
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
            int fireRes = 0, coldRes = 0, lightRes = 0, chaosRes = 0;
            double moveSpeed = 0, flatModEs = 0, allSpell = 0, chaosSpell = 0, life = 0;

            if (item.AllMods != null)
            {
                foreach (string mod in item.AllMods)
                {
                    if (string.IsNullOrWhiteSpace(mod)) continue;
                    string low = mod.ToLowerInvariant();
                    var m = NumberRegex.Match(mod);
                    double val = m.Success && double.TryParse(m.Groups[1].Value, out double n) ? Math.Abs(n) : 0;
                    if (val <= 0) continue;

                    if (low.Contains("level of all") && low.Contains("chaos"))
                    {
                        chaosSpell += val;
                        score += val * GetWeight(weights, "ChaosSpell", 45.0);
                    }
                    else if (low.Contains("level of all") && low.Contains("minion"))
                    {
                        score += val * GetWeight(weights, "MinionSkill", 45.0);
                    }
                    else if (low.Contains("level of all") && low.Contains("spell"))
                    {
                        allSpell += val;
                        score += val * GetWeight(weights, "AllSpell", 45.0);
                    }
                    else if (low.Contains("allies in your presence deal") && low.Contains("damage"))
                    {
                        score += val * 2.5;
                    }
                    else if (low.Contains("allies in your presence regenerate"))
                    {
                        score += val * 15.0;
                    }
                    else if (low.Contains("minion") || low.Contains("allies"))
                    {
                        score += val * 1.5;
                    }
                    else if (low.Contains("spirit"))
                    {
                        spirit += (int)val;
                        score += val * GetWeight(weights, "Spirit", 4.5);
                    }
                    else if (low.Contains("movement speed"))
                    {
                        moveSpeed += val;
                        score += val * GetWeight(weights, "MovementSpeed", 3.5);
                    }
                    else if (low.Contains("to all elemental resistances"))
                    {
                        fireRes += (int)val;
                        coldRes += (int)val;
                        lightRes += (int)val;
                        score += val * GetWeight(weights, "AllResist", 7.5);
                    }
                    else if (low.Contains("resistance"))
                    {
                        bool matchedEle = false;
                        if (low.Contains("fire"))
                        {
                            fireRes += (int)val;
                            score += val * GetWeight(weights, "FireResist", 2.5);
                            matchedEle = true;
                        }
                        if (low.Contains("cold"))
                        {
                            coldRes += (int)val;
                            score += val * GetWeight(weights, "ColdResist", 2.5);
                            matchedEle = true;
                        }
                        if (low.Contains("lightning"))
                        {
                            lightRes += (int)val;
                            score += val * GetWeight(weights, "LightningResist", 2.5);
                            matchedEle = true;
                        }
                        if (low.Contains("chaos"))
                        {
                            chaosRes += (int)val;
                            score += val * GetWeight(weights, "ChaosResist", 2.0);
                            matchedEle = true;
                        }
                        if (!matchedEle)
                            score += val * 2.5;
                    }
                    else if (low.Contains("energy shield"))
                    {
                        if (!low.Contains("%"))
                            flatModEs += val;
                        score += val * wEs;
                    }
                    else if (low.Contains("maximum life"))
                    {
                        life += val;
                        score += val * GetWeight(weights, "Life", 1.4);
                    }
                    else if (low.Contains("chaos damage"))
                    {
                        score += val * GetWeight(weights, "ChaosDamage", 1.8);
                    }
                    else if (low.Contains("damage over time"))
                    {
                        score += val * GetWeight(weights, "DamageOverTime", 2.0);
                    }
                    else if (low.Contains("cast speed"))
                    {
                        score += val * GetWeight(weights, "CastSpeed", 1.8);
                    }
                    else if (low.Contains("spell damage") || low.Contains("critical"))
                    {
                        score += val * GetWeight(weights, "SpellDamage", 1.5);
                    }
                    else if (low.Contains("intelligence"))
                    {
                        score += val * GetWeight(weights, "Intelligence", 1.2);
                    }
                    else if (low.Contains("strength") || low.Contains("dexterity") || low.Contains("maximum mana"))
                    {
                        score += val * 0.8;
                    }
                }
            }

            return new ParsedItemMetrics
            {
                Score = score,
                Spirit = spirit,
                FireRes = fireRes,
                ColdRes = coldRes,
                LightRes = lightRes,
                ChaosRes = chaosRes,
                MoveSpeed = moveSpeed,
                EnergyShield = Math.Max(item.BaseEnergyShield, flatModEs),
                AllSpell = allSpell,
                ChaosSpell = chaosSpell,
                Life = life
            };
        }
    }
}
