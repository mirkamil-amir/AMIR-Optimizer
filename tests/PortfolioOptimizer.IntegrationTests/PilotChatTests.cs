using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.Pilot;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.Llm;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>
/// Matrix Pilot's chat (D-88, AMIR-73): administrators only, conversations private to their owner, the tool loop with its
/// limits, tools that use the owner-scoped services (AMIR-74: analyses only as unsaved drafts), and honest failures. The model is the scripted
/// <see cref="MockChatModel"/> (a test script, not an AI).
/// </summary>
public sealed class PilotChatTests(PilotChatTests.Shared shared) : IClassFixture<PilotChatTests.Shared>, IAsyncLifetime
{
    public sealed class Shared : SharedApi
    {
        protected override Task SeedAsync(HttpClient admin) => SyncAsync(admin, 3, "AAPL", "MSFT", "SPY");
    }

    private readonly ApiFactory _factory = shared.Factory;
    private HttpClient _admin = null!;
    private MockChatModel _model = null!;

    public async Task InitializeAsync()
    {
        _admin = await _factory.CreateAdminSessionAsync();
        _model = _factory.Services.GetRequiredService<MockChatModel>();
        _model.Reset();
        _model.IsAvailable = true;
    }

    public Task DisposeAsync()
    {
        _admin.Dispose();
        _model.Reset();
        return Task.CompletedTask;
    }

    private static Task<HttpResponseMessage> Start(HttpClient client, string text) =>
        client.PostJsonAsync("/api/v1/pilot/conversations", new SendPilotMessageRequest { Text = text });

    private async Task<PortfolioDto> CreatePortfolioAsync(HttpClient client, string name) =>
        await (await client.PostJsonAsync("/api/v1/portfolios", new CreatePortfolioRequest
        {
            Name = name, InitialInvestment = 10_000m, BaseCurrency = "USD",
            Settings = new PortfolioSettingsDto { Universe = ["AAPL", "MSFT"], MaxWeight = 0.6, LookbackDays = 252 },
        })).EnsureStatus(HttpStatusCode.Created).ReadAsync<PortfolioDto>();

