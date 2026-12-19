using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// Fetches live PoE2 Currency Exchange rates from https://data.aurecueil.uk/poe2/current.json
    /// (zero-auth hourly R2 cache of GGG's public Currency Exchange API) to normalize Trade2 prices into Exalted Orbs,
    /// and persists a shared atomic LiveCurrencyRates.json snapshot for ForbiddenRitesBot.
    /// </summary>
    public sealed class EconomyRateService
    {
        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
        private readonly object _ratesLock = new();
        private readonly Dictionary<string, double> _exaltRates = new(StringComparer.OrdinalIgnoreCase)
        {
            ["exalted"] = 1.0,
            ["exalted orb"] = 1.0,
            ["divine"] = 380.0,
            ["divine orb"] = 380.0,
            ["chaos"] = 33.5,
            ["chaos orb"] = 33.5,
            ["regal"] = 1.2,
            ["regal orb"] = 1.2,
            ["alch"] = 1.5,
            ["orb of alchemy"] = 1.5,
            ["annul"] = 65.0,
            ["orb of annulment"] = 65.0,
            ["vaal"] = 8.0,
            ["vaal orb"] = 8.0,
            ["transmute"] = 0.08,
            ["orb of transmutation"] = 0.08,
            ["aug"] = 0.08,
            ["orb of augmentation"] = 0.08,
            ["chance"] = 10.0,
            ["orb of chance"] = 10.0,
            ["artificers"] = 3.0,
            ["artificer's orb"] = 3.0
        };

        private static readonly Dictionary<string, string[]> SlugAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["exalted"] = new[] { "exalted", "exalted orb" },
            ["divine"] = new[] { "divine", "divine orb" },
            ["chaos"] = new[] { "chaos", "chaos orb" },
            ["regal"] = new[] { "regal", "regal orb" },
            ["alch"] = new[] { "alch", "orb of alchemy" },
            ["annul"] = new[] { "annul", "orb of annulment" },
            ["vaal"] = new[] { "vaal", "vaal orb" },
            ["transmute"] = new[] { "transmute", "orb of transmutation" },
            ["aug"] = new[] { "aug", "orb of augmentation" },
            ["chance"] = new[] { "chance", "orb of chance" },
            ["artificers"] = new[] { "artificers", "artificer's orb" }
        };

        public DateTime LastUpdatedUtc { get; private set; } = DateTime.MinValue;
        public string ActiveLeague { get; private set; } = string.Empty;

        public double DivineToExaltRate => ToExaltedOrbs(1.0, "divine");
        public double ChaosToExaltRate => ToExaltedOrbs(1.0, "chaos");

        public Dictionary<string, double> GetRatesSnapshot()
        {
            lock (_ratesLock)
            {
                return new Dictionary<string, double>(_exaltRates, StringComparer.OrdinalIgnoreCase);
            }
        }

        public async Task RefreshAsync(string leagueName)
        {
            if (DateTime.UtcNow - LastUpdatedUtc < TimeSpan.FromMinutes(15) &&
                string.Equals(ActiveLeague, leagueName, StringComparison.OrdinalIgnoreCase))
                return;

            try
            {
                string json = await _http.GetStringAsync("https://data.aurecueil.uk/poe2/current.json");
                var root = JObject.Parse(json);
                var leagues = root["leagues"] as JObject;
                var leagueObj = leagues?[leagueName] as JObject
                             ?? leagues?.Properties().FirstOrDefault(p => p.Name.Equals(leagueName, StringComparison.OrdinalIgnoreCase))?.Value as JObject;

                if (leagueObj != null)
                {
                    var parsed = ParseAurecueilExaltRates(leagueObj);
                    if (parsed.Count > 0)
                    {
                        lock (_ratesLock)
                        {
                            foreach (var kvp in parsed)
                                _exaltRates[kvp.Key] = kvp.Value;
                        }

                        LastUpdatedUtc = DateTime.UtcNow;
                        ActiveLeague = leagueName;
                        TryPersistSharedCurrencyRates(leagueName, parsed);
                    }
                }
            }
            catch
            {
                // Keep fallback/cached rates if offline/unreachable
            }
        }

        /// <summary>
        /// Parses data.aurecueil.uk/poe2/current.json league payload where "c" is the currency slug array
        /// and "r" is a JArray of [idxA, idxB, ..., ts, bidW, bidH, sellW, sellH, volA, volB].
        /// </summary>
        public static Dictionary<string, double> ParseAurecueilExaltRates(JObject leagueObj)
        {
            var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (leagueObj == null)
                return result;

            if (leagueObj["c"] is not JArray cArr || leagueObj["r"] is not JArray pairs)
                return result;

            // Preserve positional indices in "c" so valid rows in "r" still map to the right currency index
            // even when malformed/null/non-string/whitespace entries appear in "c".
            var currencies = new List<string>(cArr.Count);
            bool hasAnyValidCurrency = false;
            foreach (JToken token in cArr)
            {
                if (token != null && token.Type == JTokenType.String)
                {
                    string slug = token.Value<string>()?.Trim();
                    if (!string.IsNullOrWhiteSpace(slug))
                    {
                        currencies.Add(slug);
                        hasAnyValidCurrency = true;
                        continue;
                    }
                }
                currencies.Add(string.Empty);
            }

            if (!hasAnyValidCurrency)
                return result;

            int exIdx = currencies.FindIndex(c => string.Equals(c, "exalted", StringComparison.OrdinalIgnoreCase));
            int divIdx = currencies.FindIndex(c => string.Equals(c, "divine", StringComparison.OrdinalIgnoreCase));
            if (exIdx < 0)
                return result;

            result["exalted"] = 1.0;
            result["exalted orb"] = 1.0;

            void StoreCurrencyRate(string slug, double exRate)
            {
                if (string.IsNullOrWhiteSpace(slug) || exRate <= 0 || double.IsNaN(exRate) || double.IsInfinity(exRate))
                    return;

                double rounded = Math.Round(exRate, 4);
                result[slug] = rounded;
                string spaced = slug.Replace('-', ' ');
                result[spaced] = rounded;

                if (SlugAliases.TryGetValue(slug, out var aliases))
                {
                    foreach (string alias in aliases)
                        result[alias] = rounded;
                }
            }

            static bool TryParseInt(JToken token, out int value)
            {
                value = -1;
                if (token == null)
                    return false;

                switch (token.Type)
                {
                    case JTokenType.Integer:
                        long lv = token.Value<long>();
                        if (lv < int.MinValue || lv > int.MaxValue)
                            return false;
                        value = (int)lv;
                        return true;
                    case JTokenType.Float:
                        double dv = token.Value<double>();
                        if (double.IsNaN(dv) || double.IsInfinity(dv) || dv < int.MinValue || dv > int.MaxValue || dv != Math.Truncate(dv))
                            return false;
                        value = (int)dv;
                        return true;
                    case JTokenType.String:
                        string s = token.Value<string>();
                        return !string.IsNullOrWhiteSpace(s)
                            && int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
                    default:
                        return false;
                }
            }

            static bool TryParseDouble(JToken token, out double value)
            {
                value = 0;
                if (token == null)
                    return false;

                switch (token.Type)
                {
                    case JTokenType.Integer:
                    case JTokenType.Float:
                        value = token.Value<double>();
                        return !double.IsNaN(value) && !double.IsInfinity(value);
                    case JTokenType.String:
                        string s = token.Value<string>();
                        return !string.IsNullOrWhiteSpace(s)
                            && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                            && !double.IsNaN(value) && !double.IsInfinity(value);
                    default:
                        return false;
                }
            }

            static double ComputePairRateBPerA(JArray row)
            {
                if (row.Count >= 10)
                {
                    if (TryParseDouble(row[8], out double volA) && TryParseDouble(row[9], out double volB) &&
                        volA > 0 && volB > 0)
                    {
                        return volB / volA;
                    }
                }

                if (row.Count >= 8)
                {
                    double bidW = TryParseDouble(row[4], out double bw) ? bw : 0;
                    double bidH = TryParseDouble(row[5], out double bh) ? bh : 0;
                    double sellW = TryParseDouble(row[6], out double sw) ? sw : 0;
                    double sellH = TryParseDouble(row[7], out double sh) ? sh : 0;
                    double bid = (bidW > 0 && bidH > 0) ? (bidH / bidW) : 0;
                    double ask = (sellW > 0 && sellH > 0) ? (sellH / sellW) : 0;
                    if (bid > 0 && ask > 0) return (bid + ask) * 0.5;
                    if (bid > 0) return bid;
                    if (ask > 0) return ask;
                }

                return 0;
            }

            // Pass 1: Direct pairs against Exalted
            var divRows = new List<JArray>();
            foreach (JToken rToken in pairs)
            {
                if (rToken is not JArray rowArr || rowArr.Count < 8)
                    continue;

                if (!TryParseInt(rowArr[0], out int idxA) || !TryParseInt(rowArr[1], out int idxB))
                    continue;
                if (idxA == idxB || idxA < 0 || idxA >= currencies.Count || idxB < 0 || idxB >= currencies.Count)
                    continue;

                if (idxA == exIdx || idxB == exIdx)
                {
                    double bPerA = ComputePairRateBPerA(rowArr);
                    if (bPerA <= 0 || double.IsNaN(bPerA) || double.IsInfinity(bPerA))
                        continue;

                    if (idxB == exIdx)
                        StoreCurrencyRate(currencies[idxA], bPerA);
                    else
                        StoreCurrencyRate(currencies[idxB], 1.0 / bPerA);
                }
                else if (divIdx >= 0 && (idxA == divIdx || idxB == divIdx))
                {
                    divRows.Add(rowArr);
                }
            }

            // Pass 2: 2-hop cross rate via Divine for currencies without direct Exalted pairs
            if (result.TryGetValue("divine", out double divInEx) && divInEx > 0)
            {
                foreach (JArray rowArr in divRows)
                {
                    if (!TryParseInt(rowArr[0], out int idxA) || !TryParseInt(rowArr[1], out int idxB))
                        continue;
                    if (idxA == idxB || idxA < 0 || idxA >= currencies.Count || idxB < 0 || idxB >= currencies.Count)
                        continue;

                    double bPerA = ComputePairRateBPerA(rowArr);
                    if (bPerA <= 0 || double.IsNaN(bPerA) || double.IsInfinity(bPerA))
                        continue;

                    string otherSlug = idxB == divIdx ? currencies[idxA] : currencies[idxB];
                    if (string.IsNullOrWhiteSpace(otherSlug) || result.ContainsKey(otherSlug))
                        continue;

                    double inDiv = idxB == divIdx ? bPerA : (1.0 / bPerA);
                    StoreCurrencyRate(otherSlug, inDiv * divInEx);
                }
            }

            return result;
        }

        private static void TryPersistSharedCurrencyRates(string leagueName, Dictionary<string, double> rates)
        {
            try
            {
                string baseDir = AppContext.BaseDirectory;
                var dir = new DirectoryInfo(baseDir);
                while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DPB2_Live")))
                    dir = dir.Parent;

                if (dir == null)
                    return;

                string pluginDir = Path.Combine(dir.FullName, "DPB2_Live", "Plugins", "ForbiddenRitesBot");
                Directory.CreateDirectory(pluginDir);
                string targetPath = Path.Combine(pluginDir, "LiveCurrencyRates.json");
                string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";

                var payload = new
                {
                    UpdatedAtUtc = DateTime.UtcNow,
                    Source = "data.aurecueil.uk",
                    League = leagueName,
                    ExaltRates = rates
                };

                File.WriteAllText(tempPath, JsonConvert.SerializeObject(payload, Formatting.Indented), Encoding.UTF8);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
            {
                // Best-effort shared cache write
            }
        }

        public double ToExaltedOrbs(double amount, string currency)
        {
            if (amount <= 0) return 0;
            if (string.IsNullOrWhiteSpace(currency)) return amount;

            string key = currency.Trim().ToLowerInvariant();
            lock (_ratesLock)
            {
                if (_exaltRates.TryGetValue(key, out double rate))
                    return amount * rate;

                if (key.Contains("divine") && _exaltRates.TryGetValue("divine", out double divRate)) return amount * divRate;
                if (key.Contains("chaos") && _exaltRates.TryGetValue("chaos", out double chaosRate)) return amount * chaosRate;
                if (key.Contains("annul") && _exaltRates.TryGetValue("annul", out double annulRate)) return amount * annulRate;
                if (key.Contains("regal") && _exaltRates.TryGetValue("regal", out double regalRate)) return amount * regalRate;
                if (key.Contains("alch") && _exaltRates.TryGetValue("alch", out double alchRate)) return amount * alchRate;
                if (key.Contains("vaal") && _exaltRates.TryGetValue("vaal", out double vaalRate)) return amount * vaalRate;
                if (key.Contains("chance") && _exaltRates.TryGetValue("chance", out double chanceRate)) return amount * chanceRate;
            }
            return amount;
        }
    }
}
