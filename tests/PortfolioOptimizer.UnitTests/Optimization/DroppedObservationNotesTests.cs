using PortfolioOptimizer.Application.Optimization;
using Xunit;

namespace PortfolioOptimizer.UnitTests.Optimization;

/// <summary>One data note per number of dropped observations, naming every stock with it (owner, 2026-12-04).</summary>
public class DroppedObservationNotesTests
{
    [Fact]
    public void StocksThatLostTheSameDates_ShareOneNote_NamingEachOfThem()
    {
        var notes = OptimizationService.DroppedObservationNotes(new Dictionary<string, int>
        {
            ["SAP.DE"] = 77, ["AAPL"] = 77, ["NOVN.SW"] = 77, ["TSCO.L"] = 3, ["MSFT"] = 0,
        }).ToList();

        Assert.Equal(
        [
            "3 stocks: 77 observation(s) each dropped to align dates with the other assets (AAPL, NOVN.SW, SAP.DE).",
            "TSCO.L: 3 observation(s) dropped to align dates with the other assets.",
        ], notes);
    }

    [Fact]
    public void NothingDropped_NoNote() =>
        Assert.Empty(OptimizationService.DroppedObservationNotes(new Dictionary<string, int> { ["AAPL"] = 0 }));
}
