using System.ComponentModel.DataAnnotations;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.Dtos;

public sealed record RunOptimizationRequest
{
    /// <summary>Settings to use for this run. When omitted, the portfolio's saved settings are used.</summary>
    public PortfolioSettingsDto? Settings { get; init; }

    /// <summary>Save <see cref="Settings"/> as the portfolio's configuration.</summary>
    public bool PersistSettings { get; init; } = true;

    /// <summary>Number of efficient frontier points.</summary>
    [Range(2, 100)] public int FrontierPoints { get; init; } = 30;

    /// <summary>
    /// Keep the result unsaved (D-80): held in memory only, until <c>POST …/optimization-runs/{id}/save</c> stores it. The app
    /// always sends true; without it the run is stored at once (API clients, tests).
    /// </summary>
    public bool Draft { get; init; }
}

public sealed record AllocationDto(
    string Symbol,
    string? Name,
    string? Sector,
    double Weight,
    double ExpectedReturn,
    double Volatility,
    double? RiskContribution,
    /// <summary>Trading currency of the stock (its returns were converted into the run currency).</summary>
    string? Currency = null);

/// <summary>Share of the allocation whose prices are in <paramref name="Currency"/> (unhedged currency exposure).</summary>
public sealed record CurrencyExposureDto(string Currency, double Weight, int Holdings);

public sealed record OptimizationRunSummaryDto(
    Guid Id,
    Guid PortfolioId,
    DateTime CreatedAtUtc,
    ObjectiveKind Objective,
    OptimizationRunStatus Status,
    string Message,
    double? ExpectedReturn,
    double? Volatility,
    double? SharpeRatio,
    int AssetCount,
    DateOnly? PeriodStart,
    DateOnly? PeriodEnd,
    string PriceSource,
    bool UsesSimulatedData,
    string Currency = "USD");

public sealed record FrontierPointDto(double ExpectedReturn, double Volatility, double? SharpeRatio, IReadOnlyDictionary<string, double> Weights);

public sealed record ReferencePortfolioDto(string Name, double? ExpectedReturn, double? Volatility, double? SharpeRatio, string? Note);

public sealed record AssetStatisticsDto(
    string Symbol,
    double ExpectedReturn,
    double Volatility,
    double? SharpeRatio,
    int DroppedObservations,
    bool UsesAdjustedClose);

public sealed record InSampleSeriesDto(IReadOnlyList<DateOnly> Dates, IReadOnlyDictionary<string, IReadOnlyList<double>> CumulativeReturns);

/// <summary>Supplementary analytics persisted with each run.</summary>
public sealed record RunAnalyticsDto(
    IReadOnlyList<FrontierPointDto> Frontier,
    IReadOnlyList<string> CorrelationSymbols,
    double[][] Correlation,
    IReadOnlyList<AssetStatisticsDto> AssetStatistics,
    IReadOnlyList<ReferencePortfolioDto> References,
    InSampleSeriesDto? InSample,
    double CovarianceShrinkage,
    IReadOnlyList<string> ExcludedForData);

public sealed record OptimizationRunDto(
    Guid Id,
    Guid PortfolioId,
    DateTime CreatedAtUtc,
    ObjectiveKind Objective,
    OptimizationRunStatus Status,
    string Message,
    IReadOnlyList<string> Symbols,
    DateOnly? PeriodStart,
    DateOnly? PeriodEnd,
    int Observations,
    string PriceSource,
    bool UsesSimulatedData,
    string DataSnapshotHash,
    PortfolioSettingsDto Settings,
    double? ExpectedReturn,
    double? Volatility,
    double? SharpeRatio,
    int SolverIterations,
    int SolverCalls,
    double DurationMs,
    IReadOnlyList<string> Diagnostics,
    IReadOnlyList<AllocationDto> Allocation,
    RunAnalyticsDto Analytics,
    string Methodology,
    /// <summary>Currency of every value of the run (prices in other currencies were converted into it).</summary>
    string Currency = "USD",
    /// <summary>FX source of the conversion, null when no conversion was needed.</summary>
    string? FxSource = null,
    IReadOnlyList<CurrencyExposureDto>? CurrencyExposure = null,
    /// <summary>False while the run is unsaved (D-80): held in memory only until Save.</summary>
    bool IsSaved = true);

