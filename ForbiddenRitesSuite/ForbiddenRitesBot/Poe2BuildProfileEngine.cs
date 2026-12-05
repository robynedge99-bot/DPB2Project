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
                ? "Witch_ED_Contagion_Lich"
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
                if (charLevel < stage.MinLevel || charLevel > stage.MaxLevel)
                    continue;

                if (stage.RequiresChaosInoculation && !isCI && (stage.TargetMinEnergyShieldForCI <= 0 || maxEs < stage.TargetMinEnergyShieldForCI))
                    continue;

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
    }
}
