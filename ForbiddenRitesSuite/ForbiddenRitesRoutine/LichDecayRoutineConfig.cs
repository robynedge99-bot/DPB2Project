using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using log4net;
using DreamPoeBot.Loki.Common;
using Newtonsoft.Json;

namespace ForbiddenRitesSuite.Routine
{
    public sealed class LichDecayRoutineConfig
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly object _sync = new object();
        private static LichDecayRoutineConfig _current;

        public const string ConfigFileName = "LichDecayRoutineConfig.json";

        public List<string> SoulExtractionAliases { get; set; } = new List<string> { "Soul Extraction" };

        public int SoulExtractionMinCharLevel { get; set; } = 41;

        public List<string> DecayAuraSubstrings { get; set; } = new List<string>
        {
            "decay"
        };

        public List<string> DecaySupportAliases { get; set; } = new List<string> { "Decay" };

        public float EnergyShieldEscapePercent { get; set; } = 55f;

        public float BlinkTriggerEsPercent { get; set; } = 40f;

        public float ProximalIntangibilityMinDist { get; set; } = 10f;

        public float ProximalIntangibilityMaxDist { get; set; } = 14f;

        public List<string> BeamHazardAuras { get; set; } = new List<string>
        {
            "twilightsorceror_fire_beam_damage",
            "searing_bond_in_beam",
            "seawitch_lightning_beam"
        };

        public bool BossBeelineSuppressNormalEffigy { get; set; } = true;

        public static LichDecayRoutineConfig Current
        {
            get
            {
                if (_current != null)
                    return _current;
                lock (_sync)
                {
                    if (_current == null)
                        _current = LoadDefault();
                    return _current;
                }
            }
        }

        public static string ResolveDefaultConfigPath()
        {
            string asmDir = null;
            try
            {
                string loc = typeof(LichDecayRoutineConfig).Assembly.Location;
                if (!string.IsNullOrWhiteSpace(loc))
                    asmDir = Path.GetDirectoryName(loc);
            }
            catch { }

            if (!string.IsNullOrWhiteSpace(asmDir))
            {
                string besideDll = Path.Combine(asmDir, ConfigFileName);
                if (File.Exists(besideDll))
                    return besideDll;
            }

            string baseDir = AppContext.BaseDirectory ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                string inBase = Path.Combine(baseDir, ConfigFileName);
                if (File.Exists(inBase))
                    return inBase;

                string inPlugin = Path.Combine(baseDir, "Plugins", "ForbiddenRitesRoutine", ConfigFileName);
                if (File.Exists(inPlugin))
                    return inPlugin;
            }

