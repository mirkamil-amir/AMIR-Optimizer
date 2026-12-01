using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.Persistence;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>
/// Several independent portfolios per user: overview, isolation of holdings/runs/transactions, manual bookkeeping and its
/// accounting rules, performance with external cash flows, archive/delete lifecycle and cross-user protection.
/// </summary>
public sealed class MultiPortfolioTests(MultiPortfolioTests.Shared shared) : IClassFixture<MultiPortfolioTests.Shared>, IAsyncLifetime
{
    public sealed class Shared : SharedApi
    {
        protected override Task SeedAsync(HttpClient admin) => SyncAsync(admin, 3);
    }

    private readonly ApiFactory _factory = shared.Factory;
    private HttpClient _admin = null!;
    private HttpClient _alice = null!;
    private HttpClient _bob = null!;
    private CurrentUserDto _aliceUser = null!;

    public async Task InitializeAsync()
    {
        _admin = await _factory.CreateAdminSessionAsync();
        (_alice, _aliceUser) = await _factory.CreateApprovedUserAsync(_admin);
        (_bob, _) = await _factory.CreateApprovedUserAsync(_admin);
    }

    public Task DisposeAsync()
    {
        _alice.Dispose();
        _bob.Dispose();
        _admin.Dispose();
        return Task.CompletedTask;
    }

    private static async Task<PortfolioDto> CreateAsync(HttpClient client, string name, string[] universe, string currency = "USD", decimal cash = 100_000m,
        string? description = null) =>
        await (await client.PostJsonAsync("/api/v1/portfolios", new CreatePortfolioRequest
        {
            Name = name, Description = description, BaseCurrency = currency, InitialInvestment = cash, Universe = [.. universe],
        })).ReadAsync<PortfolioDto>();

    private static async Task<HttpResponseMessage> RecordAsync(HttpClient client, Guid portfolioId, RecordTransactionRequest body, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/portfolios/{portfolioId}/journal")
        {
            Content = new StringContent(JsonSerializer.Serialize(body, ApiFactory.Json), System.Text.Encoding.UTF8, "application/json"),
        };
        if (key is not "") request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await client.SendAsync(request); // awaited, so the request is disposed only after it was sent
    }

    private static async Task<PortfolioTransactionDto> BookAsync(HttpClient client, Guid portfolioId, RecordTransactionRequest body) =>
        await (await RecordAsync(client, portfolioId, body)).EnsureStatus(HttpStatusCode.Created).ReadAsync<PortfolioTransactionDto>();

    private static async Task<HoldingsResponse> HoldingsAsync(HttpClient client, Guid id) =>
        await (await client.GetAsync($"/api/v1/portfolios/{id}/holdings")).ReadAsync<HoldingsResponse>();

    private static async Task<decimal> LedgerSumAsync(HttpClient client, Guid id) =>
        (await (await client.GetAsync($"/api/v1/portfolios/{id}/cash-ledger?pageSize=500")).ReadAsync<PagedResult<CashEntryDto>>()).Items.Sum(e => e.Amount);

    // ------------------------------------------------------------------ multiple portfolios and overview

    [Fact]
    public async Task User_HasSeveralIndependentPortfolios_AndTheOverviewListsOnlyTheirs()
    {
        var a = await CreateAsync(_alice, "Long-term core", ["AAPL", "MSFT", "JPM"], description: "Diversified core holdings");
        var b = await CreateAsync(_alice, "Tech research", ["NVDA", "GOOGL"], cash: 50_000m);
        var c = await CreateAsync(_bob, "Bob's", ["XOM", "JPM"]);

        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal("Diversified core holdings", a.Description);
        Assert.Equal("Active", a.Status);
        // The chosen working universe is stored as optimizer input – nothing is bought.
        Assert.Equal(["AAPL", "MSFT", "JPM"], a.Settings.Universe);
        Assert.Equal(["NVDA", "GOOGL"], b.Settings.Universe);
        Assert.True(b.Settings.MaxWeight >= 0.5, "two stocks need a feasible cap of at least 50 %");
        Assert.DoesNotContain((await HoldingsAsync(_alice, a.Id)).Holdings, h => h.Quantity > 0);

        var overview = await (await _alice.GetAsync("/api/v1/portfolios/overview?currency=USD")).ReadAsync<PortfolioOverviewDto>();
        Assert.Equal([a.Id, b.Id], overview.Portfolios.Select(p => p.Id));
        Assert.Equal(2, overview.ActivePortfolios);
        Assert.Equal(150_000m, overview.TotalValue);
        Assert.Equal(150_000m, overview.TotalNetContributions);
        Assert.All(overview.Portfolios, p => Assert.Equal(0m, p.ProfitLoss));
        Assert.Empty(overview.TotalProblems);

        var bobs = await (await _bob.GetAsync("/api/v1/portfolios/overview")).ReadAsync<PortfolioOverviewDto>();
        Assert.Equal([c.Id], bobs.Portfolios.Select(p => p.Id));
        Assert.Equal(100_000m, bobs.TotalValue);
    }