    [Fact]
    public async Task OnlyAdministrators_UsePilot()
    {
        using var anonymous = _factory.CreateSession();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/pilot/status")).StatusCode);
        var (user, _) = await _factory.CreateApprovedUserAsync(_admin);
        using (user)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/pilot/status")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/v1/pilot/conversations")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Start(user, "hello")).StatusCode);
        }
        Assert.Empty(_model.Requests); // nothing reached the model

        var status = await (await _admin.GetAsync("/api/v1/pilot/status")).ReadAsync<PilotStatusDto>();
        Assert.True(status.Available);
        Assert.True(status.IsTestScript);
        Assert.All(status.Tools, t => Assert.Contains(t.Kind, new[] { "Read", "Analyze", "Act" }));
        // Act tools only prepare (AMIR-76); there is no tool that confirms – only the owner's own request does.
        Assert.Contains(status.Tools, t => t.Name == "execute_trades" && t.Kind == "Act");
        Assert.DoesNotContain(status.Tools, t => t.Name.Contains("confirm"));
        Assert.Contains(status.Tools, t => t.Name == "run_optimization" && t.Kind == "Analyze");
        Assert.Contains(status.Tools, t => t.Name == "get_portfolio");
    }

    [Fact]
    public async Task ToolLoop_ReadsThePortfolio_StoresEveryStep_AndAnswers()
    {
        var portfolio = await CreatePortfolioAsync(_admin, "Pilot read test");
        _model.EnqueueToolCall("get_portfolio", new { portfolioId = portfolio.Id });
        _model.EnqueueText("Your portfolio holds only cash.");

        var c = await (await Start(_admin, "What is in my portfolio Pilot read test?")).EnsureStatus(HttpStatusCode.Created).ReadAsync<PilotConversationDto>();

        Assert.Equal("What is in my portfolio Pilot read test?", c.Title);
        Assert.Equal(["user", "assistant", "tool", "assistant"], c.Messages.Select(m => m.Role));
        var call = Assert.Single(c.Messages[1].ToolCalls);
        Assert.Equal("Read a portfolio", call.Label);
        Assert.Equal("Read a portfolio", c.Messages[2].ToolName);
        Assert.False(c.Messages[2].Failed);
        Assert.Contains("Pilot read test", c.Messages[2].Content);
        Assert.Equal("Your portfolio holds only cash.", c.Messages[3].Content);
        Assert.Equal("Mock/test-script", c.Messages[3].Model);

        // The model got Matrix's instructions, the tools, and the tool result before its answer.
        Assert.Equal(2, _model.Requests.Count);
        var first = _model.Requests[0];
        Assert.Equal(ChatRole.System, first.Messages[0].Role);
        Assert.Contains("Every number you state must come from a tool result", first.Messages[0].Content);
        Assert.Contains(first.Tools, t => t.Name == "search_instruments");
        var second = _model.Requests[1];
        Assert.Equal(ChatRole.Tool, second.Messages[^1].Role);
        Assert.Equal(call.Id, second.Messages[^1].ToolCallId);

        // The conversation is listed and can be continued with its history.
        var list = await (await _admin.GetAsync("/api/v1/pilot/conversations")).ReadAsync<List<PilotConversationSummaryDto>>();
        Assert.Contains(list, x => x.Id == c.Id && x.Messages == 3);
        _model.EnqueueText("Still only cash.");
        var next = await (await _admin.PostJsonAsync($"/api/v1/pilot/conversations/{c.Id}/messages", new SendPilotMessageRequest { Text = "And now?" }))
            .EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        Assert.Equal(6, next.Messages.Count);
        Assert.Equal(6, _model.Requests[^1].Messages.Count); // system + the five stored entries before the answer
    }

    [Fact]
    public async Task Tools_AreOwnerScoped_AnotherUsersPortfolioIsNotFound()
    {
        var (user, _) = await _factory.CreateApprovedUserAsync(_admin);
        using (user)
        {
            var foreign = await CreatePortfolioAsync(user, "Someone else's");
            _model.EnqueueToolCall("get_portfolio", new { portfolioId = foreign.Id });
            _model.EnqueueText("I could not find that portfolio.");
            var c = await (await Start(_admin, "Show me the other portfolio")).ReadAsync<PilotConversationDto>();
            var result = c.Messages.Single(m => m.Role == "tool");
            Assert.True(result.Failed);
            Assert.Contains("not found", result.Content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Someone else", result.Content);
        }
    }

    [Fact]
    public async Task Conversations_ArePrivateToTheirOwner()
    {
        _model.EnqueueText("Hello.");
        var mine = await (await Start(_admin, "Hello")).ReadAsync<PilotConversationDto>();

        // A second administrator sees nothing of it.
        var (other, info) = await _factory.CreateApprovedUserAsync(_admin);
        other.Dispose();
        (await _admin.PutJsonAsync($"/api/v1/admin/users/{info.Id}/roles", new UpdateUserRolesRequest { Roles = [Roles.Administrator] }))
            .EnsureStatus(HttpStatusCode.OK);
        using var otherAdmin = _factory.CreateSession();
        await otherAdmin.LoginAsync(info.Email, ApiFactory.UserPassword);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.GetAsync($"/api/v1/pilot/conversations/{mine.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await otherAdmin.PostJsonAsync($"/api/v1/pilot/conversations/{mine.Id}/messages", new SendPilotMessageRequest { Text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.DeleteAsync($"/api/v1/pilot/conversations/{mine.Id}")).StatusCode);
        Assert.DoesNotContain(await (await otherAdmin.GetAsync("/api/v1/pilot/conversations")).ReadAsync<List<PilotConversationSummaryDto>>(), x => x.Id == mine.Id);

        (await _admin.DeleteAsync($"/api/v1/pilot/conversations/{mine.Id}")).EnsureStatus(HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.GetAsync($"/api/v1/pilot/conversations/{mine.Id}")).StatusCode);
    }

    [Fact]
    public async Task ModelFailure_IsRecordedByMatrix_NeverAnsweredInItsPlace_AndLeftOutOfTheHistory()
    {
        _model.EnqueueFailure(LlmFailure.RateLimited);
        var c = await (await Start(_admin, "Hello")).EnsureStatus(HttpStatusCode.Created).ReadAsync<PilotConversationDto>();
        var failure = c.Messages[^1];
        Assert.Equal("assistant", failure.Role);
        Assert.True(failure.Failed);
        Assert.StartsWith("Pilot could not answer:", failure.Content);
        Assert.Null(failure.Model);

        _model.EnqueueText("Hello again.");
        await _admin.PostJsonAsync($"/api/v1/pilot/conversations/{c.Id}/messages", new SendPilotMessageRequest { Text = "Try again" });
        Assert.DoesNotContain(_model.Requests[^1].Messages, m => m.Content?.StartsWith("Pilot could not answer") == true);
    }

    [Fact]
    public async Task UnknownToolAndBadArguments_BecomeErrorsTheModelCanRead()
    {
        _model.EnqueueToolCall("delete_everything", new { });
        _model.EnqueueToolCall("get_instrument", new { range = "1Y" }); // symbol missing
        _model.EnqueueText("Done.");
        var c = await (await Start(_admin, "Do something")).ReadAsync<PilotConversationDto>();
        var results = c.Messages.Where(m => m.Role == "tool").ToList();
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.True(r.Failed));
        Assert.Contains("no tool named delete_everything", results[0].Content);
        Assert.Contains("symbol is required", results[1].Content);
        Assert.Equal("Done.", c.Messages[^1].Content);
    }

    [Fact]
    public async Task ToolBudget_EndsWithAnAnswerWithoutTools()
    {
        for (var i = 0; i < PilotChatService.MaxRounds - 1; i++) _model.EnqueueToolCall("list_portfolios", new { });
        _model.EnqueueText("Summary.");
        var c = await (await Start(_admin, "Loop")).ReadAsync<PilotConversationDto>();
        Assert.Equal(PilotChatService.MaxRounds, _model.Requests.Count);
        Assert.Empty(_model.Requests[^1].Tools); // the last call offers no tools
        Assert.Contains(_model.Requests[^1].Messages, m => m.Role == ChatRole.System && m.Content!.Contains("tool budget"));
        Assert.Equal("Summary.", c.Messages[^1].Content);
    }

    [Fact]
    public async Task SearchAndInstrumentTools_ReturnStoredCatalogueData()
    {
        _model.EnqueueToolCall("search_instruments", new { query = "AAPL", kind = "stock", limit = 5 });
        _model.EnqueueToolCall("get_instrument", new { symbol = "AAPL", range = "1Y" });
        _model.EnqueueText("Apple.");
        var c = await (await Start(_admin, "Tell me about Apple")).ReadAsync<PilotConversationDto>();
        var results = c.Messages.Where(m => m.Role == "tool").ToList();
        Assert.All(results, r => Assert.False(r.Failed, r.Content));
        using var search = JsonDocument.Parse(results[0].Content!);
        Assert.Contains(search.RootElement.GetProperty("items").EnumerateArray(), i => i.GetProperty("symbol").GetString() == "AAPL");
        using var instrument = JsonDocument.Parse(results[1].Content!);
        Assert.Equal("AAPL", instrument.RootElement.GetProperty("symbol").GetString());
        Assert.True(instrument.RootElement.GetProperty("history").GetProperty("points").GetArrayLength() > 1);
    }

    [Fact]
    public async Task LongSearches_ComeAsACompactTable_AndOneAnswerRunsAtMost20Tools()
    {
        // A whole sector in one search (AMIR-78): compact rows, each price with its date and kind, within the result limit.
        _model.EnqueueToolCall("search_instruments", new { sector = "Information Technology", kind = "stock", limit = 100 });
        _model.EnqueueText("A list.");
        var c = await (await Start(_admin, "List technology stocks")).ReadAsync<PilotConversationDto>();
        var result = Result(c.Messages.Single(m => m.Role == "tool"));
        Assert.True(result.GetProperty("matches").GetInt32() > 25, result.ToString());
        var columns = result.GetProperty("columns").EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Equal(["symbol", "name", "kind", "sector", "exchange", "currency", "price", "priceDate", "priceKind", "storedDays", "flags"], columns);
        var rows = result.GetProperty("rows").EnumerateArray().ToList();
        Assert.InRange(rows.Count, 26, PilotToolbox.MaxSearchResults);
        Assert.All(rows, r => Assert.Equal("Information Technology", r[3].GetString()));
        // Matrix marks short history itself (under 252 stored days), so the model need not judge it.
        Assert.All(rows, r => Assert.Equal(r[9].GetInt32() < 252, r[10].GetString()!.Contains("shortHistory")));
        Assert.Contains(rows, r => r[0].GetString() == "AAPL" && !r[10].GetString()!.Contains("shortHistory")); // 3 years seeded
        Assert.True(c.Messages.Single(m => m.Role == "tool").Content!.Length <= PilotChatService.MaxToolResultChars); // not cut off
        Assert.DoesNotContain("truncated", c.Messages.Single(m => m.Role == "tool").Content);

        // 25 calls asked for at once: 20 run.
        _model.Enqueue(_ => new ChatResponse(null, [.. Enumerable.Range(0, 25).Select(i => new ChatToolCall($"call_many_{i}", "list_markets", "{}"))], "test-script", 1, 1, 1));
        _model.EnqueueText("Done.");
        c = await (await Start(_admin, "Many")).ReadAsync<PilotConversationDto>();
        Assert.Equal(PilotChatService.MaxToolCalls, c.Messages.Count(m => m.Role == "tool"));
        Assert.Equal(20, PilotChatService.MaxToolCalls);

        // The markets arrive whole (they were cut off before), with the exact index codes and sector names to filter by.
        var markets = Result(c.Messages.First(m => m.Role == "tool"));
        Assert.Contains(markets.GetProperty("sectors").EnumerateArray(), s => s.GetString() == "Information Technology");
        Assert.Contains(markets.GetProperty("markets").EnumerateArray(), m => m.GetProperty("indices").EnumerateArray().Any(i => i.GetProperty("code").GetString() == "SP500"));
    }

    private static JsonElement Result(PilotMessageDto tool)
    {
        Assert.False(tool.Failed, tool.Content);
        return JsonDocument.Parse(tool.Content!).RootElement;
    }

    [Fact]
    public async Task AnalysisTools_RunBacktestAndCompare_AsUnsavedDrafts_StoringNothing()
    {
        var p = await CreatePortfolioAsync(_admin, "Pilot analysis");
        _model.EnqueueToolCall("check_optimization", new { portfolioId = p.Id, objective = "MinimumVariance" });
        _model.EnqueueToolCall("run_optimization", new { portfolioId = p.Id, objective = "MinimumVariance", maxWeight = 0.7 });
        _model.EnqueueText("Ran it.");
        var c = await (await Start(_admin, "Optimize Pilot analysis")).EnsureStatus(HttpStatusCode.Created).ReadAsync<PilotConversationDto>();
        var tools = c.Messages.Where(m => m.Role == "tool").ToList();
        Assert.Equal(["Check a Math Optimization setup", "Run a Math Optimization"], tools.Select(t => t.ToolName));
        Assert.True(Result(tools[0]).GetProperty("canRun").GetBoolean(), tools[0].Content);
        var run = Result(tools[1]);
        Assert.Equal("Succeeded", run.GetProperty("status").GetString());
        Assert.False(run.GetProperty("saved").GetBoolean());
        Assert.Contains("in-sample", run.GetProperty("estimates").GetProperty("basis").GetString());
        Assert.Equal(0.7, run.GetProperty("settings").GetProperty("maxWeight").GetDouble());
        var runId = run.GetProperty("optimizationId").GetGuid();
        Assert.Equal($"/portfolios/{p.Id}/optimize/{runId}", run.GetProperty("openInApp").GetString());

        // Two backtests of the draft over the same period, then compared side by side.
        var end = DateOnly.Parse(run.GetProperty("periodEnd").GetString()!);
        var start = end.AddYears(-1).ToString("yyyy-MM-dd");
        _model.EnqueueToolCall("backtest_optimization", new { optimizationId = runId, kind = "math", startDate = start, rebalance = "Monthly" });
        _model.EnqueueToolCall("backtest_optimization", new { optimizationId = runId, kind = "math", startDate = start, rebalance = "None" });
        _model.EnqueueText("Backtested.");
        var next = await (await _admin.PostJsonAsync($"/api/v1/pilot/conversations/{c.Id}/messages", new SendPilotMessageRequest { Text = "Backtest it" }))
            .EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        var backtests = next.Messages.Where(m => m.Role == "tool").TakeLast(2).Select(Result).ToList();
        Assert.All(backtests, b => Assert.Equal("Succeeded", b.GetProperty("status").GetString()));
        Assert.All(backtests, b => Assert.False(b.GetProperty("saved").GetBoolean()));
        Assert.Contains(backtests[0].GetProperty("series").EnumerateArray(), s => s.GetProperty("totalReturn").ValueKind == JsonValueKind.Number);

        _model.EnqueueToolCall("compare_backtests", new { backtestIds = backtests.Select(b => b.GetProperty("backtestId").GetGuid()) });
        _model.EnqueueText("Compared.");
        var compared = await (await _admin.PostJsonAsync($"/api/v1/pilot/conversations/{c.Id}/messages", new SendPilotMessageRequest { Text = "Compare" }))
            .ReadAsync<PilotConversationDto>();
        var comparison = Result(compared.Messages.Last(m => m.Role == "tool"));
        Assert.True(comparison.GetProperty("samePeriod").GetBoolean());
        Assert.Equal(2, comparison.GetProperty("backtests").GetArrayLength());

        // Nothing was stored: no saved run, no saved backtest, the portfolio's settings unchanged.
        Assert.Equal(0, (await (await _admin.GetAsync($"/api/v1/portfolios/{p.Id}/optimization-runs")).ReadAsync<PagedResult<OptimizationRunSummaryDto>>()).TotalCount);
        // The list shows the drafts' backtests first, marked unsaved (D-80).
        var listed = await (await _admin.GetAsync($"/api/v1/backtests?portfolioId={p.Id}")).ReadAsync<PagedResult<BacktestSummaryDto>>();
        Assert.Equal(2, listed.Items.Count);
        Assert.All(listed.Items, b => Assert.False(b.IsSaved));
        Assert.Equal(p.Settings.MaxWeight, (await (await _admin.GetAsync($"/api/v1/portfolios/{p.Id}")).ReadAsync<PortfolioDto>()).Settings.MaxWeight);
    }

    [Fact]
    public async Task AnalysisTools_RefuseSavedRuns_BadSettings_AndOtherUsersPortfolios()
    {
        var p = await CreatePortfolioAsync(_admin, "Pilot refusals");
        var saved = await (await _admin.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs", new RunOptimizationRequest { Settings = p.Settings }))
            .ReadAsync<OptimizationRunDto>();
        Assert.True(saved.IsSaved);
        var (user, _) = await _factory.CreateApprovedUserAsync(_admin);
        using (user)
        {
            var foreign = await CreatePortfolioAsync(user, "Not yours");
            _model.EnqueueToolCall("backtest_optimization", new { optimizationId = saved.Id, kind = "math" }); // saved → re-run as a draft first
            _model.EnqueueToolCall("run_optimization", new { portfolioId = p.Id, objective = "Fastest" }); // no such objective
            _model.EnqueueToolCall("run_optimization", new { portfolioId = p.Id, minWeight = 0.8, maxWeight = 0.5 }); // the request's own checks
            _model.EnqueueToolCall("run_optimization", new { portfolioId = foreign.Id });
            _model.EnqueueToolCall("run_ml_optimization", new { portfolioId = p.Id }); // two stocks: fewer than five
            _model.EnqueueText("None of that worked.");
            var c = await (await Start(_admin, "Try things")).ReadAsync<PilotConversationDto>();
            var r = c.Messages.Where(m => m.Role == "tool").ToList();
            Assert.Equal(5, r.Count);
            Assert.All(r, x => Assert.True(x.Failed, x.Content));
            Assert.Contains("fromOptimizationId", r[0].Content);
            Assert.Contains("objective must be one of", r[1].Content);
            Assert.Contains("MinWeight cannot exceed MaxWeight", r[2].Content);
            Assert.Contains("not found", r[3].Content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Not yours", r[3].Content);
            Assert.Contains("5", r[4].Content);
        }
        Assert.Equal(1, (await (await _admin.GetAsync($"/api/v1/portfolios/{p.Id}/optimization-runs")).ReadAsync<PagedResult<OptimizationRunSummaryDto>>()).TotalCount);
    }

    [Fact]
    public async Task WithoutAModel_SendingIsRefused()
    {
        _model.IsAvailable = false;
        Assert.Equal(HttpStatusCode.Conflict, (await Start(_admin, "Hello")).StatusCode);
    }
}
