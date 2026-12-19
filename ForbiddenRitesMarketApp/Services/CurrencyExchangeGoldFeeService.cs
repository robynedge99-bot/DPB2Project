using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// Looks up exact per-unit Faustus/Alva Currency Exchange gold fees sourced from poe2db.tw (CurrencyExchange.datc64).
    /// Gold fees apply strictly per unit of the received item.
    /// </summary>
    public static class CurrencyExchangeGoldFeeService
    {
        private static readonly Lazy<Dictionary<string, int>> FeesByName = new(LoadFees);

        private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["exalted"] = "Exalted Orb",
            ["exalt"] = "Exalted Orb",
            ["ex"] = "Exalted Orb",
            ["divine"] = "Divine Orb",
            ["div"] = "Divine Orb",
            ["chaos"] = "Chaos Orb",
            ["c"] = "Chaos Orb",
            ["alch"] = "Orb of Alchemy",
            ["alchemy"] = "Orb of Alchemy",
            ["regal"] = "Regal Orb",
            ["vaal"] = "Vaal Orb",
            ["annul"] = "Orb of Annulment",
            ["chance"] = "Orb of Chance",
            ["mirror"] = "Mirror of Kalandra"
        };

        public static bool TryGetPerUnitGoldFee(string currencyName, out int perUnitFee)
        {
            perUnitFee = 0;
            if (string.IsNullOrWhiteSpace(currencyName))
                return false;

            string key = currencyName.Trim();
            if (Aliases.TryGetValue(key, out string canonical))
                key = canonical;

            if (FeesByName.Value.TryGetValue(key, out perUnitFee) && perUnitFee > 0)
                return true;

            // Normalize hyphenated data.aurecueil.uk slugs (e.g., "orb-of-alchemy" -> "Orb of Alchemy", "greater-exalted-orb" -> "Greater Exalted Orb")
            if (key.Contains('-'))
            {
                string dehyphen = key.Replace('-', ' ').Trim();
                if (Aliases.TryGetValue(dehyphen, out string canonSlug))
                    dehyphen = canonSlug;
                if (FeesByName.Value.TryGetValue(dehyphen, out perUnitFee) && perUnitFee > 0)
                    return true;
            }

            // Try stripping spaces/hyphens fallback
            string collapsed = key.Replace("-", "").Replace(" ", "");
            foreach (var kv in FeesByName.Value)
            {
                if (string.Equals(kv.Key.Replace("-", "").Replace(" ", ""), collapsed, StringComparison.OrdinalIgnoreCase) && kv.Value > 0)
                {
                    perUnitFee = kv.Value;
                    return true;
                }
            }
            return false;
        }

        private static Dictionary<string, int> LoadFees()
        {
            var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string[] candidates =
            {
                Path.Combine(AppContext.BaseDirectory, "Data", "CurrencyExchangeGoldFees.json"),
                Path.Combine(Directory.GetCurrentDirectory(), "Data", "CurrencyExchangeGoldFees.json"),
                Path.Combine(Directory.GetCurrentDirectory(), "ForbiddenRitesMarketApp", "Data", "CurrencyExchangeGoldFees.json")
            };

            foreach (string path in candidates)
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    var loaded = JsonConvert.DeserializeObject<Dictionary<string, int>>(File.ReadAllText(path));
                    if (loaded != null && loaded.Count > 0)
                    {
                        foreach (var kv in loaded)
                        {
                            if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value > 0)
                                dict[kv.Key.Trim()] = kv.Value;
                        }
                        break;
                    }
                }
                catch { }
            }

            return dict;
        }
    }
}
