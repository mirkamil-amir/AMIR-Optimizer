using System.Text.Json;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.MarketData;

namespace PortfolioOptimizer.UnitTests.MarketData;

/// <summary>Yahoo quote-summary parsing (AMIR-59) from synthetic payloads in the real response shape, and the snapshot update.</summary>
public sealed class AnalystProviderTests
{
    private static ProviderAnalystData Parse(string json, string symbol = "AAPL") =>
        YahooAnalystProvider.Parse(JsonDocument.Parse(json).RootElement, symbol);

    private const string Full = """
    {"quoteSummary":{"result":[{
      "price":{"currency":"USD","regularMarketPrice":{"raw":280.1,"fmt":"280.10"}},
      "recommendationTrend":{"trend":[
        {"period":"0m","strongBuy":6,"buy":20,"hold":12,"sell":3,"strongSell":3},
        {"period":"-1m","strongBuy":7,"buy":18,"hold":13,"sell":3,"strongSell":3}]},
      "financialData":{"recommendationMean":{"raw":2.15909,"fmt":"2.16"},"recommendationKey":"buy",
        "numberOfAnalystOpinions":{"raw":38,"fmt":"38"},"targetMeanPrice":{"raw":347.35843,"fmt":"347.36"},
        "targetMedianPrice":{"raw":350.0},"targetLowPrice":{"raw":250.0},"targetHighPrice":{"raw":425.0},"financialCurrency":"USD"},
      "upgradeDowngradeHistory":{"history":[
        {"epochGradeDate":1794402156,"firm":"China Renaissance","toGrade":"Buy","fromGrade":"Hold","action":"up","priceTargetAction":"Announces","currentPriceTarget":425.0,"priorPriceTarget":0.0},
        {"epochGradeDate":1793783081,"firm":"Bernstein","toGrade":"Buy","fromGrade":"","action":"main","priceTargetAction":"Raises","currentPriceTarget":380.0,"priorPriceTarget":370.0},
        {"firm":"No Date Ltd","toGrade":"Sell","action":"down"}]}
    }],"error":null}}
    """;

