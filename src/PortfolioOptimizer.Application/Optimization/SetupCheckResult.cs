using PortfolioOptimizer.Optimization.Portfolio;

namespace PortfolioOptimizer.Application.Optimization;

/// <summary>What <see cref="OptimizationService.EvaluateAsync"/> collects when it checks a setup instead of solving it (AMIR-67).</summary>
public sealed class SetupCheckResult
{
    public List<SetupFinding> Findings { get; } = [];
    /// <summary>Stocks left out for data reasons (short history, missing rates, outside the common window).</summary>
    public List<string> Excluded { get; } = [];
    /// <summary>Stocks left out because they have no or too few stored prices – fetching prices resolves these.</summary>
    public List<string> ShortHistory { get; } = [];
}
