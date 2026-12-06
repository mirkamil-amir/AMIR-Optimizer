using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.Llm;
using PortfolioOptimizer.Infrastructure.Persistence;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>
/// Matrix Pilot's actions (AMIR-76, D-88): the model only prepares a change; it runs once, through the app's own services,
/// only after the owner confirms it with a request of their own. Declined, expired and foreign actions never run. The model
/// is the scripted <see cref="MockChatModel"/> (a test script, not an AI).
/// </summary>
public sealed class PilotActionTests(PilotActionTests.Shared shared) : IClassFixture<PilotActionTests.Shared>, IAsyncLifetime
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

    private async Task<PortfolioDto> CreatePortfolioAsync(string name) =>
        await (await _admin.PostJsonAsync("/api/v1/portfolios", new CreatePortfolioRequest
        {
            Name = name, InitialInvestment = 10_000m, BaseCurrency = "USD",
            Settings = new PortfolioSettingsDto { Universe = ["AAPL", "MSFT"], MaxWeight = 0.6, LookbackDays = 252 },
        })).EnsureStatus(HttpStatusCode.Created).ReadAsync<PortfolioDto>();

    private async Task<PilotConversationDto> SayAsync(Guid? conversation, string text) => conversation is { } id
        ? await (await _admin.PostJsonAsync($"/api/v1/pilot/conversations/{id}/messages", new SendPilotMessageRequest { Text = text })).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>()
        : await (await _admin.PostJsonAsync("/api/v1/pilot/conversations", new SendPilotMessageRequest { Text = text })).EnsureStatus(HttpStatusCode.Created).ReadAsync<PilotConversationDto>();

    private Task<HttpResponseMessage> DecideAsync(Guid action, bool confirm, HttpClient? client = null) =>
        (client ?? _admin).PostJsonAsync($"/api/v1/pilot/actions/{action}/{(confirm ? "confirm" : "decline")}", new { });

    private static JsonElement LastResult(PilotConversationDto c)
    {
        var tool = c.Messages.Last(m => m.Role == "tool");
        Assert.False(tool.Failed, tool.Content);
        return JsonDocument.Parse(tool.Content!).RootElement;
    }

    private async Task<int> SavedRunsAsync(Guid portfolio) =>
        (await (await _admin.GetAsync($"/api/v1/portfolios/{portfolio}/optimization-runs")).ReadAsync<PagedResult<OptimizationRunSummaryDto>>()).TotalCount;

    [Fact]
    public async Task SaveAction_WaitsForTheOwner_RunsOnceOnConfirm_AndMatrixTellsTheModel()
    {
        var p = await CreatePortfolioAsync("Pilot save");
        _model.EnqueueToolCall("run_optimization", new { portfolioId = p.Id, objective = "MinimumVariance" });
        _model.EnqueueText("Ran it.");
        var c = await SayAsync(null, "Optimize Pilot save");
        var runId = LastResult(c).GetProperty("optimizationId").GetGuid();

        _model.EnqueueToolCall("save_optimization", new { optimizationId = runId, kind = "math" });
        _model.EnqueueText("Please confirm the card to save it.");
        c = await SayAsync(c.Id, "Save it");
        var prepared = LastResult(c);
        Assert.Equal("awaitingConfirmation", prepared.GetProperty("status").GetString());
        var action = Assert.Single(c.Actions);
        Assert.Equal(("SaveOptimization", "Pending", "Save optimization"), (action.Kind, action.Status, action.ConfirmLabel));
        Assert.Equal(c.Messages.Last(m => m.Role == "tool").ToolCallId, action.ToolCallId);
        Assert.StartsWith("Save the Math Optimization “Minimum variance” of “Pilot save”", action.Title);
        Assert.Contains(action.Details.Facts, f => f.Label == "Estimates (in-sample, annualized)");
        Assert.Equal(0, await SavedRunsAsync(p.Id)); // preparing saved nothing

        // Another administrator cannot decide it; a student cannot reach the endpoint.
        var (other, info) = await _factory.CreateApprovedUserAsync(_admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await DecideAsync(action.Id, true, other)).StatusCode);
        other.Dispose();
        (await _admin.PutJsonAsync($"/api/v1/admin/users/{info.Id}/roles", new UpdateUserRolesRequest { Roles = [Roles.Administrator] })).EnsureStatus(HttpStatusCode.OK);
        using (var otherAdmin = _factory.CreateSession())
        {
            await otherAdmin.LoginAsync(info.Email, ApiFactory.UserPassword);
            Assert.Equal(HttpStatusCode.NotFound, (await DecideAsync(action.Id, true, otherAdmin)).StatusCode);
        }
        Assert.Equal(0, await SavedRunsAsync(p.Id));

        // The owner confirms: saved once; a second click changes nothing.
        var done = await (await DecideAsync(action.Id, true)).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        var a = Assert.Single(done.Actions);
        Assert.Equal("Done", a.Status);
        Assert.Equal($"/portfolios/{p.Id}/optimize/trace/{runId}", a.OpenInApp);
        Assert.Equal(1, await SavedRunsAsync(p.Id));
        var again = await (await DecideAsync(action.Id, true)).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        Assert.Equal(done.Messages.Count, again.Messages.Count);
        Assert.Equal(1, await SavedRunsAsync(p.Id));
        var note = done.Messages[^1];
        Assert.Equal("event", note.Role);
        Assert.StartsWith("Matrix: the owner confirmed", note.Content);

        // The next answer gets Matrix's note as a system turn after the last answer, not from the user.
        _model.EnqueueText("It is saved.");
        await SayAsync(c.Id, "Is it saved?");
        var turns = _model.Requests[^1].Messages;
        Assert.Contains(turns, t => t.Role == ChatRole.System && t.Content!.StartsWith("Matrix: the owner confirmed"));
    }

    [Fact]
    public async Task DeclinedAndExpiredActions_NeverRun()
    {
        _model.EnqueueToolCall("create_portfolio", new { name = "Pilot declined", baseCurrency = "EUR", initialInvestment = 5000, symbols = new[] { "AAPL", "MSFT" } });
        _model.EnqueueToolCall("create_portfolio", new { name = "Pilot expired" });
        _model.EnqueueText("Two cards are waiting.");
        var c = await SayAsync(null, "Create two portfolios");
        Assert.Equal(2, c.Actions.Count);
        var declined = c.Actions[0];
        Assert.Contains(declined.Details.Facts, f => f.Label == "Starting cash (simulated)" && f.Value == "5,000 EUR");
        Assert.Contains(declined.Details.Facts, f => f.Label == "Universe" && f.Value.Contains("(AAPL)"));

        var after = await (await DecideAsync(declined.Id, false)).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        Assert.Equal("Declined", after.Actions[0].Status);
        Assert.Contains("declined", after.Messages[^1].Content);
        // Declined stays declined: confirming later runs nothing.
        Assert.Equal("Declined", (await (await DecideAsync(declined.Id, true)).ReadAsync<PilotConversationDto>()).Actions[0].Status);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.PilotActions.Where(x => x.Id == c.Actions[1].Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        }
        Assert.Equal(HttpStatusCode.Conflict, (await DecideAsync(c.Actions[1].Id, true)).StatusCode);
        var final = await (await _admin.GetAsync($"/api/v1/pilot/conversations/{c.Id}")).ReadAsync<PilotConversationDto>();
        Assert.Equal("Expired", final.Actions[1].Status);

        var names = (await (await _admin.GetAsync("/api/v1/portfolios")).ReadAsync<List<PortfolioSummaryDto>>()).Select(x => x.Name).ToList();
        Assert.DoesNotContain("Pilot declined", names);
        Assert.DoesNotContain("Pilot expired", names);
    }

    [Fact]
    public async Task Trades_NeedTwoConfirmations_ShowEveryOrder_AndExecuteOnce()
    {
        var p = await CreatePortfolioAsync("Pilot trades");
        var saved = await (await _admin.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs",
            new RunOptimizationRequest { Settings = p.Settings with { Objective = ObjectiveKind.MinimumVariance } })).ReadAsync<OptimizationRunDto>();
        var saved2 = await (await _admin.PostJsonAsync($"/api/v1/portfolios/{p.Id}/optimization-runs",
            new RunOptimizationRequest { Settings = p.Settings with { Objective = ObjectiveKind.EqualWeight } })).ReadAsync<OptimizationRunDto>();

        // A draft cannot be traded; a saved run can.
        _model.EnqueueToolCall("create_trade_proposal", new { optimizationId = saved.Id, kind = "math" });
        _model.EnqueueText("Confirm the card to create the proposal.");
        var c = await SayAsync(null, "Trade the minimum-variance run");
        var proposalAction = Assert.Single(c.Actions);
        Assert.Equal("Create trade proposal", proposalAction.ConfirmLabel);
        c = await (await DecideAsync(proposalAction.Id, true)).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        Assert.Equal("Done", c.Actions[0].Status);
        Assert.Contains("nothing was traded", c.Actions[0].ResultText);
        var proposalId = JsonDocument.Parse(c.Messages[^1].Content![(c.Messages[^1].Content!.IndexOf("Result: ", StringComparison.Ordinal) + 8)..])
            .RootElement.GetProperty("ids").GetProperty("proposalId").GetGuid();
        Assert.Equal(10_000m, (await (await _admin.GetAsync($"/api/v1/portfolios/{p.Id}")).ReadAsync<PortfolioDto>()).CashBalance); // still cash only

        _model.EnqueueToolCall("execute_trades", new { proposalId });
        _model.EnqueueText("Confirm the card to execute.");
        c = await SayAsync(c.Id, "Execute it");
        var execute = c.Actions.Single(a => a.Kind == "ExecuteTrades");
        Assert.Equal("Execute simulated trades", execute.ConfirmLabel);
        Assert.NotEmpty(execute.Details.Orders);
        Assert.All(execute.Details.Orders, o => Assert.Contains(o.Action, new[] { "Buy", "Sell" }));
        Assert.Contains("no real orders", execute.Details.Note);
        Assert.Equal(10_000m, (await (await _admin.GetAsync($"/api/v1/portfolios/{p.Id}")).ReadAsync<PortfolioDto>()).CashBalance);

        // Two clicks at once: one execution.
        var clicks = await Task.WhenAll(DecideAsync(execute.Id, true), DecideAsync(execute.Id, true));
        Assert.All(clicks, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var after = await (await _admin.GetAsync($"/api/v1/pilot/conversations/{c.Id}")).ReadAsync<PilotConversationDto>();
        Assert.Equal("Done", after.Actions.Single(a => a.Id == execute.Id).Status);
        Assert.Single(after.Messages, m => m.Role == "event" && m.Content!.Contains("Execute"));
        var portfolio = await (await _admin.GetAsync($"/api/v1/portfolios/{p.Id}")).ReadAsync<PortfolioDto>();
        Assert.True(portfolio.CashBalance < 10_000m);
        var batches = await (await _admin.GetAsync($"/api/v1/portfolios/{p.Id}/orders?pageSize=100")).ReadAsync<PagedResult<OrderDto>>();
        Assert.Equal(execute.Details.Orders.Count, batches.TotalCount);

        // An Arena comparison of the two saved runs, started on confirmation and readable afterwards.
        _model.EnqueueToolCall("compare_optimizations", new
        {
            portfolioId = p.Id, a = new { optimizationId = saved.Id, kind = "math" }, b = new { optimizationId = saved2.Id, kind = "math" },
            startDate = DateTime.UtcNow.AddYears(-2).ToString("yyyy-MM-dd"),
        });
        _model.EnqueueText("Confirm to compare.");
        c = await SayAsync(c.Id, "Compare the two");
        var compare = c.Actions.Single(a => a.Kind == "CompareOptimizations");
        c = await (await DecideAsync(compare.Id, true)).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        var done = c.Actions.Single(a => a.Id == compare.Id);
        Assert.True(done.Status == "Done", done.Error);
        Assert.StartsWith($"/portfolios/{p.Id}/comparison/", done.OpenInApp);

        // Pilot reads it back as the app stored it: with two stocks the engine refuses (at least five in common) – Pilot reports
        // that error rather than a result.
        _model.EnqueueToolCall("get_comparison", new { comparisonId = Guid.Parse(done.OpenInApp!.Split('/')[^1]) });
        _model.EnqueueText("The comparison could not run.");
        var read = LastResult(await SayAsync(c.Id, "How did it go?"));
        Assert.Equal("Failed", read.GetProperty("status").GetString());
        Assert.Contains("at least 5", read.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Preparing_RefusesWhatTheAppWouldRefuse()
    {
        var p = await CreatePortfolioAsync("Pilot refusals 2");
        _model.EnqueueToolCall("run_optimization", new { portfolioId = p.Id });
        _model.EnqueueText("Draft ready.");
        var c = await SayAsync(null, "Run");
        var draft = LastResult(c).GetProperty("optimizationId").GetGuid();

        _model.EnqueueToolCall("create_trade_proposal", new { optimizationId = draft, kind = "math" }); // a draft: save first
        _model.EnqueueToolCall("create_portfolio", new { name = "Unknown stocks", symbols = new[] { "NOPE.XX" } });
        _model.EnqueueToolCall("execute_trades", new { proposalId = Guid.NewGuid() });
        _model.EnqueueToolCall("compare_optimizations", new { portfolioId = p.Id, a = new { optimizationId = draft, kind = "math" }, b = new { optimizationId = draft, kind = "math" } });
        _model.EnqueueText("None of that can be prepared.");
        c = await SayAsync(c.Id, "Try");
        var results = c.Messages.Where(m => m.Role == "tool").TakeLast(4).ToList();
        Assert.All(results, r => Assert.True(r.Failed, r.Content));
        Assert.Contains("Save the Math Optimization first", results[0].Content);
        Assert.Contains("NOPE.XX", results[1].Content);
        Assert.Contains("not found", results[2].Content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("two different", results[3].Content);
        Assert.Empty(c.Actions);
    }

    [Fact]
    public async Task ANewerCardForTheSameThing_ReplacesTheWaitingOne_AndPilotIsToldWhichCardsWait()
    {
        _model.EnqueueToolCall("create_portfolio", new { name = "Pilot AI basket", symbols = new[] { "AAPL" } });
        _model.EnqueueText("Prepared.");
        var c = await SayAsync(null, "Create an AI portfolio");
        var first = Assert.Single(c.Actions);

        // Refined: same name, other stocks → replaces the first; another name → its own card.
        _model.EnqueueToolCall("create_portfolio", new { name = "pilot ai basket ", symbols = new[] { "AAPL", "MSFT" } });
        _model.EnqueueToolCall("create_portfolio", new { name = "Pilot other basket" });
        _model.EnqueueText("Refined.");
        c = await SayAsync(c.Id, "Refine it, and make a second one");
        Assert.Equal(1, c.Messages.Where(m => m.Role == "tool").TakeLast(2).First().Content is { } r ? System.Text.Json.JsonDocument.Parse(r).RootElement.GetProperty("replacedEarlierCards").GetInt32() : 0);
        Assert.Equal(["Superseded", "Pending", "Pending"], c.Actions.Select(a => a.Status));

        // The replaced card cannot be confirmed any more.
        var after = await (await DecideAsync(first.Id, true)).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        Assert.Equal("Superseded", after.Actions[0].Status);
        Assert.DoesNotContain((await (await _admin.GetAsync("/api/v1/portfolios")).ReadAsync<List<PortfolioSummaryDto>>()), p => p.Name == "Pilot AI basket");

        // Words do not confirm; Pilot is told which cards wait and where their buttons are.
        _model.EnqueueText("Please press Create portfolio.");
        await SayAsync(c.Id, "I confirm, create the portfolio");
        var waiting = Assert.Single(_model.Requests[^1].Messages, t => t.Role == ChatRole.System && t.Content!.StartsWith("Matrix: cards waiting"));
        Assert.Contains("“Create portfolio”", waiting.Content);
        Assert.Contains(c.Actions[1].Id.ToString(), waiting.Content);
        Assert.DoesNotContain(first.Id.ToString(), waiting.Content);
        Assert.Equal(["Superseded", "Pending", "Pending"], (await (await _admin.GetAsync($"/api/v1/pilot/conversations/{c.Id}")).ReadAsync<PilotConversationDto>()).Actions.Select(a => a.Status));
    }

    [Fact]
    public async Task UnknownSymbols_AreLeftOutAndShownOnTheCard_NeverSilently()
    {
        _model.EnqueueToolCall("create_portfolio", new { name = "Pilot mixed list", symbols = new[] { "AAPL", "NOPE.XX", "MSFT", "ALSO.NOPE", "NVDA" } });
        _model.EnqueueText("Prepared without two.");
        var c = await SayAsync(null, "Create it");
        var card = Assert.Single(c.Actions);
        Assert.Equal("Pending", card.Status);
        var universe = card.Details.Facts.Single(f => f.Label == "Universe").Value;
        Assert.StartsWith("3 stocks:", universe);
        Assert.Contains("(AAPL)", universe);
        Assert.Equal("NOPE.XX, ALSO.NOPE", card.Details.Facts.Single(f => f.Label == "Left out (not in Matrix)").Value);
        var told = LastResult(c);
        Assert.Equal(["NOPE.XX", "ALSO.NOPE"], told.GetProperty("leftOut").EnumerateArray().Select(x => x.GetString()));
        // Short history comes from Matrix's stored prices: Nvidia has none in this test database, Apple and Microsoft three years.
        Assert.Equal("Nvidia (NVDA) 0 days", card.Details.Facts.Single(f => f.Label.StartsWith("Short history")).Value);
        Assert.Equal(["Nvidia (NVDA) 0 days"], told.GetProperty("shortHistory").EnumerateArray().Select(x => x.GetString()));

        // What the owner confirms is what the card shows.
        await (await DecideAsync(card.Id, true)).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        var created = (await (await _admin.GetAsync("/api/v1/portfolios")).ReadAsync<List<PortfolioSummaryDto>>()).Single(p => p.Name == "Pilot mixed list");
        var portfolio = await (await _admin.GetAsync($"/api/v1/portfolios/{created.Id}")).ReadAsync<PortfolioDto>();
        Assert.Equal(["AAPL", "MSFT", "NVDA"], portfolio.Settings.Universe.Order());
    }
}