    [Fact]
    public async Task BatchedValuation_EqualsValuingEachPortfolioAlone()
    {
        // Different base currencies, holdings and cash: the list and overview value them together (one table of rates).
        var usd = await CreateAsync(_alice, "Batch USD", ["AAPL", "MSFT"], cash: 20_000m);
        await BookAsync(_alice, usd.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 10, Price = 150m });
        await BookAsync(_alice, usd.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "MSFT", Quantity = 5, Price = 300m });
        var eur = await CreateAsync(_alice, "Batch EUR", ["SAP.DE"], currency: "EUR", cash: 10_000m);
        var cashOnly = await CreateAsync(_alice, "Batch cash", ["JPM"], cash: 5_000m);
        Guid[] ids = [usd.Id, eur.Id, cashOnly.Id];

        foreach (var currency in new string?[] { null, "EUR", "GBP" })
        {
            List<Portfolio> portfolios;
            using (var scope = _factory.Services.CreateScope())
                portfolios = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Portfolios.AsNoTracking().Include(p => p.Holdings)
                    .Where(p => ids.Contains(p.Id)).OrderBy(p => p.CreatedAtUtc).ToListAsync();
            IReadOnlyList<Application.Portfolios.PortfolioValuation> together;
            using (var scope = _factory.Services.CreateScope())
                together = await scope.ServiceProvider.GetRequiredService<Application.Portfolios.PortfolioValuationService>()
                    .ValueManyAsync(portfolios, currency, CancellationToken.None);
            for (var i = 0; i < portfolios.Count; i++)
            {
                using var scope = _factory.Services.CreateScope();
                var alone = await scope.ServiceProvider.GetRequiredService<Application.Portfolios.PortfolioValuationService>()
                    .ValueAsync(portfolios[i], currency, CancellationToken.None);
                var t = together[i];
                Assert.Equal((alone.Currency, alone.Cash, alone.MarketValue, alone.TotalValue, alone.CashFx?.Rate, alone.FxSource, alone.UsesSimulatedData),
                    (t.Currency, t.Cash, t.MarketValue, t.TotalValue, t.CashFx?.Rate, t.FxSource, t.UsesSimulatedData));
                Assert.Equal(alone.Problems, t.Problems);
                Assert.Equal(alone.Positions.Values.Select(p => (p.AssetId, p.Quantity, p.UnitValue, p.Fx?.Rate, p.Fx?.ObservationDate, p.Problem)),
                    t.Positions.Values.Select(p => (p.AssetId, p.Quantity, p.UnitValue, p.Fx?.Rate, p.Fx?.ObservationDate, p.Problem)));
            }
            if (currency is not null) Assert.NotNull(together[0].TotalValue); // converted, not left out
        }
    }

    [Fact]
    public async Task Overview_ConvertsPortfoliosInOtherCurrencies_WithADatedRate()
    {
        await CreateAsync(_alice, "USD", ["AAPL", "MSFT"]);
        await CreateAsync(_alice, "EUR", ["SAP.DE", "ADS.DE"], currency: "EUR", cash: 10_000m);
        var usd = await (await _alice.GetAsync("/api/v1/portfolios/overview?currency=USD")).ReadAsync<PortfolioOverviewDto>();
        var eur = await (await _alice.GetAsync("/api/v1/portfolios/overview?currency=EUR")).ReadAsync<PortfolioOverviewDto>();
        Assert.NotNull(usd.TotalValue);
        Assert.NotNull(eur.TotalValue);
        // Not a naive sum of 100,000 USD + 10,000 EUR.
        Assert.NotEqual(110_000m, usd.TotalValue);
        Assert.Contains("never", usd.Methodology);
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.GetAsync("/api/v1/portfolios/overview?currency=usd")).StatusCode);
    }

    [Fact]
    public async Task Overview_ShowsEveryPortfolioInTheChosenCurrency_NotOnlyTheTotal()
    {
        var dollars = await CreateAsync(_alice, "Dollars", ["AAPL", "MSFT"], cash: 20_000m);
        var euros = await CreateAsync(_alice, "Euros", ["SAP.DE", "ADS.DE"], currency: "EUR", cash: 10_000m);
        await BookAsync(_alice, euros.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "SAP.DE", Quantity = 5, Price = 100m });

        var usd = await (await _alice.GetAsync("/api/v1/portfolios/overview?currency=USD")).ReadAsync<PortfolioOverviewDto>();
        var eurCard = usd.Portfolios.Single(p => p.Id == euros.Id);
        var usdCard = usd.Portfolios.Single(p => p.Id == dollars.Id);
        var inUsd = Assert.IsType<PortfolioInCurrencyDto>(eurCard.InCurrency);

        // The EUR portfolio's value, invested part, cash, contributions and P&L are all in USD; its own figures stay in EUR.
        Assert.Equal("USD", inUsd.Currency);
        Assert.Empty(inUsd.Problems);
        Assert.NotEqual(eurCard.TotalValue, inUsd.TotalValue);
        Assert.NotEqual(eurCard.NetContributions, inUsd.NetContributions);
        Assert.Equal(inUsd.TotalValue, inUsd.MarketValue + inUsd.Cash);
        Assert.Equal(inUsd.TotalValue - inUsd.NetContributions, inUsd.ProfitLoss);
        Assert.Equal(10_000m, eurCard.NetContributions);
        // A portfolio already in the chosen currency is unchanged.
        Assert.Equal(usdCard.TotalValue, usdCard.InCurrency!.TotalValue);
        Assert.Equal(usdCard.ProfitLoss, usdCard.InCurrency.ProfitLoss);
        // The total is the sum of the cards in that currency.
        Assert.Equal(usd.Portfolios.Where(p => p.Status == "Active").Sum(p => p.InCurrency!.TotalValue), usd.TotalValue);
        Assert.Equal(usd.Portfolios.Where(p => p.Status == "Active").Sum(p => p.InCurrency!.NetContributions), usd.TotalNetContributions);

        // The other way round: the USD portfolio in EUR.
        var eur = await (await _alice.GetAsync("/api/v1/portfolios/overview?currency=EUR")).ReadAsync<PortfolioOverviewDto>();
        Assert.NotEqual(usdCard.TotalValue, eur.Portfolios.Single(p => p.Id == dollars.Id).InCurrency!.TotalValue);
    }

    // ------------------------------------------------------------------ isolation between portfolios of one user

    [Fact]
    public async Task OptimizationRunsHoldingsAndTransactions_NeverCrossBetweenPortfolios()
    {
        var a = await CreateAsync(_alice, "A", ["AAPL", "MSFT", "JPM", "XOM"]);
        var b = await CreateAsync(_alice, "B", ["NVDA", "GOOGL", "AMZN"]);
        // Minimum variance is defined for any data (maximum Sharpe is refused, with an explanation, when nothing beats the risk-free rate).
        RunOptimizationRequest MinVar(PortfolioDto p) => new() { Settings = p.Settings with { Objective = ObjectiveKind.MinimumVariance } };
        var runA = await (await _alice.PostJsonAsync($"/api/v1/portfolios/{a.Id}/optimization-runs", MinVar(a))).ReadAsync<OptimizationRunDto>();
        var runB = await (await _alice.PostJsonAsync($"/api/v1/portfolios/{b.Id}/optimization-runs", MinVar(b))).ReadAsync<OptimizationRunDto>();
        Assert.True(runA.Status == OptimizationRunStatus.Succeeded, runA.Message);
        Assert.True(runB.Status == OptimizationRunStatus.Succeeded, runB.Message);
        Assert.All(runA.Allocation, w => Assert.Contains(w.Symbol, a.Settings.Universe));
        Assert.All(runB.Allocation, w => Assert.Contains(w.Symbol, b.Settings.Universe));

        var runsA = await (await _alice.GetAsync($"/api/v1/portfolios/{a.Id}/optimization-runs")).ReadAsync<PagedResult<OptimizationRunSummaryDto>>();
        var runsB = await (await _alice.GetAsync($"/api/v1/portfolios/{b.Id}/optimization-runs")).ReadAsync<PagedResult<OptimizationRunSummaryDto>>();
        Assert.Equal([runA.Id], runsA.Items.Select(r => r.Id));
        Assert.Equal([runB.Id], runsB.Items.Select(r => r.Id));

        // A proposal from A's run cannot be used to trade in B.
        var proposalA = await (await _alice.PostJsonAsync($"/api/v1/optimization-runs/{runA.Id}/trade-proposals", new { })).ReadAsync<TradeProposalDto>();
        Assert.Equal(a.Id, proposalA.PortfolioId);
        var foreign = await _alice.PostJsonAsync($"/api/v1/portfolios/{b.Id}/rebalance-preview", new RebalancePreviewRequest { OptimizationRunId = runA.Id });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);

        // A run or a proposal changes no holdings; a booking in A changes only A.
        Assert.DoesNotContain((await HoldingsAsync(_alice, a.Id)).Holdings, h => h.Quantity > 0);
        await BookAsync(_alice, a.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 10, Price = 150m, Fee = 1m });
        Assert.Equal(10m, (await HoldingsAsync(_alice, a.Id)).Holdings.Single(h => h.Quantity > 0).Quantity);
        Assert.DoesNotContain((await HoldingsAsync(_alice, b.Id)).Holdings, h => h.Quantity > 0);
        Assert.Equal(100_000m, (await HoldingsAsync(_alice, b.Id)).Summary.CashBalance);
        var journalB = await (await _alice.GetAsync($"/api/v1/portfolios/{b.Id}/journal")).ReadAsync<PagedResult<PortfolioTransactionDto>>();
        Assert.Equal(0, journalB.TotalCount);
    }

    // ------------------------------------------------------------------ manual transactions and accounting

    [Fact]
    public async Task ManualTransactions_FollowTheAccountingRules_AndTheLedgerReconciles()
    {
        var p = await CreateAsync(_alice, "Books", ["AAPL", "MSFT"], cash: 10_000m);

        var buy = await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "aapl", Quantity = 10, Price = 100m, Fee = 1m, Note = "first lot" });
        Assert.Equal(-1_001m, buy.CashAmount);
        Assert.Equal(8_999m, buy.CashBalanceAfter);
        Assert.Equal("AAPL", buy.Symbol);
        Assert.NotNull(buy.ExecutionId);

        // Rejected bookings change nothing at all.
        async Task AssertRejected(RecordTransactionRequest body, HttpStatusCode expected)
        {
            var before = await HoldingsAsync(_alice, p.Id);
            var journalBefore = (await (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}/journal")).ReadAsync<PagedResult<PortfolioTransactionDto>>()).TotalCount;
            Assert.Equal(expected, (await RecordAsync(_alice, p.Id, body)).StatusCode);
            var after = await HoldingsAsync(_alice, p.Id);
            Assert.Equal(before.Summary.CashBalance, after.Summary.CashBalance);
            Assert.Equal(before.Holdings.Sum(h => h.Quantity), after.Holdings.Sum(h => h.Quantity));
            Assert.Equal(journalBefore, (await (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}/journal")).ReadAsync<PagedResult<PortfolioTransactionDto>>()).TotalCount);
        }
        await AssertRejected(new() { Type = PortfolioTransactionType.Sell, Symbol = "AAPL", Quantity = 15, Price = 100m }, (HttpStatusCode)422);   // more than held
        await AssertRejected(new() { Type = PortfolioTransactionType.Sell, Symbol = "MSFT", Quantity = 1, Price = 100m }, (HttpStatusCode)422);    // never held
        await AssertRejected(new() { Type = PortfolioTransactionType.Buy, Symbol = "MSFT", Quantity = 1000, Price = 100m }, (HttpStatusCode)422);  // insufficient cash
        await AssertRejected(new() { Type = PortfolioTransactionType.Withdrawal, Amount = 20_000m }, (HttpStatusCode)422);
        await AssertRejected(new() { Type = PortfolioTransactionType.Dividend, Symbol = "MSFT", Amount = 5m }, (HttpStatusCode)422);              // never held
        await AssertRejected(new() { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 1 }, HttpStatusCode.BadRequest);              // no price
        await AssertRejected(new() { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 1.5m, Price = 10m }, HttpStatusCode.BadRequest); // whole shares only
        await AssertRejected(new() { Type = PortfolioTransactionType.Buy, Symbol = "NOPE", Quantity = 1, Price = 10m }, HttpStatusCode.BadRequest);
        await AssertRejected(new() { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = -1, Price = 10m }, HttpStatusCode.BadRequest);
        await AssertRejected(new() { Type = PortfolioTransactionType.Deposit }, HttpStatusCode.BadRequest);
        await AssertRejected(new() { Type = PortfolioTransactionType.Deposit, Amount = 10m, Date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1) }, HttpStatusCode.BadRequest);
        await AssertRejected(new() { Type = PortfolioTransactionType.Deposit, Amount = 10m, Date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-10) }, HttpStatusCode.BadRequest); // before latest booking
        Assert.Equal(HttpStatusCode.BadRequest, (await RecordAsync(_alice, p.Id, new() { Type = PortfolioTransactionType.Deposit, Amount = 1m }, key: "")).StatusCode);

        // Sell part of the position: weighted-average cost (fees capitalized), realized P&L after the sell fee.
        var sell = await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Sell, Symbol = "AAPL", Quantity = 4, Price = 110m, Fee = 1m });
        Assert.Equal(439m, sell.CashAmount);
        Assert.Equal(440m - 1m - 4m * 100.1m, sell.RealizedPnl);

        await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Withdrawal, Amount = 1_000m });
        var deposit = await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Deposit, Amount = 500m });
        await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Dividend, Symbol = "AAPL", Amount = 5.25m });
        var fee = await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Fee, Amount = 2m, Note = "custody" });

        var expectedCash = 10_000m - 1_001m + 439m - 1_000m + 500m + 5.25m - 2m;
        var holdings = await HoldingsAsync(_alice, p.Id);
        Assert.Equal(expectedCash, holdings.Summary.CashBalance);
        Assert.Equal(expectedCash, fee.CashBalanceAfter);
        Assert.Equal(expectedCash, await LedgerSumAsync(_alice, p.Id));
        var aapl = holdings.Holdings.Single(h => h.Symbol == "AAPL");
        Assert.Equal(6m, aapl.Quantity);
        Assert.Equal(100.1m, aapl.AverageCost, 6);
        // Contributions are deposits − withdrawals; the dividend and fee are not contributions.
        Assert.Equal(10_000m - 1_000m + 500m, holdings.Summary.NetContributions);

        var journal = await (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}/journal")).ReadAsync<PagedResult<PortfolioTransactionDto>>();
        Assert.Equal(6, journal.TotalCount);
        Assert.Equal(PortfolioTransactionType.Fee, journal.Items[0].Type);
        Assert.Equal("first lot", journal.Items.Single(t => t.Id == buy.Id).Note);

        // Reversal of a deposit: a new opposite booking; the original stays and cannot be reversed twice.
        var reversal = await (await _alice.SendAsync(WithKey(HttpMethod.Post, $"/api/v1/portfolios/{p.Id}/journal/{deposit.Id}/reverse", new ReverseTransactionRequest())))
            .EnsureStatus(HttpStatusCode.Created).ReadAsync<PortfolioTransactionDto>();
        Assert.Equal(-500m, reversal.CashAmount);
        Assert.Equal(deposit.Id, reversal.ReversesId);
        Assert.Equal(expectedCash - 500m, await LedgerSumAsync(_alice, p.Id));
        Assert.Equal(HttpStatusCode.Conflict, (await _alice.SendAsync(WithKey(HttpMethod.Post, $"/api/v1/portfolios/{p.Id}/journal/{deposit.Id}/reverse", new ReverseTransactionRequest()))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _alice.SendAsync(WithKey(HttpMethod.Post, $"/api/v1/portfolios/{p.Id}/journal/{reversal.Id}/reverse", new ReverseTransactionRequest()))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await _alice.SendAsync(WithKey(HttpMethod.Post, $"/api/v1/portfolios/{p.Id}/journal/{buy.Id}/reverse", new ReverseTransactionRequest()))).StatusCode);
        var after = await (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}/journal")).ReadAsync<PagedResult<PortfolioTransactionDto>>();
        Assert.Equal(reversal.Id, after.Items.Single(t => t.Id == deposit.Id).ReversedById);
        Assert.Equal(HoldingsTotal(await HoldingsAsync(_alice, p.Id)), HoldingsTotal(holdings));
    }

    private static decimal HoldingsTotal(HoldingsResponse h) => h.Holdings.Sum(x => x.Quantity);

    private static HttpRequestMessage WithKey<T>(HttpMethod method, string url, T body, string? key = null)
    {
        var r = new HttpRequestMessage(method, url) { Content = new StringContent(JsonSerializer.Serialize(body, ApiFactory.Json), System.Text.Encoding.UTF8, "application/json") };
        r.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return r;
    }

    [Fact]
    public async Task RepeatedSubmission_WithTheSameKey_BooksOnce()
    {
        var p = await CreateAsync(_alice, "Idempotent", ["AAPL", "MSFT"], cash: 10_000m);
        var body = new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 2, Price = 100m };
        var first = await (await RecordAsync(_alice, p.Id, body, "same-key")).EnsureStatus(HttpStatusCode.Created).ReadAsync<PortfolioTransactionDto>();
        var second = await (await RecordAsync(_alice, p.Id, body, "same-key")).EnsureStatus(HttpStatusCode.Created).ReadAsync<PortfolioTransactionDto>();
        Assert.False(first.IdempotentReplay);
        Assert.True(second.IdempotentReplay);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(2m, (await HoldingsAsync(_alice, p.Id)).Holdings.Single(h => h.Quantity > 0).Quantity);
        Assert.Equal(HttpStatusCode.Conflict,
            (await RecordAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Deposit, Amount = 5m }, "same-key")).StatusCode);
    }

    [Fact]
    public async Task ForeignCurrencyTrade_UsesTheDatedReferenceRate()
    {
        var p = await CreateAsync(_alice, "EUR book", ["AAPL", "SAP.DE"], currency: "EUR", cash: 10_000m);
        var buy = await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 3, Price = 100m });
        Assert.Equal("USD", buy.Currency);
        Assert.NotEqual(1m, buy.FxRate);
        Assert.NotNull(buy.FxRateDate);
        Assert.NotNull(buy.FxSource);
        Assert.Equal(-Math.Round(3 * 100m * buy.FxRate, 6), buy.CashAmount);
    }

    // ------------------------------------------------------------------ performance with cash flows

    [Fact]
    public async Task Performance_RemovesDepositsAndWithdrawals_ButCountsDividends()
    {
        // Three portfolios with the same trade 60 trading days ago; history is written directly (bookings cannot be backdated via the API).
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-90);
        Guid plain, withFlows, withDividend;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var aapl = await db.Assets.SingleAsync(a => a.Symbol == "AAPL");
            var source = (await db.Settings.SingleAsync()).ActiveProvider;
            var close = await db.HistoricalPrices.Where(x => x.AssetId == aapl.Id && x.Source == source && x.Date >= start).OrderBy(x => x.Date).FirstAsync();
            var day = close.Date;
            var t0 = day.ToDateTime(new TimeOnly(20, 0), DateTimeKind.Utc);

            Portfolio Make(string name)
            {
                var p = new Portfolio { Id = Guid.NewGuid(), OwnerId = _aliceUser.Id, Name = name, CreatedAtUtc = t0.AddHours(-1), UpdatedAtUtc = t0 };
                p.Deposit(10_000m, t0.AddHours(-1), "initial");
                p.Buy(aapl, 1, close.Close, day, 0m, Guid.NewGuid(), t0);
                db.Portfolios.Add(p);
                return p;
            }
            var p1 = Make("plain");
            var p2 = Make("flows");
            // A large deposit on a Saturday and a withdrawal three weeks later: external flows, not gains or losses.
            var saturday = day.AddDays(14);
            while (saturday.DayOfWeek != DayOfWeek.Saturday) saturday = saturday.AddDays(1);
            p2.Deposit(1_000_000m, saturday.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc), "big deposit");
            p2.Withdraw(500_000m, saturday.AddDays(21).ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc), "withdrawal");
            var p3 = Make("dividend");
            p3.ReceiveDividend(aapl, 100m, day.AddDays(10).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc), "dividend");
            await db.SaveChangesAsync();
            (plain, withFlows, withDividend) = (p1.Id, p2.Id, p3.Id);
        }

        async Task<PerformanceDto> Perf(Guid id) => await (await _alice.GetAsync($"/api/v1/portfolios/{id}/performance")).ReadAsync<PerformanceDto>();
        var a = await Perf(plain);
        var b = await Perf(withFlows);
        var c = await Perf(withDividend);
        Assert.NotNull(a.TotalReturn.Value);
        // Value jumps by ~1,000,000 but the flows are not returns: counting them would show thousands of percent.
        Assert.True(b.Series[^1].Value > 500_000);
        Assert.InRange(b.TotalReturn.Value!.Value, -0.5, 0.5);
        // What may differ is only AAPL's weight (a few % in the plain portfolio, ~0 % after the deposit), so the gap is at most
        // AAPL's largest weight times its largest move – derived from the data, because the simulated prices depend on the date.
        var aaplStart = a.Series[0].Value - a.Series[0].Cash!.Value;
        var maxWeight = a.Series.Max(s => (s.Value - s.Cash!.Value) / s.Value);
        var maxMove = a.Series.Max(s => Math.Abs((s.Value - s.Cash!.Value) / aaplStart - 1));
        var bound = 2 * maxWeight * maxMove + 0.002;
        Assert.InRange(b.TotalReturn.Value!.Value - a.TotalReturn.Value!.Value, -bound, bound);
        // The deposit booked on a Saturday is applied (not dropped) and shows in the cash series.
        Assert.Equal(10_000d - (a.Series[0].Value - a.Series[0].Cash!.Value) + 500_000d, b.Series[^1].Cash!.Value, 2);
        // A dividend is income: about +1 % on a 10,000 portfolio.
        Assert.InRange(c.TotalReturn.Value!.Value - a.TotalReturn.Value!.Value, 0.008, 0.012);
        Assert.Contains("never counted as gains or losses", a.Methodology);
    }

    // ------------------------------------------------------------------ lifecycle

    [Fact]
    public async Task Archive_KeepsHistoryReadable_BlocksChanges_AndDeleteRemovesIt()
    {
        var p = await CreateAsync(_alice, "Lifecycle", ["AAPL", "MSFT"], cash: 10_000m);
        await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 1, Price = 100m });
        var proposal = await (await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/rebalance-preview",
            new RebalancePreviewRequest { TargetWeights = new Dictionary<string, double> { ["MSFT"] = 0.5 } })).ReadAsync<TradeProposalDto>();

        var renamed = await (await _alice.PutJsonAsync($"/api/v1/portfolios/{p.Id}/details", new UpdatePortfolioDetailsRequest { Name = "Renamed", Description = "purpose" }))
            .ReadAsync<PortfolioDto>();
        Assert.Equal(("Renamed", "purpose"), (renamed.Name, renamed.Description));
        Assert.Equal(p.Settings.Universe, renamed.Settings.Universe);

        var archived = await (await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/archive", new { })).ReadAsync<PortfolioDto>();
        Assert.Equal("Archived", archived.Status);
        Assert.Equal((HttpStatusCode)422, (await RecordAsync(_alice, p.Id, new() { Type = PortfolioTransactionType.Deposit, Amount = 1m })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs", new RunOptimizationRequest())).StatusCode);
        var execute = WithKey(HttpMethod.Post, $"/api/v1/portfolios/{p.Id}/paper-trades", new ExecutePaperTradesRequest { ProposalId = proposal.Id, Confirm = true });
        Assert.Equal((HttpStatusCode)422, (await _alice.SendAsync(execute)).StatusCode);
        // Still readable, and listed as archived (not in the active total).
        Assert.Equal(1m, (await HoldingsAsync(_alice, p.Id)).Holdings.Single(h => h.Quantity > 0).Quantity);
        var overview = await (await _alice.GetAsync("/api/v1/portfolios/overview")).ReadAsync<PortfolioOverviewDto>();
        Assert.Equal("Archived", overview.Portfolios.Single(x => x.Id == p.Id).Status);
        Assert.Equal(0, overview.ActivePortfolios);
        Assert.Equal(1, overview.ArchivedPortfolios);

        (await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/restore", new { })).EnsureStatus(HttpStatusCode.OK);
        await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Deposit, Amount = 1m });
        await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/archive", new { });
        Assert.Equal(HttpStatusCode.NoContent, (await _alice.DeleteAsync($"/api/v1/portfolios/{p.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}")).StatusCode);
    }

    [Fact]
    public async Task ActivePortfolio_CanBeDeleted_WithItsHistory()
    {
        var p = await CreateAsync(_alice, "Delete me", ["AAPL", "MSFT"], cash: 10_000m);
        await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 1, Price = 100m });
        var run = await (await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs", new RunOptimizationRequest())).ReadAsync<OptimizationRunDto>();

        Assert.Equal(HttpStatusCode.NoContent, (await _alice.DeleteAsync($"/api/v1/portfolios/{p.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _alice.GetAsync($"/api/v1/optimization-runs/{run.Id}")).StatusCode);
    }

    [Fact]
    public async Task MathOptimization_CanBeDeleted_ProposalsStayWithoutTheLink()
    {
        var p = await CreateAsync(_alice, "Runs", ["AAPL", "MSFT", "JPM", "XOM"], cash: 10_000m);
        var minVar = new RunOptimizationRequest { Settings = p.Settings with { Objective = ObjectiveKind.MinimumVariance } };
        var run = await (await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs", minVar)).ReadAsync<OptimizationRunDto>();
        Assert.True(run.Status == OptimizationRunStatus.Succeeded, run.Message);
        var kept = await (await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs", minVar)).ReadAsync<OptimizationRunDto>();
        var proposal = await (await _alice.PostJsonAsync($"/api/v1/optimization-runs/{run.Id}/trade-proposals", new { })).ReadAsync<TradeProposalDto>();

        Assert.Equal(HttpStatusCode.NotFound, (await _bob.DeleteAsync($"/api/v1/optimization-runs/{run.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _alice.DeleteAsync($"/api/v1/optimization-runs/{run.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _alice.GetAsync($"/api/v1/optimization-runs/{run.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _alice.GetAsync($"/api/v1/optimization-runs/{kept.Id}")).StatusCode);
        var after = await (await _alice.GetAsync($"/api/v1/trade-proposals/{proposal.Id}")).ReadAsync<TradeProposalDto>();
        Assert.Null(after.OptimizationRunId);

        // An archived portfolio is read-only: its runs cannot be deleted.
        Assert.True((await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/archive", new { })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _alice.DeleteAsync($"/api/v1/optimization-runs/{kept.Id}")).StatusCode);
    }

    [Fact]
    public async Task QuoteRefresh_CoversOnlyTheOpenPositions()
    {
        var p = await CreateAsync(_alice, "Refresh", ["AAPL", "MSFT"], cash: 10_000m);
        var empty = await (await _alice.PostAsync($"/api/v1/portfolios/{p.Id}/quotes/refresh", null)).ReadAsync<QuoteRefreshResultDto>();
        Assert.Empty(empty.Items);

        await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 1, Price = 100m });
        var result = await (await _alice.PostAsync($"/api/v1/portfolios/{p.Id}/quotes/refresh", null)).ReadAsync<QuoteRefreshResultDto>();
        Assert.Equal("AAPL", Assert.Single(result.Items).Symbol);
    }

    // ------------------------------------------------------------------ cross-user protection

    [Fact]
    public async Task AnotherUser_CannotReadOrChangeAnyPartOfAPortfolio()
    {
        var p = await CreateAsync(_alice, "Private", ["AAPL", "MSFT"], cash: 10_000m);
        var buy = await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 1, Price = 100m });
        var deposit = await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Deposit, Amount = 50m });
        var run = await (await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs", new RunOptimizationRequest())).ReadAsync<OptimizationRunDto>();

        foreach (var url in new[]
                 {
                     $"/api/v1/portfolios/{p.Id}", $"/api/v1/portfolios/{p.Id}/holdings", $"/api/v1/portfolios/{p.Id}/journal",
                     $"/api/v1/portfolios/{p.Id}/transactions", $"/api/v1/portfolios/{p.Id}/cash-ledger", $"/api/v1/portfolios/{p.Id}/orders",
                     $"/api/v1/portfolios/{p.Id}/performance", $"/api/v1/portfolios/{p.Id}/risk", $"/api/v1/portfolios/{p.Id}/optimization-runs",
                     $"/api/v1/portfolios/{p.Id}/trade-proposals", $"/api/v1/optimization-runs/{run.Id}", $"/api/v1/portfolios/{p.Id}/news",
                 })
            Assert.True((await _bob.GetAsync(url)).StatusCode == HttpStatusCode.NotFound, url);

        Assert.Equal(HttpStatusCode.NotFound, (await RecordAsync(_bob, p.Id, new() { Type = PortfolioTransactionType.Deposit, Amount = 1m })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.SendAsync(WithKey(HttpMethod.Post, $"/api/v1/portfolios/{p.Id}/journal/{deposit.Id}/reverse", new ReverseTransactionRequest()))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.PutJsonAsync($"/api/v1/portfolios/{p.Id}/details", new UpdatePortfolioDetailsRequest { Name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.PostJsonAsync($"/api/v1/portfolios/{p.Id}/archive", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.PostJsonAsync($"/api/v1/portfolios/{p.Id}/restore", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.DeleteAsync($"/api/v1/portfolios/{p.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.PostAsync($"/api/v1/portfolios/{p.Id}/quotes/refresh", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs", new RunOptimizationRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.PostJsonAsync($"/api/v1/optimization-runs/{run.Id}/trade-proposals", new { })).StatusCode);

        var bobs = await (await _bob.GetAsync("/api/v1/portfolios/overview")).ReadAsync<PortfolioOverviewDto>();
        Assert.Empty(bobs.Portfolios);
        // Nothing changed for Alice.
        var holdings = await HoldingsAsync(_alice, p.Id);
        Assert.Equal(10_000m - 100m + 50m, holdings.Summary.CashBalance);
        Assert.Equal(buy.Quantity, holdings.Holdings.Single(h => h.Quantity > 0).Quantity);
        Assert.Equal("Private", (await (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}")).ReadAsync<PortfolioDto>()).Name);
    }

    [Fact]
    public async Task Activity_ListsEverythingThatChangedThePortfolio_OnceEach_WithItsSource()
    {
        var p = await CreateAsync(_alice, "Activity", ["AAPL", "MSFT"], cash: 10_000m);
        var deposit = await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Deposit, Amount = 500m });
        var buy = await BookAsync(_alice, p.Id, new RecordTransactionRequest { Type = PortfolioTransactionType.Buy, Symbol = "AAPL", Quantity = 2, Price = 100m, Fee = 1m });
        var proposal = await (await _alice.PostJsonAsync($"/api/v1/portfolios/{p.Id}/rebalance-preview",
            new RebalancePreviewRequest { TargetWeights = new Dictionary<string, double> { ["MSFT"] = 0.3 } })).ReadAsync<TradeProposalDto>();
        (await _alice.SendAsync(WithKey(HttpMethod.Post, $"/api/v1/portfolios/{p.Id}/paper-trades",
            new ExecutePaperTradesRequest { ProposalId = proposal.Id, Confirm = true }))).EnsureStatus(HttpStatusCode.OK);

        var list = await (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}/activity")).ReadAsync<PagedResult<PortfolioActivityDto>>();
        var executions = await (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}/transactions")).ReadAsync<PagedResult<TransactionDto>>();
        // Every trade once (hand-booked and executed), plus the two deposits – no orders, settlements or trade commissions.
        Assert.Equal(executions.TotalCount + 2, list.TotalCount);
        Assert.DoesNotContain(list.Items, a => a.Kind == "Fee");
        Assert.Equal(list.Items.OrderByDescending(a => a.AtUtc).Select(a => a.Id), list.Items.Select(a => a.Id)); // newest first

        Assert.Single(list.Items, a => a.Kind == "Deposit" && a.Source == ActivitySource.StartingCash && a.Amount == 10_000m && !a.CanReverse);
        var dep = Assert.Single(list.Items, a => a.Kind == "Deposit" && a.Source == ActivitySource.BookedByHand);
        Assert.Equal((500m, deposit.Id, true), (dep.Amount, dep.JournalId, dep.CanReverse));
        var hand = Assert.Single(list.Items, a => a.Kind == "Buy" && a.Source == ActivitySource.BookedByHand);
        Assert.Equal(("AAPL", 2m, 1m, -201m, buy.Id, false), (hand.Symbol, hand.Quantity, hand.Fees, hand.Amount, hand.JournalId, hand.CanReverse));
        // The rebalance sold the AAPL (not in the target) and bought MSFT: both trades name the proposal.
        var executed = list.Items.Where(a => a.Source == ActivitySource.TradeProposal).ToList();
        Assert.Equal(["Buy MSFT", "Sell AAPL"], executed.Select(a => $"{a.Kind} {a.Symbol}").Order());
        Assert.All(executed, a => Assert.Equal(proposal.Id, a.ProposalId));
        Assert.True(executed.Single(a => a.Kind == "Buy").Amount < 0);
        Assert.True(executed.Single(a => a.Kind == "Sell").Amount > 0);

        // A reversal shows on both rows; the reversed deposit can no longer be reversed.
        (await _alice.SendAsync(WithKey(HttpMethod.Post, $"/api/v1/portfolios/{p.Id}/journal/{deposit.Id}/reverse", new ReverseTransactionRequest())))
            .EnsureStatus(HttpStatusCode.Created);
        var after = await (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}/activity")).ReadAsync<PagedResult<PortfolioActivityDto>>();
        var original = after.Items.Single(a => a.Id == dep.Id);
        Assert.Equal((true, false), (original.Reversed, original.CanReverse));
        var undo = Assert.Single(after.Items, a => a.Reversal);
        Assert.Equal(("Reversal", -500m, false), (undo.Kind, undo.Amount, undo.CanReverse));
        Assert.StartsWith("Reversal of the deposit", undo.Note);

        // Another user's portfolio does not exist for them.
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.GetAsync($"/api/v1/portfolios/{p.Id}/activity")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.GetAsync($"/api/v1/portfolios/{p.Id}/activity?pageSize=501")).StatusCode);
    }
}