public sealed record TradeProposalLineDto(
    string Symbol,
    string? CompanyName,
    decimal? Price,
    DateOnly? PriceDate,
    bool PriceIsStale,
    double TargetWeight,
    double CurrentWeight,
    double ResultingWeight,
    decimal CurrentQuantity,
    decimal TargetValue,
    decimal TargetQuantity,
    decimal OrderQuantity,
    ProposalAction Action,
    decimal EstimatedTradeValue,
    decimal EstimatedCost,
    string? Note,
    /// <summary>Currency of <see cref="Price"/>; values and costs are in the portfolio currency.</summary>
    string Currency = "USD",
    /// <summary>Portfolio-currency units per unit of <see cref="Currency"/> used for the estimate.</summary>
    decimal? FxRate = null,
    DateOnly? FxRateDate = null);

public sealed record TradeProposalDto(
    Guid Id,
    Guid PortfolioId,
    Guid? OptimizationRunId,
    DateTime CreatedAtUtc,
    ProposalStatus Status,
    bool AllowFractionalShares,
    decimal PortfolioValue,
    decimal CashBefore,
    decimal EstimatedCashAfter,
    decimal EstimatedCosts,
    decimal TotalBuys,
    decimal TotalSells,
    double TargetCashWeight,
    double ResultingCashWeight,
    IReadOnlyList<string> Notes,
    IReadOnlyList<TradeProposalLineDto> Lines);

public sealed record RebalancePreviewRequest
{
    /// <summary>Optimization run whose weights are the target. Defaults to the most recent successful run.</summary>
    public Guid? OptimizationRunId { get; init; }

    /// <summary>Explicit target weights by symbol (fractions). Overrides the run when supplied.</summary>
    public Dictionary<string, double>? TargetWeights { get; init; }
}

public sealed record ExecutePaperTradesRequest
{
    [Required] public Guid ProposalId { get; init; }

    /// <summary>Must be true: the client confirms the simulated execution.</summary>
    public bool Confirm { get; init; }
}

public sealed record PaperTradeResultDto(
    Guid BatchId,
    Guid ProposalId,
    DateTime ExecutedAtUtc,
    bool IdempotentReplay,
    decimal TotalFees,
    decimal CashAfter,
    IReadOnlyList<OrderDto> Orders,
    IReadOnlyList<string> Notes);

/// <summary>Settings to check before a Math Optimization (AMIR-67); the portfolio's saved settings when omitted.</summary>
public sealed record CheckOptimizationRequest
{
    public PortfolioSettingsDto? Settings { get; init; }
}

/// <summary>A change that resolves a finding; applied in the form only when the user chooses it.</summary>
/// <param name="Target">MaxWeight, MinWeight, MaxHoldings, TargetReturn, MaxVolatility, RiskFreeRate, MaxTurnover, FetchPrices,
/// or a range end "Min:&lt;kind&gt;" / "Max:&lt;kind&gt;" (kind Sector, Country, Currency or a label dimension).</param>
/// <param name="Group">The group of a range end; the symbols (comma-separated) for FetchPrices.</param>
/// <param name="Value">A fraction (0.05 = 5 %), a count for MaxHoldings, 0 for FetchPrices.</param>
public sealed record SetupFixDto(string Target, string? Group, double Value, string Label);

/// <summary>One finding: Blocked = the run would fail; Warning = it runs, but worth knowing.</summary>
public sealed record SetupFindingDto(string Severity, string Area, string Message, IReadOnlyList<SetupFixDto> Fixes);

/// <summary>The result of a setup check. Nothing is stored; a run repeats every check.</summary>
public sealed record OptimizationCheckDto(
    bool CanRun,
    IReadOnlyList<SetupFindingDto> Findings,
    int Stocks,
    int Usable,
    IReadOnlyList<string> Excluded,
    DateOnly? PeriodStart,
    DateOnly? PeriodEnd,
    int Observations,
    string Currency,
    DateTime CheckedAtUtc);

/// <summary>
/// A trial optimization (D-76, Validate in Solver): the complete run on the given settings – data, estimates, solve and the
/// independent allocation check – with nothing stored. <paramref name="ElapsedMs"/> is how long it took on the server;
/// Solve shows its progress estimate from it.
/// </summary>
public sealed record OptimizationTrialDto(
    string Status,
    string? Message,
    double? ExpectedReturn,
    double? Volatility,
    double? SharpeRatio,
    int Holdings,
    int Stocks,
    long ElapsedMs,
    DateTime CheckedAtUtc);
