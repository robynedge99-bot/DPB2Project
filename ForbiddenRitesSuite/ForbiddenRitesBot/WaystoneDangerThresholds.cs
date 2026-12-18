using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ForbiddenRitesSuite.Bot
{
    public enum WaystoneDangerLevel
    {
        Safe = 0,
        Warning = 1,
        Dangerous = 2
    }

    public sealed class WaystoneThresholdRule
    {
        public string ModSubstring { get; init; } = string.Empty;
        public double? WarnAt { get; init; }
        public double? DangerAt { get; init; }
        public bool HigherIsWorse { get; init; } = true;
    }

    /// <summary>
    /// Evaluates Waystone modifier text against numeric WarnAt / DangerAt thresholds
    /// (pattern inspired by MIT-licensed IgorBabayan/exile-lens MapModifierAnalyzer).
    /// </summary>
    public static class WaystoneDangerThresholds
    {
        private static readonly Regex FirstNumberRegex = new(@"[-+]?\d+(?:\.\d+)?", RegexOptions.Compiled);

        private static readonly List<WaystoneThresholdRule> DefaultRules = new()
        {
            new() { ModSubstring = "cannot regenerate", WarnAt = null, DangerAt = 0, HigherIsWorse = true },
            new() { ModSubstring = "no regeneration", WarnAt = null, DangerAt = 0, HigherIsWorse = true },
            new() { ModSubstring = "maximum player resistances", WarnAt = 8, DangerAt = 12, HigherIsWorse = true },
            new() { ModSubstring = "critical strike chance", WarnAt = 200, DangerAt = 350, HigherIsWorse = true },
            new() { ModSubstring = "less recovery rate", WarnAt = 40, DangerAt = 60, HigherIsWorse = true },
            new() { ModSubstring = "elemental weakness", WarnAt = 0, DangerAt = null, HigherIsWorse = true },
            new() { ModSubstring = "penetrate", WarnAt = 5, DangerAt = 10, HigherIsWorse = true },
            new() { ModSubstring = "mana siphon", WarnAt = null, DangerAt = 0, HigherIsWorse = true },
            new() { ModSubstring = "manasiphon", WarnAt = null, DangerAt = 0, HigherIsWorse = true },
            new() { ModSubstring = "deal no damage", WarnAt = null, DangerAt = 0, HigherIsWorse = true },
            new() { ModSubstring = "dealnodamage", WarnAt = null, DangerAt = 0, HigherIsWorse = true },
            new() { ModSubstring = "marked for death", WarnAt = null, DangerAt = 0, HigherIsWorse = true },
            new() { ModSubstring = "markedfordeath", WarnAt = null, DangerAt = 0, HigherIsWorse = true },
            new() { ModSubstring = "grasping vine", WarnAt = null, DangerAt = 0, HigherIsWorse = true },
            new() { ModSubstring = "graspingvine", WarnAt = null, DangerAt = 0, HigherIsWorse = true }
        };

        public static IReadOnlyList<WaystoneThresholdRule> GetDefaultRules() => DefaultRules;

        public static WaystoneDangerLevel EvaluateModText(string modText, IReadOnlyList<WaystoneThresholdRule> customRules = null)
        {
            if (string.IsNullOrWhiteSpace(modText))
                return WaystoneDangerLevel.Safe;

            var rules = customRules ?? DefaultRules;
            var highest = WaystoneDangerLevel.Safe;

            foreach (var rule in rules)
            {
                if (string.IsNullOrWhiteSpace(rule.ModSubstring))
                    continue;

                if (modText.IndexOf(rule.ModSubstring, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                double? val = ExtractPrimaryAbsValue(modText);
                var level = EvaluateRule(rule, val);
                if (level > highest)
                    highest = level;
            }

            return highest;
        }

        private static WaystoneDangerLevel EvaluateRule(WaystoneThresholdRule rule, double? value)
        {
            if (!value.HasValue)
            {
                return rule.DangerAt.HasValue && rule.DangerAt.Value == 0
                    ? WaystoneDangerLevel.Dangerous
                    : (rule.WarnAt.HasValue ? WaystoneDangerLevel.Warning : WaystoneDangerLevel.Safe);
            }

            double v = value.Value;
            if (rule.DangerAt.HasValue)
            {
                bool isDanger = rule.HigherIsWorse ? v >= rule.DangerAt.Value : v <= rule.DangerAt.Value;
                if (isDanger) return WaystoneDangerLevel.Dangerous;
            }

            if (rule.WarnAt.HasValue)
            {
                bool isWarn = rule.HigherIsWorse ? v >= rule.WarnAt.Value : v <= rule.WarnAt.Value;
                if (isWarn) return WaystoneDangerLevel.Warning;
            }

            return WaystoneDangerLevel.Safe;
        }

        private static double? ExtractPrimaryAbsValue(string text)
        {
            var m = FirstNumberRegex.Match(text);
            if (!m.Success) return null;
            return double.TryParse(m.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsed)
                ? Math.Abs(parsed)
                : null;
        }
    }
}
