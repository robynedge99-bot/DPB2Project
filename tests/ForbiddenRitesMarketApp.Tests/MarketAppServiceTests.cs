using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ForbiddenRitesMarketApp.Models;
using ForbiddenRitesMarketApp.Services;
using Newtonsoft.Json;
using Xunit;

namespace ForbiddenRitesMarketApp.Tests;

public class MarketAppServiceTests
{
    [Fact]
    public async Task Trade2RateLimiter_TracksBootstrapAndEnforces429Backoff()
    {
        var limiter = new Trade2RateLimiter();
        Assert.True(await limiter.TryAcquireTurnAsync("search", TimeSpan.FromSeconds(1)));

        using var resp = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        resp.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(5));
        limiter.RecordResponse("search", resp.Headers, 429);

        Assert.True(limiter.IsRateLimited);
        Assert.True(limiter.GetBlockedRemainingSeconds() >= 3.0);
        Assert.False(await limiter.TryAcquireTurnAsync("search", TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public void CurrencyExchangeGoldFeeService_NormalizesHyphenatedSlugs()
    {
        Assert.True(CurrencyExchangeGoldFeeService.TryGetPerUnitGoldFee("orb-of-alchemy", out int feeSlug));
        Assert.True(CurrencyExchangeGoldFeeService.TryGetPerUnitGoldFee("Orb of Alchemy", out int feeName));
        Assert.True(feeSlug > 0);
        Assert.Equal(feeName, feeSlug);
    }

    [Fact]
    public void FlipScannerService_TagsCraftingArbitrageRowsWithCraftPrefix()
    {
        var baselines = new Dictionary<string, FlipTarget>(StringComparer.OrdinalIgnoreCase)
        {
            ["Greater Iron Rune"] = new() { Name = "Greater Iron Rune", BaselineMedianEx = 1.0, VelocityScore = 100 },
            ["Masterwork Rune"] = new() { Name = "Masterwork Rune", BaselineMedianEx = 1.0, VelocityScore = 100 },
            ["Orb of Extraction"] = new() { Name = "Orb of Extraction", BaselineMedianEx = 2.0, VelocityScore = 100 },
            ["Perfect Iron Rune"] = new() { Name = "Perfect Iron Rune", BaselineMedianEx = 10.0, VelocityScore = 100 }
        };
        var cfg = new FlipGuardrailConfig { MinProfitEx = 1.0, GoldReserveFloor = 0 };
        var extract = FlipScannerService.ScanExtractionArbitrage(baselines, null, cfg, sockets: 4);
        Assert.Single(extract);
        Assert.StartsWith("[CRAFT]", extract[0].StatusMessage);
        Assert.Equal(3, FlipScannerService.EstimateCatalystSalvageCount(15));
    }

    [Fact]
    public void EconomyRateService_ProvidesValidDivineToExaltRate()
    {
        var rates = new EconomyRateService();
        Assert.True(rates.DivineToExaltRate > 1.0);
        Assert.Equal(rates.DivineToExaltRate, rates.ToExaltedOrbs(1.0, "divine"));
    }

    [Fact]
    public void ProfitLedgerEnvelope_ParsesEntriesPayload()
    {
        const string json = """
        {
          "totalRealizedProfitEx": 42.5,
          "entryCount": 1,
          "entries": [
            { "Kind": "FlipRelist", "ItemOrPair": "Test Ring", "NetProfitEx": 42.5, "GoldSpent": 500 }
          ]
        }
        """;
        var env = JsonConvert.DeserializeObject<ProfitLedgerEnvelope>(json);
        Assert.NotNull(env);
        Assert.Single(env.Entries);
        Assert.Equal("Test Ring", env.Entries[0].ItemOrPair);
        Assert.Equal(42.5, env.Entries[0].NetProfitEx);
    }
}
