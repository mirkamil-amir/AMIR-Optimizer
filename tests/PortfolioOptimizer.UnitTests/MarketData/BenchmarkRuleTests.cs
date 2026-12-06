using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.Persistence;

namespace PortfolioOptimizer.UnitTests.MarketData;

/// <summary>The benchmark rule (D-86): indexes and ETFs only; what each tracks is read from its catalogue text.</summary>
public sealed class BenchmarkRuleTests
{
    [Theory]
    [InlineData(AssetType.Index, true)]
    [InlineData(AssetType.Etf, true)]
    [InlineData(AssetType.Equity, false)]
    public void OnlyIndexesAndEtfs_AreBenchmarks(AssetType type, bool expected) => Assert.Equal(expected, BenchmarkRule.IsBenchmarkType(type));

    [Theory]
    [InlineData("Exchange-traded index fund (SMI – the 20 largest Swiss companies)", "SMI – the 20 largest Swiss companies")]
    [InlineData("Exchange-traded index fund (Robotics and automation companies worldwide (thematic))", "Robotics and automation companies worldwide (thematic)")]
    [InlineData("Stock index (S&P 500 – 500 large US companies (price index))", "S&P 500 – 500 large US companies (price index)")]
    [InlineData("Software", null)]
    [InlineData(null, null)]
    public void Tracks_IsReadFromTheCatalogueText(string? industry, string? expected) => Assert.Equal(expected, BenchmarkRule.TracksOf(industry));

    [Theory]
    [InlineData(AssetType.Etf)]
    [InlineData(AssetType.Index)]
    public void Tracks_RoundTrips(AssetType type) =>
        Assert.Equal("NASDAQ-100", BenchmarkRule.TracksOf(BenchmarkRule.IndustryFor(" NASDAQ-100 ", type)));

    [Fact]
    public void EveryCuratedEtf_StatesWhatItTracks_InFewWords()
    {
        var files = Directory.GetFiles(FindSeedDirectory(), "ETF*.csv");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var (rows, errors) = UniverseService.ParseMembers(File.ReadAllText(file));
            Assert.Empty(errors);
            Assert.All(rows, r =>
            {
                var tracks = BenchmarkRule.TracksOf(r.Industry);
                Assert.False(string.IsNullOrWhiteSpace(tracks), $"{Path.GetFileName(file)}: {r.Symbol}");
                Assert.InRange(r.Industry!.Length, 1, 150);   // Asset.Industry holds at most 150 characters
            });
        }
    }

    [Fact]
    public void EveryBenchmarkIndex_StatesWhatItTracks()
    {
        foreach (var b in UniverseSeeder.Benchmarks.Where(b => b.Type == AssetType.Index || b.Symbol == "SPY"))
        {
            Assert.True(UniverseSeeder.BenchmarkTracks.TryGetValue(b.Symbol, out var tracks), b.Symbol);
            Assert.InRange(BenchmarkRule.IndustryFor(tracks, b.Type).Length, 1, 150);
        }
    }

    private static string FindSeedDirectory()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Join(d.FullName, "src", "PortfolioOptimizer.Infrastructure", "Seed", "universes");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("Seed/universes not found.");
    }
}
