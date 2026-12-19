using System.Net.Http.Headers;

namespace ForbiddenRitesMarketApp.Services
{
    /// <summary>
    /// GGG /api/trade2/* multi-policy sliding-window rate limiter.
    /// Parses X-Rate-Limit-Policy, X-Rate-Limit-Ip(-State), and X-Rate-Limit-Account(-State),
    /// maintaining per-hit sliding-window timestamps and reserving a 2-hit safety buffer on
    /// MaxHits >= 5 windows (1-hit on smaller windows) to absorb edge-server phantom hits.
    /// </summary>
    public sealed class Trade2RateLimiter
    {
        private sealed class WindowBucket
        {
            public string RuleScope { get; set; } = string.Empty;
            public int MaxHits { get; set; }
            public int WindowSeconds { get; set; }
            public int ServerHits { get; set; }
            public int ActivePenaltySeconds { get; set; }
            public DateTime UpdatedUtc { get; set; }
            public Queue<DateTime> HitTimestampsUtc { get; } = new();
        }

        private readonly object _lock = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> _policyGates = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<WindowBucket>> _policies = new(StringComparer.OrdinalIgnoreCase);
        private DateTime _blockedUntilUtc = DateTime.MinValue;
        private DateTime _lastRequestUtc = DateTime.MinValue;
        private int _consecutive429s;
        private const double MinSpacingSeconds = 1.8;

        public bool IsRateLimited
        {
            get
            {
                lock (_lock)
                {
                    return _blockedUntilUtc > DateTime.UtcNow;
                }
            }
        }

        public double GetBlockedRemainingSeconds()
        {
            lock (_lock)
            {
                var rem = (_blockedUntilUtc - DateTime.UtcNow).TotalSeconds;
                return rem > 0 ? Math.Round(rem, 1) : 0.0;
            }
        }

        public async Task WaitTurnAsync(string policyKey, CancellationToken ct = default)
        {
            bool acquired = await TryAcquireTurnAsync(policyKey, TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
            if (!acquired)
                throw new TimeoutException($"Timed out waiting for Trade2 rate-limit turn ({policyKey}).");
        }

        public async Task<bool> TryAcquireTurnAsync(string policyKey, TimeSpan maxWait, CancellationToken ct = default)
        {
            var deadline = DateTime.UtcNow + maxWait;
            var gate = _policyGates.GetOrAdd(string.IsNullOrWhiteSpace(policyKey) ? "default" : policyKey, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    TimeSpan delay = TimeSpan.Zero;

                    lock (_lock)
                    {
                        var now = DateTime.UtcNow;
                        if (_lastRequestUtc != DateTime.MinValue)
                        {
                            double sinceLast = (now - _lastRequestUtc).TotalSeconds;
                            if (sinceLast < MinSpacingSeconds)
                                delay = TimeSpan.FromSeconds(MinSpacingSeconds - sinceLast);
                        }

                        if (_blockedUntilUtc > now)
                        {
                            var bDelay = _blockedUntilUtc - now;
                            if (bDelay > delay) delay = bDelay;
                        }
                        else if (_policies.TryGetValue(policyKey, out var buckets))
                        {
                            foreach (var b in buckets)
                            {
                                double sinceUpdate = (now - b.UpdatedUtc).TotalSeconds;
                                if (b.ActivePenaltySeconds > 0 && sinceUpdate < b.ActivePenaltySeconds)
                                {
                                    var d = TimeSpan.FromSeconds(b.ActivePenaltySeconds - sinceUpdate + 0.25);
                                    if (d > delay) delay = d;
                                    continue;
                                }

                                PruneExpiredHits(b, now);
                                int buffer = b.MaxHits >= 5 ? 2 : 1;
                                int safeCeiling = Math.Max(1, b.MaxHits - buffer);

                                int serverHitsValid = sinceUpdate < b.WindowSeconds ? b.ServerHits : 0;
                                int effectiveHits = Math.Max(serverHitsValid, b.HitTimestampsUtc.Count);

                                if (effectiveHits >= safeCeiling)
                                {
                                    double waitSec;
                                    if (b.HitTimestampsUtc.Count > 0)
                                    {
                                        // Wait until enough oldest hits age out of the sliding window to drop below safeCeiling
                                        var hitsList = b.HitTimestampsUtc.ToList();
                                        int hitsToExpire = Math.Max(1, effectiveHits - safeCeiling + 1);
                                        int idx = Math.Min(hitsList.Count - 1, hitsToExpire - 1);
                                        double ageSec = (now - hitsList[idx]).TotalSeconds;
                                        waitSec = Math.Max(0.25, b.WindowSeconds - ageSec + 0.25);
                                    }
                                    else
                                    {
                                        waitSec = Math.Max(0.5, b.WindowSeconds - sinceUpdate + 0.25);
                                    }

                                    var d = TimeSpan.FromSeconds(waitSec);
                                    if (d > delay) delay = d;
                                }
                            }
                        }

                        if (delay <= TimeSpan.Zero)
                        {
                            _lastRequestUtc = now;
                            if (!_policies.TryGetValue(policyKey, out var activeBuckets))
                            {
                                // Track initial burst timestamp even before the first response headers arrive.
                                activeBuckets = new List<WindowBucket>
                                {
                                    new()
                                    {
                                        RuleScope = "Bootstrap",
                                        MaxHits = 5,
                                        WindowSeconds = 10,
                                        ServerHits = 0,
                                        ActivePenaltySeconds = 0,
                                        UpdatedUtc = now
                                    }
                                };
                                _policies[policyKey] = activeBuckets;
                            }
                            foreach (var b in activeBuckets)
                                b.HitTimestampsUtc.Enqueue(now);
                            return true;
                        }

                        if (now + delay > deadline)
                            return false;
                    }

                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                gate.Release();
            }
        }

        public void RecordResponse(string defaultPolicy, HttpResponseHeaders headers, int statusCode)
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                string policy = defaultPolicy;
                if (headers.TryGetValues("X-Rate-Limit-Policy", out var pVals))
                    policy = pVals.FirstOrDefault() ?? defaultPolicy;

                if (statusCode == 429)
                {
                    _consecutive429s++;
                    TimeSpan retryDelay = TimeSpan.FromSeconds(Math.Min(120, 15 * Math.Pow(2, _consecutive429s - 1)));
                    if (headers.RetryAfter?.Delta is TimeSpan retryDelta && retryDelta > TimeSpan.Zero)
                    {
                        if (retryDelta > retryDelay)
                            retryDelay = retryDelta;
                    }
                    else if (headers.RetryAfter?.Date is DateTimeOffset retryDate)
                    {
                        var dateDelta = retryDate.UtcDateTime - now;
                        if (dateDelta > retryDelay)
                            retryDelay = dateDelta;
                    }

                    var until = now.Add(retryDelay).AddSeconds(0.5);
                    if (until > _blockedUntilUtc)
                        _blockedUntilUtc = until;
                }
                else if (statusCode >= 200 && statusCode < 300)
                {
                    _consecutive429s = 0;
                }

                _policies.TryGetValue(policy, out var existing);
                var merged = new List<WindowBucket>();
                ParseRulePair(headers, "IP", "X-Rate-Limit-Ip", "X-Rate-Limit-Ip-State", now, existing, merged);
                ParseRulePair(headers, "Account", "X-Rate-Limit-Account", "X-Rate-Limit-Account-State", now, existing, merged);

                if (merged.Count > 0)
                    _policies[policy] = merged;
            }
        }

