using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.Pilot;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.Llm;
using PortfolioOptimizer.Infrastructure.Persistence;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>
/// Matrix Pilot's hardening (AMIR-77): one answer at a time with visible progress and Stop, daily limits counted apart from
/// the chats, the administrators' usage report, opening Pilot to approved users by setting, retention and recovery after a
/// restart. The model is the scripted <see cref="MockChatModel"/> (a test script, not an AI).
/// </summary>
public sealed class PilotHardeningTests(PilotHardeningTests.Shared shared) : IClassFixture<PilotHardeningTests.Shared>, IAsyncLifetime
{
    public sealed class Shared : SharedApi;

    private readonly ApiFactory _factory = shared.Factory;
    private HttpClient _admin = null!;
    private MockChatModel _model = null!;
    private PilotOptions _monitored = null!;

    public async Task InitializeAsync()
    {
        _admin = await _factory.CreateAdminSessionAsync();
        _model = _factory.Services.GetRequiredService<MockChatModel>();
        _model.Reset();
        _model.IsAvailable = true;
        _monitored = _factory.Services.GetRequiredService<IOptionsMonitor<PilotOptions>>().CurrentValue;
    }

    public Task DisposeAsync()
    {
        _admin.Dispose();
        _model.Reset();
        _monitored.DailyMessageLimit = 100;
        _monitored.DailyTokenLimit = 2_000_000;
        _monitored.LimitAdministrators = false;
        _monitored.InputPricePerMillionTokens = _monitored.OutputPricePerMillionTokens = null;
        _monitored.Access = PilotAccess.Administrators;
        return Task.CompletedTask;
    }

    private static Task<HttpResponseMessage> Say(HttpClient client, string text) =>
        client.PostJsonAsync("/api/v1/pilot/conversations", new SendPilotMessageRequest { Text = text });

    private async Task<PilotStatusDto> StatusAsync(HttpClient? client = null) =>
        await (await (client ?? _admin).GetAsync("/api/v1/pilot/status")).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotStatusDto>();