            return !string.IsNullOrWhiteSpace(asmDir)
                ? Path.Combine(asmDir, ConfigFileName)
                : Path.Combine(baseDir, ConfigFileName);
        }

        public static LichDecayRoutineConfig LoadDefault()
        {
            string path = ResolveDefaultConfigPath();
            return LoadFromFile(path);
        }

        public static LichDecayRoutineConfig LoadFromFile(string path)
        {
            var cfg = new LichDecayRoutineConfig();
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var parsed = JsonConvert.DeserializeObject<LichDecayRoutineConfig>(json);
                        if (parsed != null)
                            cfg = parsed;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[LichDecayRoutineConfig] Failed to load '{0}': {1}. Using defaults.", path, ex.Message);
            }

            cfg.Normalize();
            return cfg;
        }

        public static LichDecayRoutineConfig Reload()
        {
            lock (_sync)
            {
                _current = LoadDefault();
                return _current;
            }
        }

        public static void SetCurrentForTesting(LichDecayRoutineConfig config)
        {
            lock (_sync)
            {
                if (config == null)
                {
                    _current = null;
                    return;
                }
                config.Normalize();
                _current = config;
            }
        }

        public void Normalize()
        {
            SoulExtractionAliases = CleanList(SoulExtractionAliases, new[] { "Soul Extraction" });
            SoulExtractionMinCharLevel = Math.Clamp(SoulExtractionMinCharLevel <= 0 ? 41 : SoulExtractionMinCharLevel, 1, 100);
            DecayAuraSubstrings = CleanList(DecayAuraSubstrings, new[] { "decay" });
            DecaySupportAliases = CleanList(DecaySupportAliases, new[] { "Decay" });
            EnergyShieldEscapePercent = Math.Clamp(EnergyShieldEscapePercent <= 0f ? 55f : EnergyShieldEscapePercent, 5f, 95f);
            BlinkTriggerEsPercent = Math.Clamp(BlinkTriggerEsPercent <= 0f ? 40f : BlinkTriggerEsPercent, 5f, EnergyShieldEscapePercent);
            ProximalIntangibilityMinDist = Math.Clamp(ProximalIntangibilityMinDist <= 0f ? 10f : ProximalIntangibilityMinDist, 4f, 20f);
            ProximalIntangibilityMaxDist = Math.Clamp(ProximalIntangibilityMaxDist <= 0f ? 14f : ProximalIntangibilityMaxDist, ProximalIntangibilityMinDist + 1f, 28f);
            BeamHazardAuras = CleanList(BeamHazardAuras, new[]
            {
                "twilightsorceror_fire_beam_damage",
                "searing_bond_in_beam",
                "seawitch_lightning_beam"
            });
        }

        public bool Validate(out IReadOnlyList<string> errors)
        {
            var errList = new List<string>();

            if (SoulExtractionAliases == null || SoulExtractionAliases.Count == 0 || SoulExtractionAliases.All(string.IsNullOrWhiteSpace))
                errList.Add("SoulExtractionAliases must contain at least one non-empty alias.");

            if (SoulExtractionMinCharLevel < 1 || SoulExtractionMinCharLevel > 100)
                errList.Add($"SoulExtractionMinCharLevel ({SoulExtractionMinCharLevel}) must be between 1 and 100.");

            if (DecayAuraSubstrings == null || DecayAuraSubstrings.Count == 0 || DecayAuraSubstrings.All(string.IsNullOrWhiteSpace))
                errList.Add("DecayAuraSubstrings must contain at least one non-empty substring.");

            if (DecaySupportAliases == null || DecaySupportAliases.Count == 0 || DecaySupportAliases.All(string.IsNullOrWhiteSpace))
                errList.Add("DecaySupportAliases must contain at least one non-empty alias.");

            if (float.IsNaN(EnergyShieldEscapePercent) || EnergyShieldEscapePercent < 5f || EnergyShieldEscapePercent > 95f)
                errList.Add($"EnergyShieldEscapePercent ({EnergyShieldEscapePercent}) must be between 5 and 95.");

            if (float.IsNaN(BlinkTriggerEsPercent) || BlinkTriggerEsPercent < 5f || BlinkTriggerEsPercent > EnergyShieldEscapePercent)
                errList.Add($"BlinkTriggerEsPercent ({BlinkTriggerEsPercent}) must be between 5 and EnergyShieldEscapePercent ({EnergyShieldEscapePercent}).");

            if (float.IsNaN(ProximalIntangibilityMinDist) || ProximalIntangibilityMinDist < 4f || ProximalIntangibilityMinDist > 20f)
                errList.Add($"ProximalIntangibilityMinDist ({ProximalIntangibilityMinDist}) must be between 4 and 20.");

            if (float.IsNaN(ProximalIntangibilityMaxDist) || ProximalIntangibilityMaxDist < ProximalIntangibilityMinDist + 1f || ProximalIntangibilityMaxDist > 28f)
                errList.Add($"ProximalIntangibilityMaxDist ({ProximalIntangibilityMaxDist}) must be between ProximalIntangibilityMinDist + 1 ({ProximalIntangibilityMinDist + 1f}) and 28.");

            if (BeamHazardAuras == null || BeamHazardAuras.Any(string.IsNullOrWhiteSpace))
                errList.Add("BeamHazardAuras must be non-null and contain no empty entries.");

            errors = errList;
            return errList.Count == 0;
        }

        private static List<string> CleanList(List<string> source, string[] fallback)
        {
            var cleaned = source?
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (cleaned == null || cleaned.Count == 0)
                return new List<string>(fallback);

            return cleaned;
        }

        public bool IsSoulExtractionName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;

            string compactValue = value.Replace(" ", string.Empty, StringComparison.OrdinalIgnoreCase);
            foreach (string alias in SoulExtractionAliases)
            {
                if (string.IsNullOrWhiteSpace(alias))
                    continue;
                if (value.Contains(alias, StringComparison.OrdinalIgnoreCase))
                    return true;
                string compactAlias = alias.Replace(" ", string.Empty, StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(compactAlias) &&
                    compactValue.Contains(compactAlias, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool IsDecaySupportName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;

            string trimmed = value.Trim();

            // Distinguish "Decay" support from "Decaying Hex" curse support.
            if (trimmed.Contains("Decaying Hex", StringComparison.OrdinalIgnoreCase))
                return false;

            foreach (string alias in DecaySupportAliases)
            {
                if (string.IsNullOrWhiteSpace(alias))
                    continue;
                string trimmedAlias = alias.Trim();
                if (trimmed.Equals(trimmedAlias, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals(trimmedAlias + " Support", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith(trimmedAlias + " ", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool IsDecayAura(string auraName)
        {
            if (string.IsNullOrWhiteSpace(auraName))
                return false;
            foreach (string sub in DecayAuraSubstrings)
            {
                if (!string.IsNullOrWhiteSpace(sub) &&
                    auraName.Contains(sub, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool IsBeamHazardAura(string auraName)
        {
            if (string.IsNullOrWhiteSpace(auraName))
                return false;
            foreach (string sub in BeamHazardAuras)
            {
                if (!string.IsNullOrWhiteSpace(sub) &&
                    auraName.Contains(sub, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
