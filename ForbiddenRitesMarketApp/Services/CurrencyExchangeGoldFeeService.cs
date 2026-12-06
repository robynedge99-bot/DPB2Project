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

            return FeesByName.Value.TryGetValue(key, out perUnitFee) && perUnitFee > 0;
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
