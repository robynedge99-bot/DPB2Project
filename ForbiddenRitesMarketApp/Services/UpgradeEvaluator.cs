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
        private static readonly Regex AddsRangeRegex = new(@"adds\s+(\d+(?:\.\d+)?)\s+to\s+(\d+(?:\.\d+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public sealed class ParsedItemMetrics
        {
            public double Score { get; set; }
            public int Spirit { get; set; }
            public int FireRes { get; set; }
            public int ColdRes { get; set; }
            public int LightRes { get; set; }
            public int ChaosRes { get; set; }
            public double MoveSpeed { get; set; }
            public double EnergyShield { get; set; }
            public double Armour { get; set; }
            public double Evasion { get; set; }
            public double AllSpell { get; set; }
            public double ChaosSpell { get; set; }
            public double AllAttack { get; set; }
            public double PhysicalDamage { get; set; }
            public double ElementalDamage { get; set; }
            public double AttackSpeed { get; set; }
            public double CriticalStrikeChance { get; set; }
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

            double baseAllFallback = baseWeights.TryGetValue("AllResist", out double baw) ? baw / 3.0 : 0.0;
            double baseFireW = baseWeights.TryGetValue("FireResist", out double bfw) ? bfw : baseAllFallback;
            double baseColdW = baseWeights.TryGetValue("ColdResist", out double bcw) ? bcw : baseAllFallback;
            double baseLightW = baseWeights.TryGetValue("LightningResist", out double blw) ? blw : baseAllFallback;
            double effectiveEquippedScore = slot.EquippedScore
                + (weights["FireResist"] - baseFireW) * slot.GrantedFireRes
                + (weights["ColdResist"] - baseColdW) * slot.GrantedColdRes
                + (weights["LightningResist"] - baseLightW) * slot.GrantedLightningRes;
            string defenseOverride = string.IsNullOrWhiteSpace(character.PreferredArmourDefense)
                ? null
                : character.PreferredArmourDefense;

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

                var metrics = ScoreTrade2ItemMetrics(item, slot.TradeCategory, weights, defenseOverride);
                double score = metrics.Score;
                if (isTargetUnique)
                    score += 180.0;

                double delta = Math.Round(score - effectiveEquippedScore, 1);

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

                // Gold reserve floor check (only reject when GoldFee > 0 pushes balance below floor)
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
                    EquippedScore = Math.Round(effectiveEquippedScore, 1),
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
            else if (cat == "armour.shield" || (slotName.Equals("PrimaryOffHand", StringComparison.OrdinalIgnoreCase) && itemType.Contains("shield")))
                keys.Add("Shield");
            else if (cat == "armour.quiver" || (slotName.Equals("PrimaryOffHand", StringComparison.OrdinalIgnoreCase) && itemType.Contains("quiver")))
                keys.Add("Quiver");
            else if (cat == "weapon.bow")
                keys.Add("Bow");
            else if (cat == "weapon.crossbow")
                keys.Add("Crossbow");
            else if (cat == "weapon.warstaff")
                keys.Add("Quarterstaff");
            else if (cat == "weapon.staff")
                keys.Add("Staff");
            else if (cat == "weapon.twomace")
            {
                keys.Add("TwoHandMace");
                keys.Add("Mace");
            }
            else if (cat == "weapon.onemace")
            {
                keys.Add("OneHandMace");
                keys.Add("Mace");
            }
            else if (cat == "weapon.twosword")
            {
                keys.Add("TwoHandSword");
                keys.Add("Sword");
            }
            else if (cat == "weapon.onesword")
            {
                keys.Add("OneHandSword");
                keys.Add("Sword");
            }
            else if (cat == "weapon.twoaxe")
            {
                keys.Add("TwoHandAxe");
                keys.Add("Axe");
            }
            else if (cat == "weapon.oneaxe")
            {
                keys.Add("OneHandAxe");
                keys.Add("Axe");
            }
            else if (cat == "weapon.spear")
                keys.Add("Spear");
            else if (cat == "weapon.sceptre")
                keys.Add("Sceptre");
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
            if (k.Equals("Armour", StringComparison.OrdinalIgnoreCase))
                return m.Armour;
            if (k.Equals("Evasion", StringComparison.OrdinalIgnoreCase))
                return m.Evasion;
            if (k.Equals("AllSpell", StringComparison.OrdinalIgnoreCase) ||
                k.Equals("GemLevel", StringComparison.OrdinalIgnoreCase))
                return m.AllSpell + m.ChaosSpell;
            if (k.Equals("ChaosSpell", StringComparison.OrdinalIgnoreCase))
                return m.ChaosSpell;
            if (k.Equals("AllAttack", StringComparison.OrdinalIgnoreCase) ||
                k.Equals("ProjectileSkills", StringComparison.OrdinalIgnoreCase) ||
                k.Equals("MeleeSkills", StringComparison.OrdinalIgnoreCase))
                return m.AllAttack;
            if (k.Equals("PhysicalDamage", StringComparison.OrdinalIgnoreCase))
                return m.PhysicalDamage;
            if (k.Equals("ElementalDamage", StringComparison.OrdinalIgnoreCase))
                return m.ElementalDamage;
            if (k.Equals("AttackSpeed", StringComparison.OrdinalIgnoreCase))
                return m.AttackSpeed;
            if (k.Equals("CriticalStrikeChance", StringComparison.OrdinalIgnoreCase))
                return m.CriticalStrikeChance;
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

        private static double GetProfileOrFallbackWeight(Dictionary<string, double> weights, bool strictProfileMode, double fallback, params string[] keys)
        {
            if (weights != null)
            {
                double best = 0.0;
                bool found = false;
                foreach (string key in keys)
                {
                    if (weights.TryGetValue(key, out double w))
                    {
                        if (!found || Math.Abs(w) > Math.Abs(best))
                        {
                            best = w;
                            found = true;
                        }
                    }
                }
                if (found)
                    return best;
            }
            return strictProfileMode ? 0.0 : fallback;
        }

        private static string InferPreferredArmourDefense(Dictionary<string, double> weights)
        {
            if (weights == null || weights.Count == 0)
                return "EnergyShield";

            bool hasAr = weights.TryGetValue("Armour", out double wAr) && wAr > 0;
            bool hasEv = weights.TryGetValue("Evasion", out double wEv) && wEv > 0;
            bool hasEs = weights.TryGetValue("EnergyShield", out double wEs) && wEs > 0;

            if (hasEv && hasEs && !hasAr) return "Evasion/EnergyShield";
            if (hasAr && hasEv && !hasEs) return "Armour/Evasion";
            if (hasAr && hasEs && !hasEv) return "Armour/EnergyShield";
            if (hasEv && !hasAr && !hasEs) return "Evasion";
            if (hasAr && !hasEv && !hasEs) return "Armour";
            return "EnergyShield";
        }

        private static double ScoreArmourDefenseAligned(string preferredArmourDefense, double armour, double evasion, double energyShield)
        {
            string pref = (preferredArmourDefense ?? string.Empty).Trim();
            if (pref.Equals("Evasion/EnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("EvasionAndEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("EV/ES", StringComparison.OrdinalIgnoreCase))
            {
                return evasion * 0.35 + energyShield * 0.35 + armour * 0.08;
            }
            if (pref.Equals("Armour/Evasion", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("ArmourAndEvasion", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("AR/EV", StringComparison.OrdinalIgnoreCase))
            {
                return armour * 0.35 + evasion * 0.35 + energyShield * 0.08;
            }
            if (pref.Equals("Armour/EnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("ArmourAndEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                pref.Equals("AR/ES", StringComparison.OrdinalIgnoreCase))
            {
                return armour * 0.35 + energyShield * 0.35 + evasion * 0.08;
            }
            if (pref.Equals("Evasion", StringComparison.OrdinalIgnoreCase))
            {
                return evasion * 0.45 + energyShield * 0.20 + armour * 0.10;
            }
            if (pref.Equals("Armour", StringComparison.OrdinalIgnoreCase))
            {
                return armour * 0.45 + energyShield * 0.15 + evasion * 0.10;
            }

            return energyShield * 0.45 + armour * 0.12 + evasion * 0.10;
        }

        private static double ExtractModValue(string mod)
        {
            var range = AddsRangeRegex.Match(mod);
            if (range.Success &&
                double.TryParse(range.Groups[1].Value, out double minVal) &&
                double.TryParse(range.Groups[2].Value, out double maxVal))
            {
                return (Math.Abs(minVal) + Math.Abs(maxVal)) * 0.5;
            }

            var m = NumberRegex.Match(mod);
            return m.Success && double.TryParse(m.Groups[1].Value, out double n) ? Math.Abs(n) : 0;
        }

        public static ParsedItemMetrics ScoreTrade2ItemMetrics(
            Trade2ListingItem item,
            string tradeCategory,
            Dictionary<string, double> weights,
            string preferredArmourDefenseOverride = null)
        {
            item ??= new Trade2ListingItem();
            tradeCategory ??= string.Empty;
            weights ??= new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            // Strict profile alignment when full BuildProfile weights are provided (>= 5 entries)
            bool strictProfileMode = weights.Count >= 5;

            int rarityMult = item.Rarity.Equals("Unique", StringComparison.OrdinalIgnoreCase) ? 3 :
                             item.Rarity.Equals("Rare", StringComparison.OrdinalIgnoreCase) ? 2 :
                             item.Rarity.Equals("Magic", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            double score = (rarityMult * 12.0) + (item.ItemLevel * 1.5) + item.ReqLevel;

            string catLow = tradeCategory.Trim().ToLowerInvariant();
            if (catLow.StartsWith("weapon.", StringComparison.Ordinal) ||
                catLow == "armour.focus" ||
                catLow == "armour.shield" ||
                catLow == "armour.quiver")
            {
                score += rarityMult >= 1 ? 90.0 : 30.0;
            }

            string defensePref = string.IsNullOrWhiteSpace(preferredArmourDefenseOverride)
                ? InferPreferredArmourDefense(weights)
                : preferredArmourDefenseOverride;
            score += ScoreArmourDefenseAligned(defensePref, item.BaseArmour, item.BaseEvasion, item.BaseEnergyShield);

            int spirit = catLow == "weapon.sceptre" ? 100 : 0;
            int fireRes = 0, coldRes = 0, lightRes = 0, chaosRes = 0;
            double moveSpeed = 0, flatModEs = 0, flatModArmour = 0, flatModEvasion = 0;
            double allSpell = 0, chaosSpell = 0, allAttack = 0, life = 0;
            double physDmg = 0, elemDmg = 0, attackSpeed = 0, critChance = 0;

            if (item.AllMods != null)
            {
                foreach (string mod in item.AllMods)
                {
                    if (string.IsNullOrWhiteSpace(mod)) continue;
                    string low = mod.ToLowerInvariant();
                    double val = ExtractModValue(mod);
                    if (val <= 0) continue;

                    if (low.Contains("level of all") && low.Contains("chaos"))
                    {
                        chaosSpell += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 45.0, "ChaosSpell", "GemLevel");
                    }
                    else if (low.Contains("level of all") && low.Contains("minion"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 45.0, "MinionSkill", "GemLevel");
                    }
                    else if (low.Contains("level of all") && low.Contains("projectile"))
                    {
                        allAttack += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 45.0, "ProjectileSkillGemLevel", "AllAttack", "GemLevel");
                    }
                    else if (low.Contains("level of all") && low.Contains("melee"))
                    {
                        allAttack += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 45.0, "MeleeSkillGemLevel", "AllAttack", "GemLevel");
                    }
                    else if (low.Contains("level of all") && low.Contains("attack"))
                    {
                        allAttack += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 45.0, "AllAttack", "GemLevel");
                    }
                    else if (low.Contains("level of all") && low.Contains("spell"))
                    {
                        allSpell += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 45.0, "AllSpell", "GemLevel");
                    }
                    else if (low.Contains("level of all") && low.Contains("skill"))
                    {
                        allSpell += val;
                        allAttack += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 45.0, "AllSpell", "AllAttack", "GemLevel");
                    }
                    else if (low.Contains("allies in your presence deal") && low.Contains("damage"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 2.5, "AlliesInPresenceDamage", "PresenceDamage");
                    }
                    else if (low.Contains("allies in your presence regenerate"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 15.0, "AlliesInPresenceLifeRegeneration", "LifeRegeneration");
                    }
                    else if (low.Contains("minion") || low.Contains("allies"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.5, "Minion");
                    }
                    else if (low.Contains("spirit") &&
                             !low.Contains("%") &&
                             !low.Contains("increased spirit") &&
                             !low.Contains("reservation efficiency") &&
                             !low.Contains("per spirit") &&
                             !low.Contains("maximum spirit"))
                    {
                        spirit += (int)val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 4.5, "Spirit");
                    }
                    else if (low.Contains("movement speed"))
                    {
                        moveSpeed += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 3.5, "MovementSpeed", "MovementVelocity");
                    }
                    else if (low.Contains("to all elemental resistances"))
                    {
                        fireRes += (int)val;
                        coldRes += (int)val;
                        lightRes += (int)val;
                        double wAllFallback = weights.TryGetValue("AllResist", out double wAll) ? wAll / 3.0 : 2.5;
                        double wf = weights.TryGetValue("FireResist", out double vF) ? vF : wAllFallback;
                        double wc = weights.TryGetValue("ColdResist", out double vC) ? vC : wAllFallback;
                        double wl = weights.TryGetValue("LightningResist", out double vL) ? vL : wAllFallback;
                        score += val * (wf + wc + wl);
                    }
                    else if (low.Contains("resistance"))
                    {
                        bool matchedEle = false;
                        if (low.Contains("fire"))
                        {
                            fireRes += (int)val;
                            score += val * GetProfileOrFallbackWeight(weights, strictProfileMode: false, 2.5, "FireResist");
                            matchedEle = true;
                        }
                        if (low.Contains("cold"))
                        {
                            coldRes += (int)val;
                            score += val * GetProfileOrFallbackWeight(weights, strictProfileMode: false, 2.5, "ColdResist");
                            matchedEle = true;
                        }
                        if (low.Contains("lightning"))
                        {
                            lightRes += (int)val;
                            score += val * GetProfileOrFallbackWeight(weights, strictProfileMode: false, 2.5, "LightningResist");
                            matchedEle = true;
                        }
                        if (low.Contains("chaos"))
                        {
                            chaosRes += (int)val;
                            score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 2.0, "ChaosResist");
                            matchedEle = true;
                        }
                        if (!matchedEle && !strictProfileMode)
                            score += val * 2.5;
                    }
                    else if (low.Contains("energy shield") &&
                             !low.Contains("recharge") &&
                             !low.Contains("delay") &&
                             !low.Contains("recovery") &&
                             !low.Contains("bypass") &&
                             !low.Contains("faster"))
                    {
                        if (!low.Contains("%"))
                            flatModEs += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "EnergyShield");
                    }
                    else if (low.Contains("armour") || low.Contains("evasion"))
                    {
                        if (low.Contains("armour") && !low.Contains("%"))
                            flatModArmour += val;
                        if (low.Contains("evasion") && !low.Contains("%"))
                            flatModEvasion += val;

                        if (low.Contains("armour") && low.Contains("evasion"))
                        {
                            score += val * Math.Max(
                                GetProfileOrFallbackWeight(weights, strictProfileMode, 0.8, "Armour"),
                                GetProfileOrFallbackWeight(weights, strictProfileMode, 0.8, "Evasion"));
                        }
                        else if (low.Contains("armour"))
                        {
                            score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.0, "Armour");
                        }
                        else
                        {
                            score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.0, "Evasion");
                        }
                    }
                    else if (low.Contains("maximum life"))
                    {
                        life += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.4, "Life");
                    }
                    else if (low.Contains("regenerate") && low.Contains("life"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.5, "LifeRegeneration");
                    }
                    else if (low.Contains("mana regeneration"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.5, "ManaRegeneration");
                    }
                    else if (low.Contains("attack speed"))
                    {
                        attackSpeed += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 2.0, "AttackSpeed");
                    }
                    else if (low.Contains("reload speed"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "ReloadSpeed");
                    }
                    else if (low.Contains("physical damage"))
                    {
                        physDmg += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 2.0, "PhysicalDamage");
                    }
                    else if (low.Contains("lightning damage"))
                    {
                        elemDmg += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "LightningDamage", "ElementalDamage");
                    }
                    else if (low.Contains("cold damage"))
                    {
                        elemDmg += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "ColdDamage", "ElementalDamage");
                    }
                    else if (low.Contains("fire damage"))
                    {
                        elemDmg += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "FireDamage", "ElementalDamage");
                    }
                    else if (low.Contains("elemental damage"))
                    {
                        elemDmg += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "ElementalDamage");
                    }
                    else if (low.Contains("area damage"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.5, "AreaDamage");
                    }
                    else if (low.Contains("stun buildup"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.5, "StunBuildup");
                    }
                    else if (low.Contains("critical damage bonus") || low.Contains("critical strike multiplier"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "CriticalStrikeMultiplier", "CriticalMultiplier");
                    }
                    else if (low.Contains("critical hit chance") || low.Contains("critical strike chance"))
                    {
                        critChance += val;
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "CriticalStrikeChance");
                    }
                    else if (low.Contains("chaos damage"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "ChaosDamage");
                    }
                    else if (low.Contains("damage over time"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 2.0, "DamageOverTime");
                    }
                    else if (low.Contains("cast speed"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.8, "CastSpeed");
                    }
                    else if (low.Contains("spell damage"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.5, "SpellDamage");
                    }
                    else if (low.Contains("intelligence"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 1.2, "Intelligence");
                    }
                    else if (low.Contains("strength"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 0.8, "Strength");
                    }
                    else if (low.Contains("dexterity"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 0.8, "Dexterity");
                    }
                    else if (low.Contains("maximum mana"))
                    {
                        score += val * GetProfileOrFallbackWeight(weights, strictProfileMode, 0.8, "Mana");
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
                Armour = Math.Max(item.BaseArmour, flatModArmour),
                Evasion = Math.Max(item.BaseEvasion, flatModEvasion),
                AllSpell = allSpell,
                ChaosSpell = chaosSpell,
                AllAttack = allAttack,
                PhysicalDamage = physDmg,
                ElementalDamage = elemDmg,
                AttackSpeed = attackSpeed,
                CriticalStrikeChance = critChance,
                Life = life
            };
        }
    }
}
