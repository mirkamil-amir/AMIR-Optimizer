using System.Text.Json;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Fx;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Infrastructure.Fx;
using PortfolioOptimizer.Infrastructure.MarketData;

namespace PortfolioOptimizer.UnitTests.MarketData;

/// <summary>Exchanges and currencies added at run time (AMIR-80, D-90).</summary>
public class AddedVenueTests
{
    [Fact]
    public void YahooDescribesAListing_FromTheChartMeta()
    {
        // The meta block of 2330.TW as Yahoo returned it on 2026-12-09 (fields the parser reads).
        var meta = JsonDocument.Parse("""
            {"currency":"TWD","exchangeName":"TAI","fullExchangeName":"Taiwan","exchangeTimezoneName":"Asia/Taipei","gmtoffset":28800,
             "instrumentType":"EQUITY","longName":"Taiwan Semiconductor Manufacturing Company Limited","regularMarketPrice":2120.0,
             "currentTradingPeriod":{"regular":{"timezone":"CST","start":1796864400,"end":1796880600,"gmtoffset":28800}}}
            """).RootElement;
        var facts = Assert.IsType<ListingFacts>(YahooFinanceProvider.ParseListingFacts("2330.TW", meta));
        Assert.Equal(("TWD", "TAI", "Taiwan", "Asia/Taipei"), (facts.Currency, facts.ExchangeCode, facts.ExchangeName, facts.TimeZoneId));
        Assert.Equal((new TimeOnly(9, 0), new TimeOnly(13, 30)), (facts.Open, facts.Close));
        Assert.Equal(2120m, facts.Price);
    }

    [Theory]
    [InlineData("""{"currency":"TWD","exchangeName":"TAI","exchangeTimezoneName":"Mars/Olympus","currentTradingPeriod":{"regular":{"start":1,"end":2,"gmtoffset":0}}}""")]
    [InlineData("""{"currency":"TWD","exchangeName":"TAI","exchangeTimezoneName":"Asia/Taipei"}""")]
    [InlineData("""{"exchangeName":"TAI","exchangeTimezoneName":"Asia/Taipei","currentTradingPeriod":{"regular":{"start":1,"end":2,"gmtoffset":0}}}""")]
    public void AnIncompleteDescription_GivesNothing(string json) =>
        Assert.Null(YahooFinanceProvider.ParseListingFacts("X.TW", JsonDocument.Parse(json).RootElement));

    [Fact]
    public void ARegisteredVenue_IsKnown_KeepsItsHours_AndBringsItsCurrency()
    {
        Assert.Null(Markets.KnownVenue("ABC.QQ"));
        Markets.Register([new MarketVenue("QA", "Qatar", "Qatar (test)", "", "QAR", ".QQ", null, "Asia/Qatar", new(9, 30), new(13, 15), "test")]);
        // A suffix that exists already is never replaced.
        Markets.Register([new MarketVenue("XX", "Nowhere", "Fake", "", "XXX", ".DE", null, "UTC", new(1, 0), new(2, 0), "test")]);

        var venue = Assert.IsType<MarketVenue>(Markets.KnownVenue("ABC.QQ"));
        Assert.Equal("QAR", Markets.ListingCurrency("ABC.QQ"));
        Assert.Equal((new TimeOnly(9, 30), new TimeOnly(13, 15)), Markets.Session(venue, new DateOnly(2026, 12, 9)));
        Assert.Equal("EUR", Markets.ForSymbol("SAP.DE").Currency);
        Assert.Contains("QAR", MarketCloseCurrencies.Of(EcbFxProvider.Currencies, EcbFxProvider.Discontinued));
        Assert.DoesNotContain("USD", MarketCloseCurrencies.Of(EcbFxProvider.Currencies, EcbFxProvider.Discontinued)); // the ECB publishes it
    }

    [Fact]
    public void MarketCloses_AreUnitsPerEuro_AndAnotherCurrencyIsRefused()
    {
        var bars = new List<ProviderBar> { new(new DateOnly(2026, 12, 8), null, null, null, 35.986m, null, null) };
        var rates = YahooFxProvider.Parse("TWD", new ProviderHistory("EURTWD=X", "TWD", bars, 1, 0, 0, [])).ToList();
        Assert.Equal(new FxObservation("TWD", new DateOnly(2026, 12, 8), 35.986m), Assert.Single(rates));
        Assert.Throws<FxProviderException>(() => YahooFxProvider.Parse("TWD", new ProviderHistory("EURTWD=X", "USD", bars, 1, 0, 0, [])).ToList());
    }

    [Theory]
    [InlineData("2330.TW", "2330.TW")]   // an exchange about to be added keeps its suffix (seen live: it was sent as 2330-TW)
    [InlineData("6488.TWO", "6488.TWO")]
    [InlineData("BRK.B", "BRK-B")]       // a US share class still becomes Yahoo's form
    [InlineData("BF.B", "BF-B")]
    [InlineData("SAP.DE", "SAP.DE")]
    public void YahooSymbols_KeepAnUnknownExchangeSuffix(string symbol, string yahoo) =>
        Assert.Equal(yahoo, SymbolMapper.ForYahoo(symbol));
}