    [Fact]
    public void Parse_TakesTheCurrentMonthOnly_ConsensusTargets_AndRatingChanges()
    {
        var d = Parse(Full);
        Assert.True(d.Found);
        Assert.Equal(new ProviderRatingCounts(6, 20, 12, 3, 3), d.Ratings); // "0m", not the month before
        Assert.Equal(2.15909, d.RecommendationMean!.Value, 9);
        Assert.Equal("buy", d.RecommendationKey);
        Assert.Equal(38, d.AnalystCount);
        Assert.Equal(347.35843m, d.TargetMean!.Value, 5);
        Assert.Equal((350m, 250m, 425m), (d.TargetMedian, d.TargetLow, d.TargetHigh));
        Assert.Equal("USD", d.Currency);

        Assert.Equal(2, d.Changes.Count); // the entry without a date is skipped
        var first = d.Changes[0];
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794402156).UtcDateTime, first.GradedAtUtc);
        Assert.Equal(("China Renaissance", "Hold", "Buy", "up"), (first.Firm, first.FromGrade, first.ToGrade, first.Action));
        Assert.Equal(425m, first.PriceTarget);
        Assert.Null(first.PriorPriceTarget); // 0 means none
        Assert.Null(d.Changes[1].FromGrade);  // "" means none
    }

    [Fact]
    public void Parse_ConvertsPenceToPounds()
    {
        var d = Parse("""
        {"quoteSummary":{"result":[{"price":{"currency":"GBp"},
          "recommendationTrend":{"trend":[{"period":"0m","strongBuy":2,"buy":4,"hold":10,"sell":0,"strongSell":1}]},
          "financialData":{"targetMeanPrice":{"raw":1517.1635},"targetLowPrice":{"raw":1100},"targetHighPrice":{"raw":1800},"numberOfAnalystOpinions":{"raw":17},"recommendationKey":"buy"},
          "upgradeDowngradeHistory":{"history":[]}}],"error":null}}
        """, "HSBA.L");
        Assert.Equal("GBP", d.Currency);
        Assert.Equal(15.171635m, d.TargetMean!.Value, 6);
        Assert.Equal((11m, 18m), (d.TargetLow, d.TargetHigh));
        Assert.Empty(d.Changes);
    }

    [Fact]
    public void Parse_NoData_NotFound_AndErrors()
    {
        // A listing the source covers without any analyst: nothing found, no invented counts.
        var empty = Parse("""
        {"quoteSummary":{"result":[{"price":{"currency":"EUR"},"recommendationTrend":{"trend":[{"period":"0m","strongBuy":0,"buy":0,"hold":0,"sell":0,"strongSell":0}]},
          "financialData":{"recommendationKey":"none","numberOfAnalystOpinions":{}}}],"error":null}}
        """, "XYZ.DE");
        Assert.False(empty.Found);
        Assert.Null(empty.Ratings);

        var unknown = Parse("""{"quoteSummary":{"result":null,"error":{"code":"Not Found","description":"Quote not found for symbol: NOPE"}}}""");
        Assert.False(unknown.Found);
        Assert.Contains("does not know", unknown.NotFoundReason);

        Assert.Throws<AnalystDataProviderException>(() => Parse("""{"quoteSummary":{"result":null,"error":{"code":"Unauthorized","description":"Invalid Crumb"}}}"""));
        Assert.Throws<AnalystDataProviderException>(() => Parse("""{"finance":{}}"""));
    }

    [Fact]
    public void Apply_ReplacesTheSnapshot_KeepingOnlyTheLatestCounts()
    {
        var snap = new AnalystSnapshot { AssetId = 1, Source = "Yahoo", StrongBuy = 99, TargetMean = 1m, LastError = "old" };
        var now = new DateTime(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc);
        AnalystService.Apply(snap, Parse(Full), now);
        Assert.Equal(FundamentalsFetchStatus.Available, snap.Status);
        Assert.Equal(now, snap.RetrievedAtUtc);
        Assert.Null(snap.LastError);
        Assert.Equal(new DateOnly(2026, 12, 1), snap.RatingMonth);
        Assert.Equal((6, 20, 12, 3, 3), (snap.StrongBuy, snap.Buy, snap.Hold, snap.Sell, snap.StrongSell));
        Assert.Equal(347.35843m, snap.TargetMean!.Value, 5);

        // A later answer without counts keeps the last stored ones with their month (AMIR-61).
        AnalystService.Apply(snap, new ProviderAnalystData(true, null, 2.5, "hold", 5, 10m, null, 8m, 12m, "USD", []), now.AddMonths(1));
        Assert.Equal(new DateOnly(2026, 12, 1), snap.RatingMonth);
        Assert.Equal(6, snap.StrongBuy);
        Assert.Equal("hold", snap.RecommendationKey);

        // An answer whose latest ratings are older than the stored month does not replace them …
        var older = new ProviderRatingCounts(1, 1, 1, 0, 0, MonthsAgo: 2);
        AnalystService.Apply(snap, new ProviderAnalystData(true, older, null, null, null, null, null, null, null, "USD", []), now.AddMonths(1));
        Assert.Equal((new DateOnly(2026, 12, 1), 6), (snap.RatingMonth!.Value, snap.StrongBuy!.Value));
        // … a newer month does.
        var newer = new ProviderRatingCounts(2, 3, 4, 0, 0);
        AnalystService.Apply(snap, new ProviderAnalystData(true, newer, null, null, null, null, null, null, null, "USD", []), now.AddMonths(1));
        Assert.Equal((new DateOnly(2027, 1, 1), 2, 4), (snap.RatingMonth!.Value, snap.StrongBuy!.Value, snap.Hold!.Value));
    }

    [Fact]
    public void Parse_TakesTheLatestMonthWithRatings_WhenTheCurrentMonthHasNone()
    {
        var d = Parse("""
        {"quoteSummary":{"result":[{"price":{"currency":"EUR"},"recommendationTrend":{"trend":[
          {"period":"0m","strongBuy":0,"buy":0,"hold":0,"sell":0,"strongSell":0},
          {"period":"-1m","strongBuy":0,"buy":0,"hold":0,"sell":0,"strongSell":0},
          {"period":"-2m","strongBuy":1,"buy":2,"hold":3,"sell":0,"strongSell":0},
          {"period":"-3m","strongBuy":4,"buy":2,"hold":3,"sell":0,"strongSell":0}]}}],"error":null}}
        """, "XYZ.DE");
        Assert.True(d.Found);
        Assert.Equal(new ProviderRatingCounts(1, 2, 3, 0, 0, MonthsAgo: 2), d.Ratings);

        var now = new DateTime(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc);
        var snap = new AnalystSnapshot { AssetId = 1, Source = "Yahoo" };
        AnalystService.Apply(snap, d, now);
        Assert.Equal(new DateOnly(2026, 10, 1), snap.RatingMonth); // labelled with its own month
    }

    [Fact]
    public void Parse_DropsThePlaceholderLabel_OfAListingWithoutAnalysts()
    {
        // 4IG.BD as returned on 2026-12-02: no counts, an average of 0 and "strong_buy" – no analyst covers it.
        var d = Parse("""
        {"quoteSummary":{"result":[{"price":{"currency":"HUF"},
          "recommendationTrend":{"trend":[{"period":"0m","strongBuy":0,"buy":0,"hold":0,"sell":0,"strongSell":0}]},
          "financialData":{"recommendationMean":{"raw":0.0,"fmt":"0.00"},"recommendationKey":"strong_buy","numberOfAnalystOpinions":{},"targetMeanPrice":{}},
          "upgradeDowngradeHistory":{"history":[]}}],"error":null}}
        """, "4IG.BD");
        Assert.False(d.Found);
        Assert.Null(d.RecommendationKey);
    }
}
