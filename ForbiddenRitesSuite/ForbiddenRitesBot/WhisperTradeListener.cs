using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    public sealed class TradeWhisperRequest
    {
        public string BuyerName { get; set; } = string.Empty;
        public string ItemName { get; set; } = string.Empty;
        public double ListedAmount { get; set; }
        public string CurrencyRaw { get; set; } = string.Empty;
        public string CanonicalCurrency { get; set; } = string.Empty;
        public string League { get; set; } = string.Empty;
        public string StashTabName { get; set; } = string.Empty;
        public int Left { get; set; }
        public int Top { get; set; }
        public double EstimatedExaltValue { get; set; }
        public string RawMessage { get; set; } = string.Empty;
        public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public static class WhisperTradeListener
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly object SyncLock = new object();
        private static readonly HashSet<ulong> SeenMessageHashes = new HashSet<ulong>();
        private static readonly Queue<TradeWhisperRequest> PendingRequests = new Queue<TradeWhisperRequest>();
        private static readonly Random Rng = new Random();
        private static int _nextIndexToRead = -1;

        // Variant 1: with league -> Hi, I would like to buy your <item> listed for <amount> <currency> in <league> (stash tab "<tab>"; position: left <X>, top <Y>)
        private static readonly Regex TradeWhisperWithLeagueRegex = new Regex(
            @"^(?:@(?:From|To)\s+(?:<[^>]+>\s+)?(?<sender>[^:]+):\s*)?Hi,\s+I(?:'d|\s+would)\s+like\s+to\s+buy\s+your\s+(?<item>.+?)\s+listed\s+for\s+(?<amount>\d+(?:\.\d+)?)\s+(?<currency>.+?)\s+in\s+(?<league>.+?)\s*\(stash\s+tab\s+""(?<tab>[^""]+)"";\s*position:\s*left\s+(?<left>\d+),\s*top\s+(?<top>\d+)\)(?:\s+.*)?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Variant 2: league-less -> Hi, I would like to buy your <item> listed for <amount> <currency> in stash tab "<tab>" (stash position: left <X>, top <Y>)
        private static readonly Regex TradeWhisperLeaguelessRegex = new Regex(
            @"^(?:@(?:From|To)\s+(?:<[^>]+>\s+)?(?<sender>[^:]+):\s*)?Hi,\s+I(?:'d|\s+would)\s+like\s+to\s+buy\s+your\s+(?<item>.+?)\s+listed\s+for\s+(?<amount>\d+(?:\.\d+)?)\s+(?<currency>.+?)\s+in\s+stash\s+tab\s+""(?<tab>[^""]+)""\s*\(stash\s+position:\s*left\s+(?<left>\d+),\s*top\s+(?<top>\d+)\)(?:\s+.*)?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly string[] AckWaitReplies =
        {
            "sec, finishing this pack ({0}s)",
            "one sec, portaling out ({0}s)",
            "moment, wrapping up map ({0}s)",
            "give me ~{0}s, omw to ho",
            "sec just clearing a mob, {0}s"
        };

        private static readonly string[] BusyOrUnsafeReplies =
        {
            "in a boss fight rn, give me a min",
            "mid-trial atm, can trade right after",
            "1-portal map, can't leave right now sry",
            "busy in a fight atm, 1 min"
        };

        private static readonly string[] ThankYouReplies =
        {
            "ty",
            "t4t",
            "tyvm",
            "thanks, gl!",
            "ty, ss"
        };

        private static readonly string[] PriceMismatchReplies =
        {
            "sry that's listed higher",
            "wrong price in whisper sry",
            "price doesn't match tab, sry"
        };

        public static void Reset()
        {
            lock (SyncLock)
            {
                SeenMessageHashes.Clear();
                PendingRequests.Clear();
                _nextIndexToRead = -1;
                try
                {
                    var messages = LokiPoe.IsInGame ? LokiPoe.InGameState.ChatPanel.Messages : null;
                    if (messages != null)
                    {
                        foreach (var m in messages)
                        {
                            if (m != null)
                                SeenMessageHashes.Add(m.MessageHash);
                        }
                        _nextIndexToRead = messages.Count;
                    }
                }
                catch
                {
                    _nextIndexToRead = -1;
                }
            }
        }

        public static int PendingCount
        {
            get
            {
                lock (SyncLock)
                    return PendingRequests.Count;
            }
        }

        public static bool TryDequeue(out TradeWhisperRequest request)
        {
            lock (SyncLock)
            {
                if (PendingRequests.Count > 0)
                {
                    request = PendingRequests.Dequeue();
                    return true;
                }
            }
            request = null;
            return false;
        }

        public static void RequeueFront(TradeWhisperRequest request)
        {
            if (request == null)
                return;

            lock (SyncLock)
            {
                var existing = PendingRequests.ToList();
                PendingRequests.Clear();
                PendingRequests.Enqueue(request);
                foreach (var item in existing)
                    PendingRequests.Enqueue(item);
            }
        }

        public static void PollWhispers()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return;

            List<LokiPoe.InGameState.ChatPanel.ChatEntry> messages;
            try
            {
                messages = LokiPoe.InGameState.ChatPanel.Messages;
            }
            catch
            {
                return;
            }

            if (messages == null)
                return;

            string myName = string.Empty;
            try { myName = LokiPoe.Me.Name ?? string.Empty; } catch { }

            lock (SyncLock)
            {
                if (_nextIndexToRead < 0)
                {
                    foreach (var existing in messages)
                    {
                        if (existing != null)
                            SeenMessageHashes.Add(existing.MessageHash);
                    }
                    _nextIndexToRead = messages.Count;
                    return;
                }

                int startIndex = _nextIndexToRead;
                if (startIndex > messages.Count)
                {
                    startIndex = 0;
                }
                else if (startIndex == messages.Count && messages.Count > 0)
                {
                    // Handle fixed-capacity chat ring-buffer eviction where Count stays constant
                    // while old messages drop from index 0 and new messages append at the tail.
                    var tail = messages[messages.Count - 1];
                    if (tail != null && !SeenMessageHashes.Contains(tail.MessageHash))
                        startIndex = 0;
                }

                for (int i = startIndex; i < messages.Count; i++)
                {
                    var msg = messages[i];
                    if (msg == null)
                        continue;

                    if (!SeenMessageHashes.Add(msg.MessageHash))
                        continue;

                    if (msg.MessageType != LokiPoe.InGameState.ChatPanel.MessageType.Whisper)
                        continue;

                    string remoteName = msg.RemoteName ?? string.Empty;
                    string body = msg.Message ?? string.Empty;

                    if (!string.IsNullOrEmpty(myName) &&
                        string.Equals(remoteName.Trim(), myName.Trim(), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (body.StartsWith("@To ", StringComparison.OrdinalIgnoreCase))
                        continue;

                    Log.InfoFormat("[WhisperTradeListener] Live whisper from '{0}' (Flag1={1}, Flag2={2}): {3}",
                        remoteName, msg.Flag1, msg.Flag2, body);

                    if (!TryParseTradeWhisper(remoteName, body, out var req))
                        continue;

                    req.EstimatedExaltValue = EstimateWhisperExaltValue(req.ListedAmount, req.CanonicalCurrency);
                    int minEx = ForbiddenRitesSettings.Instance.TradeSellerMinValueEx;
                    if (req.EstimatedExaltValue < minEx)
                    {
                        Log.InfoFormat("[WhisperTradeListener] Ignoring trade whisper from '{0}' for '{1}' ({2} {3} ~= {4:F1} Ex < MinValue={5} Ex).",
                            req.BuyerName, req.ItemName, req.ListedAmount, req.CanonicalCurrency, req.EstimatedExaltValue, minEx);
                        continue;
                    }

                    PendingRequests.Enqueue(req);
                    Log.InfoFormat("[WhisperTradeListener] Enqueued trade request: Buyer='{0}', Item='{1}', Price={2} {3} (~{4:F1} Ex), Tab='{5}' ({6},{7}).",
                        req.BuyerName, req.ItemName, req.ListedAmount, req.CanonicalCurrency, req.EstimatedExaltValue,
                        req.StashTabName, req.Left, req.Top);
                }

                _nextIndexToRead = messages.Count;
            }
        }

        public static bool TryParseTradeWhisper(string remoteName, string messageText, out TradeWhisperRequest request)
        {
            request = null;
            if (string.IsNullOrWhiteSpace(messageText))
                return false;

            string trimmed = messageText.Trim();
            if (trimmed.StartsWith("@To ", StringComparison.OrdinalIgnoreCase))
                return false;

            Match m = TradeWhisperLeaguelessRegex.Match(trimmed);
            bool hasLeague = false;
            if (!m.Success)
            {
                m = TradeWhisperWithLeagueRegex.Match(trimmed);
                hasLeague = m.Success;
            }

            if (!m.Success)
                return false;

            string sender = m.Groups["sender"].Success && !string.IsNullOrWhiteSpace(m.Groups["sender"].Value)
                ? m.Groups["sender"].Value.Trim()
                : (remoteName ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(sender))
                return false;

            if (!double.TryParse(m.Groups["amount"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double amount) || amount <= 0)
                return false;

            if (!int.TryParse(m.Groups["left"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int left) || left < 1)
                return false;

            if (!int.TryParse(m.Groups["top"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int top) || top < 1)
                return false;

            string currencyRaw = m.Groups["currency"].Value.Trim();
            string canonicalCurrency = NormalizeTradeCurrencyName(currencyRaw);

            request = new TradeWhisperRequest
            {
                BuyerName = sender,
                ItemName = m.Groups["item"].Value.Trim(),
                ListedAmount = amount,
                CurrencyRaw = currencyRaw,
                CanonicalCurrency = canonicalCurrency,
                League = hasLeague ? m.Groups["league"].Value.Trim() : string.Empty,
                StashTabName = m.Groups["tab"].Value.Trim(),
                Left = left,
                Top = top,
                EstimatedExaltValue = EstimateWhisperExaltValue(amount, canonicalCurrency),
                RawMessage = trimmed,
                ReceivedAtUtc = DateTime.UtcNow
            };
            return true;
        }

        public static string NormalizeTradeCurrencyName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            string s = raw.Trim().ToLowerInvariant();
            return s switch
            {
                "exalt" or "exalts" or "exalted" or "exalted orb" or "exalted orbs" or "ex" => "Exalted Orb",
                "divine" or "divines" or "div" or "divine orb" or "divine orbs" => "Divine Orb",
                "chaos" or "chaos orb" or "chaos orbs" or "c" => "Chaos Orb",
                "regal" or "regals" or "regal orb" or "regal orbs" => "Regal Orb",
                "alchemy" or "alch" or "alchs" or "orb of alchemy" => "Orb of Alchemy",
                "vaal" or "vaals" or "vaal orb" or "vaal orbs" => "Vaal Orb",
                "annul" or "annuls" or "annulment" or "orb of annulment" => "Orb of Annulment",
                "chance" or "chances" or "orb of chance" => "Orb of Chance",
                "mirror" or "mirrors" or "mirror of kalandra" => "Mirror of Kalandra",
                "greater exalted orb" => "Greater Exalted Orb",
                "perfect exalted orb" => "Perfect Exalted Orb",
                "greater chaos orb" => "Greater Chaos Orb",
                "perfect chaos orb" => "Perfect Chaos Orb",
                _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s)
            };
        }

        public static double EstimateWhisperExaltValue(double amount, string canonicalCurrency)
        {
            if (amount <= 0)
                return 0.0;

            if (string.Equals(canonicalCurrency, "Exalted Orb", StringComparison.OrdinalIgnoreCase))
                return amount;

            if (string.Equals(canonicalCurrency, "Divine Orb", StringComparison.OrdinalIgnoreCase))
                return amount * Poe2AutoCraftingEngine.GetCurrencyExaltRate("Divine Orb", 380.0);

            if (string.Equals(canonicalCurrency, "Chaos Orb", StringComparison.OrdinalIgnoreCase))
                return amount * Poe2AutoCraftingEngine.GetCurrencyExaltRate("Chaos Orb", 33.5);

            if (string.Equals(canonicalCurrency, "Mirror of Kalandra", StringComparison.OrdinalIgnoreCase))
                return amount * Poe2AutoCraftingEngine.GetCurrencyExaltRate("Mirror of Kalandra", 250000.0);

            double rate = Poe2AutoCraftingEngine.GetCurrencyExaltRate(canonicalCurrency, 1.0);
            return amount * Math.Max(0.1, rate);
        }

        public static string PickNaturalAckReply(int roughEtaSeconds = 15)
        {
            int eta = Math.Clamp(roughEtaSeconds + Rng.Next(-3, 6), 8, 45);
            string template = AckWaitReplies[Rng.Next(AckWaitReplies.Length)];
            return string.Format(CultureInfo.InvariantCulture, template, eta);
        }

        public static string PickNaturalBusyReply() => BusyOrUnsafeReplies[Rng.Next(BusyOrUnsafeReplies.Length)];
        public static string PickNaturalThankYouReply() => ThankYouReplies[Rng.Next(ThankYouReplies.Length)];
        public static string PickNaturalPriceMismatchReply() => PriceMismatchReplies[Rng.Next(PriceMismatchReplies.Length)];

        public static async Task<bool> SendWhisperAsync(string buyer, string message)
        {
            if (string.IsNullOrWhiteSpace(buyer) || string.IsNullOrWhiteSpace(message))
                return false;

            if (!LokiPoe.IsInGame || LokiPoe.Me == null || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            await Coroutine.Sleep(Rng.Next(220, 620));
            return await SendChatLineWithRetryAsync($"@{buyer.Trim()} {message.Trim()}");
        }

        public static async Task<bool> SendChatCommandAsync(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return false;

            if (!LokiPoe.IsInGame || LokiPoe.Me == null || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            await Coroutine.Sleep(Rng.Next(180, 420));
            return await SendChatLineWithRetryAsync(command.Trim());
        }

        private static async Task<bool> SendChatLineWithRetryAsync(string line)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || !LokiPoe.ProcessHookManager.IsEnabled)
                    return false;

                var res = LokiPoe.InGameState.ChatPanel.Chat(line, true, true);
                if (res == LokiPoe.InGameState.ChatResult.None)
                    return true;

                Log.WarnFormat("[WhisperTradeListener] ChatPanel.Chat('{0}') returned {1} (attempt {2}).",
                    line, res, attempt + 1);

                if (res == LokiPoe.InGameState.ChatResult.UiNotOpen ||
                    res == LokiPoe.InGameState.ChatResult.BlockingWindowPresent)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                              LokiPoe.InGameState.RewardUi.IsOpened ||
                              LokiPoe.InGameState.AtlasUi.IsOpened,
                        200, 1, "WhisperTradeListener.ChatRetry");

                    if (!LokiPoe.InGameState.ChatPanel.IsOpened)
                    {
                        LokiPoe.InGameState.ChatPanel.ToggleChat(true);
                        await Coroutine.Sleep(Rng.Next(180, 320));
                    }
                }
                else
                {
                    await Coroutine.Sleep(Rng.Next(200, 400));
                }
            }

            return false;
        }
    }
}