        private static void PruneExpiredHits(WindowBucket b, DateTime now)
        {
            double expiry = b.WindowSeconds + 0.5;
            while (b.HitTimestampsUtc.Count > 0 && (now - b.HitTimestampsUtc.Peek()).TotalSeconds >= expiry)
                b.HitTimestampsUtc.Dequeue();
        }

        private static void ParseRulePair(
            HttpResponseHeaders headers,
            string scope,
            string ruleHeader,
            string stateHeader,
            DateTime now,
            List<WindowBucket> existingBuckets,
            List<WindowBucket> dest)
        {
            if (!headers.TryGetValues(ruleHeader, out var rVals) || !headers.TryGetValues(stateHeader, out var sVals))
                return;

            var rules = (rVals.FirstOrDefault() ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            var states = (sVals.FirstOrDefault() ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < Math.Min(rules.Length, states.Length); i++)
            {
                var rParts = rules[i].Split(':');
                var sParts = states[i].Split(':');
                if (rParts.Length >= 2 && sParts.Length >= 3 &&
                    int.TryParse(rParts[0], out int maxHits) &&
                    int.TryParse(rParts[1], out int winSec) &&
                    int.TryParse(sParts[0], out int curHits) &&
                    int.TryParse(sParts[2], out int penaltySec))
                {
                    var bucket = new WindowBucket
                    {
                        RuleScope = scope,
                        MaxHits = maxHits,
                        WindowSeconds = winSec,
                        ServerHits = curHits,
                        ActivePenaltySeconds = penaltySec,
                        UpdatedUtc = now
                    };

                    var prior = existingBuckets?.FirstOrDefault(e =>
                        string.Equals(e.RuleScope, scope, StringComparison.OrdinalIgnoreCase) &&
                        e.MaxHits == maxHits &&
                        e.WindowSeconds == winSec);

                    if (prior != null)
                    {
                        PruneExpiredHits(prior, now);
                        foreach (var ts in prior.HitTimestampsUtc)
                            bucket.HitTimestampsUtc.Enqueue(ts);
                    }
                    else
                    {
                        for (int h = 0; h < Math.Min(curHits, maxHits); h++)
                            bucket.HitTimestampsUtc.Enqueue(now);
                    }

                    dest.Add(bucket);
                }
            }
        }
    }
}
