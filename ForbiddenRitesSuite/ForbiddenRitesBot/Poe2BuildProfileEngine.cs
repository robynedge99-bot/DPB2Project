using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using log4net;
using Newtonsoft.Json;

namespace ForbiddenRitesSuite.Bot
{
    public sealed class BuildProfileStage
    {
        public string StageName { get; set; } = "Campaign";
        public int MinLevel { get; set; } = 1;
        public int MaxLevel { get; set; } = 100;
        public bool RequiresChaosInoculation { get; set; }
        public int TargetMinEnergyShieldForCI { get; set; }
        public List<string> TargetUniques { get; set; } = new List<string>();
        public List<string> PreferredWeaponClasses { get; set; } = new List<string>();
        public string PreferredArmourDefense { get; set; } = "EnergyShield";
        public Dictionary<string, Dictionary<string, double>> SlotMinGates { get; set; } = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, double> StatWeights { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class BuildProfileDocument
    {
        public string ProfileName { get; set; } = string.Empty;
        public string Class { get; set; } = string.Empty;
        public string Ascendancy { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<string> PassiveTargetNotables { get; set; } = new List<string>();
        public List<string> ExcludedPassives { get; set; } = new List<string>();
        public List<ushort> ExcludedPassiveGraphIds { get; set; } = new List<ushort>();
        public List<BuildProfileStage> Stages { get; set; } = new List<BuildProfileStage>();
    }

    /// <summary>
    /// Loads stage-aware BuildProfile JSONs (exported from PathOfBuilding-PoE2 or curated templates)
    /// and computes dynamic Weighted Sum item scores for the active character progression stage.
    /// </summary>
    public static class Poe2BuildProfileEngine
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static string _loadedProfileName = string.Empty;
        private static BuildProfileDocument _loadedProfile;
        private static DateTime _lastLoadAttemptUtc = DateTime.MinValue;

        public static BuildProfileDocument GetActiveProfile(ForbiddenRitesSettings settings)
        {
            if (settings == null || !settings.AutoLoadBuildProfile)
                return null;

            string targetName = string.IsNullOrWhiteSpace(settings.ActiveBuildProfileName)
                ? "Witch_ED_Contagion_Lich_1_0"
                : settings.ActiveBuildProfileName.Trim();

            if (_loadedProfile != null && string.Equals(_loadedProfileName, targetName, StringComparison.OrdinalIgnoreCase))
                return _loadedProfile;

            if ((DateTime.UtcNow - _lastLoadAttemptUtc).TotalSeconds < 10 && string.Equals(_loadedProfileName, targetName, StringComparison.OrdinalIgnoreCase))
                return _loadedProfile;

            _lastLoadAttemptUtc = DateTime.UtcNow;
            _loadedProfileName = targetName;

            string fileName = targetName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? targetName : targetName + ".json";
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidatePaths =
            {
                Path.Combine(baseDir, "Plugins", "ForbiddenRitesBot", "BuildProfiles", fileName),
                Path.Combine(baseDir, "BuildProfiles", fileName),
                Path.Combine(Directory.GetCurrentDirectory(), "BuildProfiles", fileName),
                Path.Combine(Directory.GetCurrentDirectory(), "Plugins", "ForbiddenRitesBot", "BuildProfiles", fileName),
                WorkspacePathResolver.CombineWorkspace("BuildProfiles", fileName)
            };

            foreach (string path in candidatePaths)
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                try
                {
                    if (!File.Exists(path)) continue;
                    string json = File.ReadAllText(path);
                    var doc = JsonConvert.DeserializeObject<BuildProfileDocument>(json);
                    if (doc != null && doc.Stages != null && doc.Stages.Count > 0)
                    {
                        _loadedProfile = doc;
                        Log.InfoFormat("[Poe2BuildProfileEngine] Loaded BuildProfile '{0}' ({1} stages) from '{2}'.",
                            doc.ProfileName, doc.Stages.Count, path);
                        return _loadedProfile;
                    }
                }
                catch (Exception ex)
                {
                    Log.WarnFormat("[Poe2BuildProfileEngine] Failed loading '{0}': {1}", path, ex.Message);
                }
            }

            return null;
        }

        public static BuildProfileStage GetActiveStage(ForbiddenRitesSettings settings)
        {
            var profile = GetActiveProfile(settings);
            if (profile == null || profile.Stages == null || profile.Stages.Count == 0)
                return null;

            if (!settings.EnableStageAwareProgression)
                return profile.Stages.LastOrDefault();

            int charLevel = 1;
            bool isCI = false;
            int maxEs = 0;

            try
            {
                if (LokiPoe.IsInGame && LokiPoe.Me != null)
                {
                    charLevel = Math.Max(1, LokiPoe.Me.Level);
                    isCI = LokiPoe.Me.MaxHealth == 1 && LokiPoe.Me.EnergyShieldMax > 100;
                    maxEs = LokiPoe.Me.EnergyShieldMax;
                }
            }
            catch { }

            BuildProfileStage best = profile.Stages[0];
            foreach (var stage in profile.Stages)
            {
                if (charLevel < stage.MinLevel)
                    continue;

                if (stage.RequiresChaosInoculation && !isCI && (stage.TargetMinEnergyShieldForCI <= 0 || maxEs < stage.TargetMinEnergyShieldForCI))
                    continue;

                if (charLevel <= stage.MaxLevel || !stage.RequiresChaosInoculation)
                    best = stage;
            }

            return best;
        }

        public static bool IsTargetUnique(string uniqueName, ForbiddenRitesSettings settings)
        {
            if (string.IsNullOrWhiteSpace(uniqueName))
                return false;

            var stage = GetActiveStage(settings);
            if (stage?.TargetUniques == null)
                return false;

            return stage.TargetUniques.Any(u => string.Equals(u, uniqueName.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public static bool TryScoreItem(Item item, ForbiddenRitesSettings settings, out double score)
        {
            score = 0.0;
            if (item == null || !item.IsValid)
                return false;

            var stage = GetActiveStage(settings);
            if (stage == null || stage.StatWeights == null || stage.StatWeights.Count == 0)
                return false;

            score = ((int)item.Rarity * 12.0) + (item.ItemLevel * 1.5) + item.RequiredLevel;

            if (item.Rarity == Rarity.Unique && IsTargetUnique(item.Name, settings))
                score += 180.0;

            if (!string.IsNullOrEmpty(item.Class) && stage.PreferredWeaponClasses != null &&
                stage.PreferredWeaponClasses.Any(wc => item.Class.Contains(wc, StringComparison.OrdinalIgnoreCase)))
            {
                score += item.Rarity >= Rarity.Magic ? 90.0 : 30.0;
            }

            try
            {
                if (string.Equals(stage.PreferredArmourDefense, "Evasion", StringComparison.OrdinalIgnoreCase))
                {
                    score += item.BaseEvasion * 0.45 + item.BaseEnergyShield * 0.20 + item.ArmorValue * 0.10;
                }
                else if (string.Equals(stage.PreferredArmourDefense, "Armour", StringComparison.OrdinalIgnoreCase))
                {
                    score += item.ArmorValue * 0.45 + item.BaseEnergyShield * 0.15 + item.BaseEvasion * 0.10;
                }
                else
                {
                    score += item.BaseEnergyShield * 0.45 + item.ArmorValue * 0.12 + item.BaseEvasion * 0.10;
                }
            }
            catch { }

            try
            {
                var stats = item.Stats;
                if (stats != null)
                {
                    foreach (var kvp in stats)
                    {
                        string kName = kvp.Key.ToString();
                        int rawVal = kvp.Value;
                        if (rawVal <= 0) continue;

                        double normVal = Poe2LootTriageEngine.NormalizeStatValue(kName, rawVal);
                        double bestWeight = 0.0;

                        foreach (var wKvp in stage.StatWeights)
                        {
                            if (kName.Contains(wKvp.Key, StringComparison.OrdinalIgnoreCase))
                            {
                                if (Math.Abs(wKvp.Value) > Math.Abs(bestWeight))
                                    bestWeight = wKvp.Value;
                            }
                        }

                        if (Math.Abs(bestWeight) > 0.0001)
                            score += normVal * bestWeight;
                    }
                }
            }
            catch { }

            return true;
        }

        private static Dictionary<string, double> ResolveMatchingSlotMinGates(string slotName, string itemClass, BuildProfileStage stage)
        {
            if (stage?.SlotMinGates == null || stage.SlotMinGates.Count == 0)
                return null;

            if (!string.IsNullOrWhiteSpace(slotName) && stage.SlotMinGates.TryGetValue(slotName.Trim(), out var exactSlotGates))
                return exactSlotGates;

            string cls = itemClass?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(cls))
            {
                if (cls.Contains("Body Armour", StringComparison.OrdinalIgnoreCase) || cls.Contains("BodyArmour", StringComparison.OrdinalIgnoreCase))
                {
                    if (stage.SlotMinGates.TryGetValue("BodyArmour", out var g)) return g;
                    if (stage.SlotMinGates.TryGetValue("Body Armour", out g)) return g;
                    if (stage.SlotMinGates.TryGetValue("Chest", out g)) return g;
                }
                if (cls.Contains("Boots", StringComparison.OrdinalIgnoreCase) && stage.SlotMinGates.TryGetValue("Boots", out var bg))
                    return bg;
                if (cls.Contains("Gloves", StringComparison.OrdinalIgnoreCase) && stage.SlotMinGates.TryGetValue("Gloves", out var gg))
                    return gg;
                if (cls.Contains("Helmet", StringComparison.OrdinalIgnoreCase))
                {
                    if (stage.SlotMinGates.TryGetValue("Helmet", out var g)) return g;
                    if (stage.SlotMinGates.TryGetValue("Head", out g)) return g;
                }
                if (cls.Contains("Belt", StringComparison.OrdinalIgnoreCase) && stage.SlotMinGates.TryGetValue("Belt", out var bltg))
                    return bltg;
                if (cls.Contains("Amulet", StringComparison.OrdinalIgnoreCase))
                {
                    if (stage.SlotMinGates.TryGetValue("Amulet", out var g)) return g;
                    if (stage.SlotMinGates.TryGetValue("Neck", out g)) return g;
                }
                if (cls.Contains("Ring", StringComparison.OrdinalIgnoreCase) && stage.SlotMinGates.TryGetValue("Ring", out var rg))
                    return rg;
                if (cls.Contains("Wand", StringComparison.OrdinalIgnoreCase) && stage.SlotMinGates.TryGetValue("Wand", out var wg))
                    return wg;
                if (cls.Contains("Focus", StringComparison.OrdinalIgnoreCase) && stage.SlotMinGates.TryGetValue("Focus", out var fg))
                    return fg;
                if (cls.Contains("Sceptre", StringComparison.OrdinalIgnoreCase) && stage.SlotMinGates.TryGetValue("Sceptre", out var sg))
                    return sg;
                if (cls.Contains("Staff", StringComparison.OrdinalIgnoreCase) && stage.SlotMinGates.TryGetValue("Staff", out var stg))
                    return stg;
                if (cls.Contains("Shield", StringComparison.OrdinalIgnoreCase) && stage.SlotMinGates.TryGetValue("Shield", out var shg))
                    return shg;
            }

            string sn = slotName?.Trim() ?? string.Empty;
            if (sn.Equals("Chest", StringComparison.OrdinalIgnoreCase) || sn.Equals("BodyArmour", StringComparison.OrdinalIgnoreCase))
            {
                if (stage.SlotMinGates.TryGetValue("BodyArmour", out var g)) return g;
                if (stage.SlotMinGates.TryGetValue("Body Armour", out g)) return g;
                if (stage.SlotMinGates.TryGetValue("Chest", out g)) return g;
            }
            if (sn.Equals("Head", StringComparison.OrdinalIgnoreCase) || sn.Equals("Helmet", StringComparison.OrdinalIgnoreCase))
            {
                if (stage.SlotMinGates.TryGetValue("Helmet", out var g)) return g;
                if (stage.SlotMinGates.TryGetValue("Head", out g)) return g;
            }
            if (sn.Equals("Neck", StringComparison.OrdinalIgnoreCase) || sn.Equals("Amulet", StringComparison.OrdinalIgnoreCase))
            {
                if (stage.SlotMinGates.TryGetValue("Amulet", out var g)) return g;
                if (stage.SlotMinGates.TryGetValue("Neck", out g)) return g;
            }
            if (sn.Equals("LeftRing", StringComparison.OrdinalIgnoreCase) || sn.Equals("RightRing", StringComparison.OrdinalIgnoreCase))
            {
                if (stage.SlotMinGates.TryGetValue("Ring", out var g)) return g;
            }

            return null;
        }

        private static Dictionary<string, double> ExtractSlotGateMetrics(Item item)
        {
            var metrics = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (item == null || !item.IsValid)
                return metrics;

            double baseEs = 0.0;
            try { baseEs = Math.Max(0, item.BaseEnergyShield); } catch { }

            double totalEs = baseEs;
            double energyShieldValue = 0.0;
            try
            {
                if (LokiPoe.IsInGame)
                {
                    energyShieldValue = Math.Max(0, item.EnergyShieldValue);
                    if (energyShieldValue > totalEs)
                        totalEs = energyShieldValue;
                }
            }
            catch { }

            double localBaseEs = 0.0;
            double localEsPct = 0.0;
            double flatMaxEs = 0.0;
            double moveSpeed = 0.0;
            double allSpell = 0.0;
            double chaosSpell = 0.0;

            try
            {
                var stats = item.Stats;
                if (stats != null)
                {
                    foreach (var kvp in stats)
                    {
                        if (kvp.Value <= 0) continue;
                        string k = kvp.Key.ToString();
                        double val = Poe2LootTriageEngine.NormalizeStatValue(k, kvp.Value);

                        if (metrics.TryGetValue(k, out double existing))
                            metrics[k] = existing + val;
                        else
                            metrics[k] = val;

                        if (k.Contains("MovementVelocity", StringComparison.OrdinalIgnoreCase) ||
                            k.Contains("MovementSpeed", StringComparison.OrdinalIgnoreCase) ||
                            k.Contains("MoveSpeed", StringComparison.OrdinalIgnoreCase))
                        {
                            moveSpeed += val;
                        }
                        else if (k.Contains("ChaosSpell", StringComparison.OrdinalIgnoreCase))
                        {
                            chaosSpell += val;
                        }
                        else if (k.Contains("AllSpell", StringComparison.OrdinalIgnoreCase) ||
                                 k.Contains("SpellSkillGemLevel", StringComparison.OrdinalIgnoreCase) ||
                                 k.Contains("AllSkillGemLevel", StringComparison.OrdinalIgnoreCase))
                        {
                            allSpell += val;
                        }
                        else if (k.Contains("LocalEnergyShieldPosPct", StringComparison.OrdinalIgnoreCase) ||
                                 k.Contains("LocalIncreasedEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                                 k.Contains("LocalArmourAndEnergyShieldPosPct", StringComparison.OrdinalIgnoreCase) ||
                                 k.Contains("LocalEvasionAndEnergyShieldPosPct", StringComparison.OrdinalIgnoreCase) ||
                                 k.Contains("LocalArmourAndEvasionAndEnergyShieldPosPct", StringComparison.OrdinalIgnoreCase))
                        {
                            localEsPct += val;
                        }
                        else if (k.Contains("LocalBaseEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                                 k.Equals("LocalEnergyShield", StringComparison.OrdinalIgnoreCase))
                        {
                            localBaseEs += val;
                        }
                        else if (k.Equals("MaximumEnergyShield", StringComparison.OrdinalIgnoreCase) ||
                                 (k.Contains("EnergyShield", StringComparison.OrdinalIgnoreCase) &&
                                  !k.Contains("Pct", StringComparison.OrdinalIgnoreCase) &&
                                  !k.Contains("Regen", StringComparison.OrdinalIgnoreCase) &&
                                  !k.Contains("Recharge", StringComparison.OrdinalIgnoreCase) &&
                                  !k.Contains("Delay", StringComparison.OrdinalIgnoreCase) &&
                                  !k.Contains("Recovery", StringComparison.OrdinalIgnoreCase) &&
                                  !k.Contains("Bypass", StringComparison.OrdinalIgnoreCase) &&
                                  !k.Contains("Faster", StringComparison.OrdinalIgnoreCase)))
                        {
                            flatMaxEs += val;
                        }
                    }
                }
            }
            catch { }

            if (energyShieldValue <= 0.0)
            {
                double scaledEs = (baseEs + localBaseEs) * (1.0 + Math.Max(0.0, localEsPct) / 100.0);
                totalEs = Math.Max(totalEs, Math.Max(scaledEs, flatMaxEs));
            }

            metrics["EnergyShield"] = totalEs;
            metrics["MovementSpeed"] = moveSpeed;
            metrics["MovementVelocity"] = moveSpeed;
            metrics["AllSpell"] = allSpell + chaosSpell;
            metrics["ChaosSpell"] = chaosSpell;
            return metrics;
        }

        private static double ResolveMetricValue(IReadOnlyDictionary<string, double> metrics, string gateKey)
        {
            if (metrics == null || string.IsNullOrWhiteSpace(gateKey))
                return 0.0;

            if (metrics.TryGetValue(gateKey, out double exact))
                return exact;

            if (gateKey.Equals("MovementSpeed", StringComparison.OrdinalIgnoreCase) ||
                gateKey.Equals("MovementVelocity", StringComparison.OrdinalIgnoreCase))
            {
                double sum = 0.0;
                foreach (var kv in metrics)
                {
                    if (kv.Key.Contains("MovementVelocity", StringComparison.OrdinalIgnoreCase) ||
                        kv.Key.Contains("MovementSpeed", StringComparison.OrdinalIgnoreCase) ||
                        kv.Key.Contains("MoveSpeed", StringComparison.OrdinalIgnoreCase))
                    {
                        sum += kv.Value;
                    }
                }
                return sum;
            }

            if (gateKey.Equals("AllSpell", StringComparison.OrdinalIgnoreCase))
            {
                double sum = 0.0;
                foreach (var kv in metrics)
                {
                    if (kv.Key.Contains("AllSpell", StringComparison.OrdinalIgnoreCase) ||
                        kv.Key.Contains("ChaosSpell", StringComparison.OrdinalIgnoreCase) ||
                        kv.Key.Contains("SpellSkillGemLevel", StringComparison.OrdinalIgnoreCase) ||
                        kv.Key.Contains("AllSkillGemLevel", StringComparison.OrdinalIgnoreCase))
                    {
                        sum += kv.Value;
                    }
                }
                return sum;
            }

            double best = 0.0;
            foreach (var kv in metrics)
            {
                if (kv.Key.Contains(gateKey, StringComparison.OrdinalIgnoreCase))
                    best += kv.Value;
            }
            return best;
        }

        public static bool MeetsStageSlotMinGates(
            string slotName,
            string itemClass,
            IReadOnlyDictionary<string, double> itemStats,
            BuildProfileStage stage,
            out string failReason)
        {
            failReason = string.Empty;
            var slotGates = ResolveMatchingSlotMinGates(slotName, itemClass, stage);
            if (slotGates == null || slotGates.Count == 0)
                return true;

            foreach (var gate in slotGates)
            {
                if (gate.Value <= 0.0)
                    continue;

                double actual = ResolveMetricValue(itemStats, gate.Key);
                if (actual + 0.0001 < gate.Value)
                {
                    failReason = $"{gate.Key} {actual:F0} < {gate.Value:F0} (stage '{stage.StageName}')";
                    return false;
                }
            }

            return true;
        }

        public static bool MeetsStageSlotMinGates(Item item, string slotName, BuildProfileStage stage, out string failReason)
        {
            failReason = string.Empty;
            if (stage == null || stage.SlotMinGates == null || stage.SlotMinGates.Count == 0)
                return true;

            if (item == null || !item.IsValid)
            {
                failReason = "Invalid item.";
                return false;
            }

            string itemClass = string.Empty;
            try { itemClass = item.Class ?? string.Empty; } catch { }

            var metrics = ExtractSlotGateMetrics(item);
            return MeetsStageSlotMinGates(slotName, itemClass, metrics, stage, out failReason);
        }

        public static bool IsSlotMinGateImprovementOrEqual(Item candidate, Item equipped, string slotName, BuildProfileStage stage, out bool candidatePasses, out bool equippedPasses, out string failReason)
        {
            failReason = string.Empty;
            candidatePasses = MeetsStageSlotMinGates(candidate, slotName, stage, out string candFail);
            equippedPasses = equipped == null || !equipped.IsValid || MeetsStageSlotMinGates(equipped, slotName, stage, out _);

            if (equipped == null || !equipped.IsValid)
            {
                candidatePasses = true;
                return true;
            }

            if (equippedPasses && !candidatePasses)
            {
                failReason = candFail;
                return false;
            }

            if (!equippedPasses && !candidatePasses)
            {
                string candCls = string.Empty;
                try { candCls = candidate?.Class ?? string.Empty; } catch { }
                var slotGates = ResolveMatchingSlotMinGates(slotName, candCls, stage);
                if (slotGates != null && slotGates.Count > 0)
                {
                    var candMetrics = ExtractSlotGateMetrics(candidate);
                    var eqMetrics = ExtractSlotGateMetrics(equipped);
                    foreach (var gate in slotGates)
                    {
                        if (gate.Value <= 0.0) continue;
                        double eqVal = Math.Min(gate.Value, ResolveMetricValue(eqMetrics, gate.Key));
                        double candVal = Math.Min(gate.Value, ResolveMetricValue(candMetrics, gate.Key));
                        if (candVal + 0.0001 < eqVal)
                        {
                            failReason = $"{gate.Key} regresses ({candVal:F0} < {eqVal:F0} toward {gate.Value:F0})";
                            return false;
                        }
                    }
                }
            }

            return true;
        }
    }
}