    [Fact]
    public async Task OneAnswerAtATime_ShowsProgress_AndStopsOnRequest_LeavingNoToolCallOpen()
    {
        using var gate = new ManualResetEventSlim();
        _model.Enqueue(_ =>
        {
            gate.Wait(TimeSpan.FromSeconds(30));
            return new ChatResponse(null, [new ChatToolCall("call_stop_1", "list_portfolios", "{}")], "test-script", 100, 20, 1);
        });
        var answer = Say(_admin, "Look at my portfolios");

        PilotProgressDto? progress = null;
        for (var i = 0; i < 100 && (progress?.ConversationId is null || progress.Steps.Count == 0); i++)
        {
            var r = await _admin.GetAsync("/api/v1/pilot/progress");
            if (r.StatusCode == HttpStatusCode.OK) progress = await r.ReadAsync<PilotProgressDto>();
            if (progress?.Steps.Count is null or 0) await Task.Delay(50);

        }
        Assert.NotNull(progress?.ConversationId);
        Assert.Equal("Reading your message", progress!.Steps[0].Label);

        // A second message waits for the first.
        Assert.Equal(HttpStatusCode.Conflict, (await Say(_admin, "And another thing")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.PostJsonAsync("/api/v1/pilot/stop", new { })).StatusCode);
        gate.Set();
        var c = await (await answer).EnsureStatus(HttpStatusCode.Created).ReadAsync<PilotConversationDto>();
        var last = c.Messages[^1];
        Assert.True(last.Failed);
        Assert.StartsWith("Stopped by you.", last.Content);
        Assert.Single(c.Messages, m => m.Role == "tool" && m.ToolCallId == "call_stop_1"); // the open call got a result
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.GetAsync("/api/v1/pilot/progress")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.PostJsonAsync("/api/v1/pilot/stop", new { })).StatusCode);

        // The chat goes on, and the model gets every tool call followed by its result.
        _model.EnqueueText("Here is what I found.");
        (await _admin.PostJsonAsync($"/api/v1/pilot/conversations/{c.Id}/messages", new SendPilotMessageRequest { Text = "Go on" })).EnsureStatus(HttpStatusCode.OK);
        var turns = _model.Requests[^1].Messages;
        var calls = turns.Where(t => t.ToolCalls is { Count: > 0 }).SelectMany(t => t.ToolCalls!).Select(x => x.Id).ToList();
        Assert.Contains("call_stop_1", calls);
        Assert.All(calls, id => Assert.Contains(turns, t => t.Role == ChatRole.Tool && t.ToolCallId == id));
    }

    [Fact]
    public async Task DailyLimits_CountApartFromChats_AndAdministratorsSeeUsage()
    {
        // Administrators have no daily limit by default (owner, 2026-12-09); the limits are checked here with them switched on.
        Assert.Equal((0, 0L), ((await StatusAsync()).Usage.MessageLimit, (await StatusAsync()).Usage.TokenLimit));
        _monitored.LimitAdministrators = true;
        var before = (await StatusAsync()).Usage;
        _monitored.DailyMessageLimit = before.Messages + 2;
        _model.EnqueueText("One.");
        var first = await (await Say(_admin, "One")).EnsureStatus(HttpStatusCode.Created).ReadAsync<PilotConversationDto>();
        _model.EnqueueText("Two.");
        (await Say(_admin, "Two")).EnsureStatus(HttpStatusCode.Created);

        var usage = (await StatusAsync()).Usage;
        Assert.Equal(before.Messages + 2, usage.Messages);
        Assert.Equal(before.Tokens + 240, usage.Tokens); // the test script reports 100 input + 20 output tokens per call
        Assert.Null(usage.EstimatedCost); // no prices configured: no estimate

        var refused = await Say(_admin, "Three");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("today's", await refused.Content.ReadAsStringAsync());
        // Deleting a chat does not give the messages back.
        (await _admin.DeleteAsync($"/api/v1/pilot/conversations/{first.Id}")).EnsureStatus(HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.Conflict, (await Say(_admin, "Three")).StatusCode);

        _monitored.DailyMessageLimit = 0;
        _monitored.DailyTokenLimit = usage.Tokens; // the token budget is used up too
        Assert.Equal(HttpStatusCode.Conflict, (await Say(_admin, "Four")).StatusCode);

        _monitored.InputPricePerMillionTokens = 1m;
        _monitored.OutputPricePerMillionTokens = 4m;
        Assert.NotNull((await StatusAsync()).Usage.EstimatedCost);
        var report = await (await _admin.GetAsync("/api/v1/pilot/usage?days=7")).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotUsageReportDto>();
        var today = Assert.Single(report.Days, d => d.Date == usage.Date);
        Assert.True(today.Messages >= 2 && today.Users >= 1);
        Assert.NotNull(report.TotalEstimatedCost);
    }

    [Fact]
    public async Task Access_IsAdministratorsUntilOpened_AndTheUsageReportStaysAdministratorsOnly()
    {
        var (student, _) = await _factory.CreateApprovedUserAsync(_admin);
        using (student)
        {
            Assert.False((await (await student.GetAsync("/api/v1/auth/me")).ReadAsync<CurrentUserDto>()).CanUsePilot);
            Assert.Equal(HttpStatusCode.Forbidden, (await student.GetAsync("/api/v1/pilot/status")).StatusCode);
            Assert.True((await (await _admin.GetAsync("/api/v1/auth/me")).ReadAsync<CurrentUserDto>()).CanUsePilot);

            _monitored.Access = PilotAccess.ApprovedUsers;
            Assert.True((await (await student.GetAsync("/api/v1/auth/me")).ReadAsync<CurrentUserDto>()).CanUsePilot);
            Assert.Equal("ApprovedUsers", (await StatusAsync(student)).Access);
            _model.EnqueueText("Hello student.");
            (await Say(student, "Hello")).EnsureStatus(HttpStatusCode.Created);
            Assert.Equal(HttpStatusCode.Forbidden, (await student.GetAsync("/api/v1/pilot/usage")).StatusCode);
        }
    }

    [Fact]
    public async Task Maintenance_DeletesOldChats_ExpiresActions_AndMarksInterruptedActionsFailed()
    {
        var owner = (await (await _admin.GetAsync("/api/v1/auth/me")).ReadAsync<CurrentUserDto>()).Id;
        var now = DateTime.UtcNow;
        PilotConversation Chat(int daysAgo) => new() { Id = Guid.NewGuid(), OwnerId = owner, Title = $"{daysAgo} days", CreatedAtUtc = now.AddDays(-daysAgo), UpdatedAtUtc = now.AddDays(-daysAgo) };
        PilotAction Action(Guid chat, PilotActionStatus status, DateTime expires) => new()
        {
            Id = Guid.NewGuid(), OwnerId = owner, ConversationId = chat, ToolCallId = "c", Kind = PilotActionKind.CreatePortfolio, Title = "Create the portfolio “X”",
            Status = status, CreatedAtUtc = now.AddDays(-1), ExpiresAtUtc = expires,
        };
        var old = Chat(200);
        var recent = Chat(3);
        var expired = Action(recent.Id, PilotActionStatus.Pending, now.AddMinutes(-5));
        var waiting = Action(recent.Id, PilotActionStatus.Pending, now.AddHours(5));
        var running = Action(recent.Id, PilotActionStatus.Running, now.AddHours(5));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.PilotConversations.AddRange(old, recent);
            db.PilotMessages.Add(new PilotMessage { Id = Guid.NewGuid(), ConversationId = old.Id, Sequence = 0, Role = PilotMessageRole.User, Content = "old", CreatedAtUtc = old.CreatedAtUtc });
            db.PilotActions.AddRange(expired, waiting, running, Action(old.Id, PilotActionStatus.Done, now));
            await db.SaveChangesAsync();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var maintenance = scope.ServiceProvider.GetRequiredService<PilotMaintenance>();
            Assert.Equal(1, await maintenance.RecoverInterruptedAsync(CancellationToken.None));
            var result = await maintenance.CleanUpAsync(CancellationToken.None);
            Assert.True(result.ChatsDeleted >= 1);
            Assert.True(result.ActionsExpired >= 1);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.PilotConversations.AnyAsync(c => c.Id == old.Id));
            Assert.False(await db.PilotMessages.AnyAsync(m => m.ConversationId == old.Id));
            Assert.False(await db.PilotActions.AnyAsync(a => a.ConversationId == old.Id));
            var statuses = await db.PilotActions.Where(a => a.ConversationId == recent.Id).ToDictionaryAsync(a => a.Id, a => a.Status);
            Assert.Equal(PilotActionStatus.Expired, statuses[expired.Id]);
            Assert.Equal(PilotActionStatus.Pending, statuses[waiting.Id]);
            Assert.Equal(PilotActionStatus.Failed, statuses[running.Id]);
            var note = await db.PilotMessages.SingleAsync(m => m.ConversationId == recent.Id && m.Role == PilotMessageRole.Event);
            Assert.Contains("interrupted by a restart", note.Content);
        }
    }

    [Fact]
    public async Task Administrators_HaveNoDailyLimit_OtherUsersKeepIt()
    {
        _monitored.Access = PilotAccess.ApprovedUsers;
        _monitored.DailyMessageLimit = 1;
        var (student, _) = await _factory.CreateApprovedUserAsync(_admin);
        using (student)
        {
            _model.EnqueueText("Hello student.");
            (await Say(student, "One")).EnsureStatus(HttpStatusCode.Created);
            var refused = await Say(student, "Two");
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode); // the student's limit holds
            Assert.Equal(1, (await StatusAsync(student)).Usage.MessageLimit);
        }
        for (var i = 0; i < 3; i++)
        {
            _model.EnqueueText("Hello admin.");
            (await Say(_admin, $"Admin {i}")).EnsureStatus(HttpStatusCode.Created); // past the limit of 1: no daily limit
        }
        Assert.Equal(0, (await StatusAsync()).Usage.MessageLimit);
    }
}
