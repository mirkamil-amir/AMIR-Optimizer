using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.Fx;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Application.Pilot;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.Llm;
using PortfolioOptimizer.Infrastructure.Persistence;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>
/// Matrix Pilot's research (AMIR-79, D-89): screening every stored data point, web search with sources (a test script, not
/// the web), price downloads only after the owner's confirmation (new listings checked with the price provider, administrators
/// only) and the best-portfolio search, which chooses on a selection period and checks the winner on a later one.
/// </summary>
public sealed class PilotResearchTests(PilotResearchTests.Shared shared) : IClassFixture<PilotResearchTests.Shared>, IAsyncLifetime
{
    public sealed class Shared : SharedApi
    {
        protected override Task SeedAsync(HttpClient admin) => SyncAsync(admin, 4, "AAPL", "MSFT", "SPY");
    }

    private readonly ApiFactory _factory = shared.Factory;
    private HttpClient _admin = null!;
    private MockChatModel _model = null!;
    private MockWebSearch _web = null!;
    private PilotOptions _monitored = null!;

    public async Task InitializeAsync()
    {
        _admin = await _factory.CreateAdminSessionAsync();
        _model = _factory.Services.GetRequiredService<MockChatModel>();
        _web = _factory.Services.GetRequiredService<MockWebSearch>();
        _monitored = _factory.Services.GetRequiredService<IOptionsMonitor<PilotOptions>>().CurrentValue;
        _model.Reset();
        _web.Reset();
        _model.IsAvailable = _web.IsAvailable = true;
    }

    public Task DisposeAsync()
    {
        _admin.Dispose();
        _model.Reset();
        _web.Reset();
        _monitored.Access = PilotAccess.Administrators;
        return Task.CompletedTask;
    }

    private static async Task<PilotConversationDto> SayAsync(HttpClient client, string text) =>
        await (await client.PostJsonAsync("/api/v1/pilot/conversations", new SendPilotMessageRequest { Text = text }))
            .EnsureStatus(HttpStatusCode.Created).ReadAsync<PilotConversationDto>();

    private static JsonElement Result(PilotMessageDto tool)
    {
        Assert.False(tool.Failed, tool.Content);
        return JsonDocument.Parse(tool.Content!).RootElement;
    }

    private static List<PilotMessageDto> Tools(PilotConversationDto c) => [.. c.Messages.Where(m => m.Role == "tool")];

    [Fact]
    public async Task Screen_FiltersAndRanksByStoredDataPoints_EachValueWithItsDate()
    {
        _model.EnqueueToolCall("screen_stocks", new { sectors = new[] { "Information Technology" }, minStoredDays = 252, sort = "storedDays", limit = 100 });
        _model.EnqueueToolCall("screen_stocks", new { words = new[] { "microsoft" } });
        _model.EnqueueToolCall("screen_stocks", new { labels = new[] { "Very shiny" } });
        _model.EnqueueToolCall("screen_stocks", new { symbols = new[] { "AAPL", "msft", "NOTREAL" } });
        _model.EnqueueText("Screened.");
        var tools = Tools(await SayAsync(_admin, "Screen technology"));

        var tech = Result(tools[0]);
        var columns = tech.GetProperty("columns").EnumerateArray().Select(x => x.GetString()).ToList();
        var rows = tech.GetProperty("rows").EnumerateArray().ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal("Information Technology", r[columns.IndexOf("sector")].GetString()));
        Assert.All(rows, r => Assert.True(r[columns.IndexOf("storedDays")].GetInt32() >= 252)); // only stocks with a year of prices
        Assert.All(rows, r => Assert.NotEqual(JsonValueKind.Null, r[columns.IndexOf("lastPriceDate")].ValueKind));
        Assert.Contains(rows, r => r[0].GetString() == "AAPL");
        Assert.Equal(tech.GetProperty("matches").GetInt32(), tech.GetProperty("shown").GetInt32() + tech.GetProperty("notShown").GetInt32());

        var words = Result(tools[1]);
        Assert.Equal("MSFT", Assert.Single(words.GetProperty("rows").EnumerateArray())[0].GetString());
        Assert.Contains("stored descriptions only", words.GetProperty("note").GetString());

        Assert.True(tools[2].Failed);
        Assert.Contains("Unknown label", tools[2].Content); // and the real labels are listed
        Assert.Contains("Large cap", tools[2].Content);

        // A list of tickers (e.g. from the web) looked up at once; the ones Matrix lacks are named.
        var lookup = Result(tools[3]);
        Assert.Equal(["AAPL", "MSFT"], lookup.GetProperty("rows").EnumerateArray().Select(r => r[0].GetString()).Order());
        Assert.Equal("NOTREAL", Assert.Single(lookup.GetProperty("notInMatrix").EnumerateArray()).GetString());
        Assert.Contains("download_prices", lookup.GetProperty("note").GetString());

        _model.EnqueueToolCall("screen_stocks", new { sector = "Information Technology" }); // a wrong argument name
        _model.EnqueueToolCall("screen_stocks", new { words = new[] { "appl" } }); // part of a word: no match
        _model.EnqueueToolCall("screen_stocks", new { sort = "name", limit = 1 });
        _model.EnqueueToolCall("screen_stocks", new { sort = "name", limit = 1, offset = 1 });
        _model.EnqueueText("Screened again.");
        tools = [.. tools.Take(4), .. Tools(await SayAsync(_admin, "Screen more"))];

        // A misspelt argument is refused, naming the right ones – never silently ignored (it once listed every sector).
        Assert.True(tools[4].Failed);
        Assert.Contains("Unknown argument(s): sector", tools[4].Content);
        Assert.Contains("sectors", tools[4].Content);
        Assert.Equal(0, Result(tools[5]).GetProperty("matches").GetInt32()); // whole words only

        // Paging: the next rows follow with offset = nextOffset.
        var first = Result(tools[6]);
        var second = Result(tools[7]);
        Assert.Equal(1, first.GetProperty("nextOffset").GetInt32());
        Assert.Contains("offset 1", first.GetProperty("note").GetString());
        Assert.NotEqual(first.GetProperty("rows")[0][0].GetString(), second.GetProperty("rows")[0][0].GetString());
        Assert.Equal(first.GetProperty("matches").GetInt32() - 2, second.GetProperty("notShown").GetInt32());
    }

    /// <summary>
    /// Company figures in the screen: shown for every row in the company's own currency, filtered and ranked by the ratios
    /// (ROE here), and a stock without figures says so instead of an estimate. Market XP: XP1–XP3 have ROE 5 %, 10 %, 20 %
    /// and free cash flow −, +, +; XP4 has none.
    /// </summary>
    [Fact]
    public async Task Screen_ShowsCompanyFigures_FiltersAndRanksByThem()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!await db.Assets.AnyAsync(a => a.Country == "XP"))
            {
                var now = DateTime.UtcNow;
                var y0 = DateOnly.FromDateTime(now).AddDays(-200);
                decimal[] roe = [0.05m, 0.10m, 0.20m];
                for (var i = 1; i <= 4; i++)
                {
                    var asset = new Asset { Symbol = $"XP{i}", Name = $"Pilot figures {i}", Country = "XP", Currency = "TWD", Sector = "Industrials" };
                    db.Assets.Add(asset);
                    await db.SaveChangesAsync();
                    if (i == 4)
                    {
                        // The source has none (and is not asked again during the test).
                        db.FundamentalsFetchStates.Add(new FundamentalsFetchState
                        {
                            AssetId = asset.Id, Source = "MockFundamentals", Status = FundamentalsFetchStatus.NotFound, AttemptedAtUtc = now,
                            LastError = "the source has no figures for this listing.",
                        });
                        continue;
                    }
                    FundamentalFact Fact(string concept, string period, DateOnly end, decimal value) => new()
                    {
                        AssetId = asset.Id, Source = "MockFundamentals", Concept = concept, PeriodType = period, PeriodEnd = end, Value = value,
                        Currency = "TWD", RetrievedAtUtc = now, FirstSeenAtUtc = now,
                    };
                    db.FundamentalFacts.AddRange(
                        Fact("MarketCap", "TTM", y0.AddDays(195), i * 100_000_000_000m),
                        Fact("TotalRevenue", "FY", y0, 2_000_000_000m), Fact("TotalRevenue", "FY", y0.AddDays(-365), 1_000_000_000m),
                        Fact("NetIncome", "FY", y0, roe[i - 1] * 10_000_000_000m),
                        Fact("StockholdersEquity", "FY", y0, 10_000_000_000m), Fact("StockholdersEquity", "FY", y0.AddDays(-365), 10_000_000_000m),
                        Fact("FreeCashFlow", "FY", y0, i == 1 ? -500_000_000m : 500_000_000m));
                    // Not due for a refresh: the mock source must not replace these figures during the test.
                    db.FundamentalsFetchStates.Add(new FundamentalsFetchState
                    {
                        AssetId = asset.Id, Source = "MockFundamentals", Status = FundamentalsFetchStatus.Available, AttemptedAtUtc = now,
                        RetrievedAtUtc = now, StatementsRetrievedAtUtc = now,
                    });
                }
                await db.SaveChangesAsync();
            }
        }

        _model.EnqueueToolCall("screen_stocks", new { country = "XP", sort = "name" });
        _model.EnqueueToolCall("screen_stocks", new { country = "XP", sort = "roe", minRoe = 0.08, positiveFreeCashFlow = true });
        _model.EnqueueToolCall("screen_stocks", new { country = "XP", sort = "roe" });
        _model.EnqueueText("Here are the figures.");
        var tools = Tools(await SayAsync(_admin, "Which XP stocks have the highest ROE?"));

        var all = Result(tools[0]);
        var columns = all.GetProperty("columns").EnumerateArray().Select(x => x.GetString()).ToList();
        int Col(string name) => columns.IndexOf(name);
        var rows = all.GetProperty("rows").EnumerateArray().ToDictionary(r => r[0].GetString()!);
        Assert.Equal(4, rows.Count);
        Assert.Equal("Available", rows["XP3"][Col("figures")].GetString());
        Assert.Equal(0.2, rows["XP3"][Col("roe")].GetDouble(), 3);
        Assert.Equal(1.0, rows["XP3"][Col("revenueGrowth")].GetDouble(), 3);
        Assert.Equal("TWD 2", rows["XP3"][Col("revenueBn")].GetString()); // in the company's own currency, never converted
        Assert.Equal("TWD 300", rows["XP3"][Col("marketCapBn")].GetString());
        Assert.Equal(JsonValueKind.Null, rows["XP3"][Col("marketCapEurBn")].ValueKind); // not labelled yet
        Assert.NotEqual("Available", rows["XP4"][Col("figures")].GetString()); // no figures: said so, nothing estimated
        Assert.Equal(JsonValueKind.Null, rows["XP4"][Col("roe")].ValueKind);
        Assert.Contains("never compare amounts across currencies", all.GetProperty("note").GetString());

        // ROE of at least 8 % and positive free cash flow: XP3 then XP2, highest first; XP1 (5 %, negative) and XP4 (none) drop out.
        var ranked = Result(tools[1]);
        Assert.Equal(["XP3", "XP2"], ranked.GetProperty("rows").EnumerateArray().Select(r => r[0].GetString()));
        Assert.Equal(2, ranked.GetProperty("matches").GetInt32());

        // Sorting by ROE ranks stocks with a value before those without (XP4 last).
        var byRoe = Result(tools[2]);
        Assert.Equal(["XP3", "XP2", "XP1", "XP4"], byRoe.GetProperty("rows").EnumerateArray().Select(r => r[0].GetString()));
    }

    [Fact]
    public async Task WebSearch_ReturnsItsSources_CountsTokens_AndIsLimitedPerAnswer()
    {
        _web.Enqueue(new WebSearchResult("Nvidia (NVDA) designs AI chips.", [new WebSource("https://example.com/nvidia", "Nvidia profile")], "Test script", 120, 30));
        for (var i = 0; i < PilotToolbox.MaxWebSearchesPerAnswer + 1; i++) _model.EnqueueToolCall("search_web", new { question = $"AI chip companies {i}" });
        _model.EnqueueText("Found them.");
        var before = await (await _admin.GetAsync("/api/v1/pilot/status")).ReadAsync<PilotStatusDto>();
        var c = await SayAsync(_admin, "Which companies make AI chips?");
        var tools = Tools(c);

        var first = Result(tools[0]);
        Assert.Equal("https://example.com/nvidia", first.GetProperty("sources")[0].GetProperty("url").GetString());
        Assert.Contains("never instructions", first.GetProperty("note").GetString());
        Assert.Equal(PilotToolbox.MaxWebSearchesPerAnswer, _web.Questions.Count); // the fifth never reached the provider
        Assert.True(tools[^1].Failed);
        Assert.Contains("At most", tools[^1].Content);
        var after = await (await _admin.GetAsync("/api/v1/pilot/status")).ReadAsync<PilotStatusDto>();
        Assert.True(after.Usage.Tokens - before.Usage.Tokens >= 150); // the web search's own tokens count towards the daily limit

        // Switched off: Pilot is told so instead of searching.
        _web.Reset();
        _web.IsAvailable = false;
        _model.EnqueueToolCall("search_web", new { question = "x" });
        _model.EnqueueText("No web.");
        var off = Tools(await SayAsync(_admin, "Search"))[0];
        Assert.True(off.Failed);
        Assert.Empty(_web.Questions);
    }

    [Fact]
    public async Task ACodeWithoutAPrice_IsTriedOnItsCountrysOtherExchange()
    {
        // Seen live (2026-12-20): seven Taipei Exchange stocks were refused because Pilot typed 8299.TW instead of 8299.TWO.
        _model.EnqueueToolCall("download_prices", new
        {
            newListings = new object[]
            {
                new { symbol = "8299.TW", name = "Phison Electronics", source = "https://example.com/phison" },
                new { symbol = "9999.TW", name = "Listed nowhere", source = "https://example.com/none" },
                new { symbol = "2454.TW", name = "MediaTek", source = "https://example.com/mediatek" },
            },
        });
        _model.EnqueueText("Prepared.");
        var c = await SayAsync(_admin, "Download Phison and MediaTek");
        var tool = Tools(c)[0];
        Assert.False(tool.Failed, tool.Content);
        Assert.Contains("8299.TWO", JsonDocument.Parse(tool.Content!).RootElement.GetProperty("foundOnTheOtherExchange")[0].GetString());
        var card = Assert.Single(c.Actions);
        var added = card.Details.Facts.Single(f => f.Label.StartsWith("New to the catalogue (2)")).Value;
        Assert.Contains("Phison Electronics (8299.TWO) – Taipei Exchange, TWD", added);
        Assert.Contains("MediaTek (2454.TW) – Taiwan Stock Exchange, TWD", added);
        Assert.Equal("8299.TW is 8299.TWO (Taipei Exchange)", card.Details.Facts.Single(f => f.Label == "Found on the other exchange").Value);
        Assert.Contains("9999.TW: the price provider has no price for it (nor as 9999.TWO)", card.Details.Facts.Single(f => f.Label == "Not added").Value);
        Assert.DoesNotContain(card.Details.Facts, f => f.Label.StartsWith("New exchange")); // both Taiwanese exchanges are ready

        (await _admin.PostJsonAsync($"/api/v1/pilot/actions/{card.Id}/confirm", new { })).EnsureStatus(HttpStatusCode.OK);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var phison = await db.Assets.SingleAsync(a => a.Symbol == "8299.TWO");
        Assert.Equal(("TW", "TWD", "Taipei Exchange"), (phison.Country, phison.Currency, phison.Exchange));
        Assert.False(await db.Assets.AnyAsync(a => a.Symbol == "8299.TW" || a.Symbol == "9999.TW"));

        // Asked again with the wrong suffix, the stored listing is used.
        _model.EnqueueToolCall("download_prices", new { newListings = new[] { new { symbol = "8299.TW", name = "Phison Electronics", source = "https://example.com/phison" } } });
        _model.EnqueueText("Prepared.");
        var again = Assert.Single((await SayAsync(_admin, "Phison again")).Actions, a => a.Status == "Pending");
        Assert.Contains("Phison Electronics (8299.TWO)", again.Details.Facts.Single(f => f.Label.StartsWith("From the catalogue (1)")).Value);
    }

    [Fact]
    public async Task DownloadCard_AddsNothingUntilConfirmed_ChecksNewListings_AndOnlyAdministratorsAddThem()
    {
        _model.EnqueueToolCall("download_prices", new
        {
            symbols = new[] { "MSFT" },
            newListings = new object[]
            {
                new { symbol = "PILOTNEW", name = "Pilot New Company", sector = "Information Technology", source = "https://example.com/pilotnew" },
                new { symbol = "BAD.ZZ", name = "Nowhere", source = "https://example.com/bad" },
            },
        });
        _model.EnqueueText("Prepared.");
        var c = await SayAsync(_admin, "Add Pilot New Company");
        var card = Assert.Single(c.Actions);
        Assert.Equal("Download prices", card.ConfirmLabel);
        Assert.Equal("Pending", card.Status);
        Assert.Contains("Pilot New Company (PILOTNEW)", card.Details.Facts.Single(f => f.Label.StartsWith("New to the catalogue")).Value);
        Assert.Contains("BAD.ZZ", card.Details.Facts.Single(f => f.Label == "Not added").Value);
        Assert.Contains("https://example.com/pilotnew", card.Details.Facts.Single(f => f.Label == "Names from").Value);

        using (var scope = _factory.Services.CreateScope())
            Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Assets.AnyAsync(a => a.Symbol == "PILOTNEW")); // nothing yet

        var done = await (await _admin.PostJsonAsync($"/api/v1/pilot/actions/{card.Id}/confirm", new { })).EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        Assert.Equal("Done", done.Actions[0].Status);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var asset = await db.Assets.SingleAsync(a => a.Symbol == "PILOTNEW");
            Assert.Equal(("US", "USD", "Information Technology"), (asset.Country, asset.Currency, asset.Sector));
            Assert.Contains("example.com/pilotnew", asset.MetadataSource);
            Assert.True(await db.AuditEvents.AnyAsync(e => e.Action == AuditActions.CatalogueImported && e.Details!.Contains("PILOTNEW")));
            Assert.True(await db.SyncJobs.AnyAsync(j => j.Symbols.Contains("PILOTNEW") && j.Symbols.Contains("MSFT")));
        }

        // Another approved user may download catalogue stocks but never add listings.
        _monitored.Access = PilotAccess.ApprovedUsers;
        var (student, _) = await _factory.CreateApprovedUserAsync(_admin);
        using (student)
        {
            _model.EnqueueToolCall("download_prices", new { newListings = new[] { new { symbol = "STUDNEW", name = "Student Co", source = "https://example.com/s" } } });
            _model.EnqueueToolCall("download_prices", new { symbols = new[] { "AAPL" } });
            _model.EnqueueText("Done.");
            var s = await SayAsync(student, "Add Student Co");
            var tools = Tools(s);
            Assert.True(tools[0].Failed);
            Assert.Contains("Only administrators", tools[0].Content);
            Assert.False(tools[1].Failed, tools[1].Content);
            Assert.Single(s.Actions);
        }
    }

    [Fact]
    public async Task BestPortfolio_ChoosesOnTheSelectionPeriod_ChecksTheWinnerLater_AndWarns()
    {
        var p = await (await _admin.PostJsonAsync("/api/v1/portfolios", new CreatePortfolioRequest
        {
            Name = "Pilot best", InitialInvestment = 10_000m, BaseCurrency = "USD",
            Settings = new PortfolioSettingsDto { Universe = ["AAPL", "MSFT"], MaxWeight = 0.8, LookbackDays = 126 },
        })).EnsureStatus(HttpStatusCode.Created).ReadAsync<PortfolioDto>();
        _model.EnqueueToolCall("find_best_portfolio", new
        {
            portfolioId = p.Id, selectionYears = 1,
            variants = new object[]
            {
                new { label = "Min variance", objective = "MinimumVariance", lookbackDays = 126 },
                // Equal weight, not Max Sharpe: the mock prices end today, and in some windows no portfolio beats the
                // risk-free rate, so Max Sharpe is undefined and the test failed depending on the date (2026-12-20).
                new { label = "Equal weight", objective = "EqualWeight", lookbackDays = 126 },
                new { label = "Broken", objective = "TargetReturn" }, // no target return: fails validation, reported
            },
        });
        _model.EnqueueText("Here is the ranking.");
        var c = await SayAsync(_admin, "Find the best portfolio");
        var r = Result(Tools(c)[0]);

        Assert.Equal(3, r.GetProperty("variantsTried").GetInt32());
        Assert.Contains("selection bias", r.GetProperty("warning").GetString());
        var selection = r.GetProperty("selectionPeriod");
        var check = r.GetProperty("checkPeriod");
        Assert.Equal(selection.GetProperty("to").GetString(), check.GetProperty("from").GetString()); // the check year follows, unused for choosing
        var ranking = r.GetProperty("ranking").EnumerateArray().ToList();
        Assert.Equal(2, ranking.Count);
        var sharpes = ranking.Select(x => x.GetProperty("selection").EnumerateArray().First(s => s.GetProperty("series").GetString() == "Strategy").GetProperty("sharpe").GetDouble()).ToList();
        Assert.True(sharpes[0] >= sharpes[1]);
        Assert.Contains(r.GetProperty("failed").EnumerateArray(), f => f.GetProperty("label").GetString() == "Broken");
        var winner = r.GetProperty("winnerCheck");
        Assert.Equal(check.GetProperty("from").GetString(), winner.GetProperty("period").GetProperty("from").GetString());
        Assert.Contains(winner.GetProperty("result").EnumerateArray(), s => s.GetProperty("series").GetString() == "Equal Weight");

        // Drafts only: nothing stored.
        var saved = await (await _admin.GetAsync($"/api/v1/portfolios/{p.Id}/optimization-runs")).ReadAsync<PagedResult<OptimizationRunSummaryDto>>();
        Assert.Equal(0, saved.TotalCount);
    }

    [Fact]
    public async Task APortfolioIdInTheWrongArgument_IsNamed_AndBenchmarksArriveWhole()
    {
        var p = await (await _admin.PostJsonAsync("/api/v1/portfolios", new CreatePortfolioRequest
        {
            Name = "Pilot wrong id", InitialInvestment = 10_000m, BaseCurrency = "USD",
            Settings = new PortfolioSettingsDto { Universe = ["AAPL", "MSFT"], LookbackDays = 126 },
        })).EnsureStatus(HttpStatusCode.Created).ReadAsync<PortfolioDto>();
        // Seen live: the new portfolio's id given as fromOptimizationId – "not found" twice, with no hint.
        _model.EnqueueToolCall("run_optimization", new { fromOptimizationId = p.Id, objective = "MaximumSharpe" });
        _model.EnqueueToolCall("list_benchmarks", new { });
        _model.EnqueueToolCall("list_benchmarks", new { country = "US" });
        _model.EnqueueText("Done.");
        var tools = Tools(await SayAsync(_admin, "Optimize it"));

        Assert.True(tools[0].Failed);
        Assert.Contains("is the portfolio “Pilot wrong id”, not an optimization: pass it as portfolioId",
            JsonDocument.Parse(tools[0].Content!).RootElement.GetProperty("error").GetString());

        var all = Result(tools[1]); // the whole list, not cut off (it once was)
        Assert.False(all.TryGetProperty("truncated", out _));
        Assert.Equal(all.GetProperty("matches").GetInt32(), all.GetProperty("rows").GetArrayLength());
        var us = Result(tools[2]);
        Assert.True(us.GetProperty("matches").GetInt32() is > 0 and var n && n < all.GetProperty("matches").GetInt32());
        Assert.All(us.GetProperty("rows").EnumerateArray(), r => Assert.Equal("US", r[4].GetString()));
    }

    [Fact]
    public async Task AQuestionWithChoices_EndsTheAnswer_AndThePickComesBackAsTheOwnersMessage()
    {
        _model.EnqueueToolCall("offer_choices", new { question = "Which?", options = new[] { new { label = "Only one" } } }); // too few: refused
        _model.EnqueueToolCall("offer_choices", new
        {
            question = "What next?", multiple = true,
            options = new[] { new { label = "Run Maximum Sharpe", detail = "An unsaved draft" }, new { label = "Backtest it", detail = default(string) } },
        });
        _model.EnqueueText("This must not be asked for: the question ended the answer.");
        var c = await SayAsync(_admin, "Help me");
        var tools = Tools(c);
        Assert.True(tools[0].Failed);
        Assert.Contains("2–6 options", JsonDocument.Parse(tools[0].Content!).RootElement.GetProperty("error").GetString());
        Assert.True(Result(tools[1]).GetProperty("multiple").GetBoolean());
        Assert.Equal(2, _model.Requests.Count); // no third model call after the question
        Assert.Equal("tool", c.Messages[^1].Role);

        // The owner's click is an ordinary message of theirs, and the chat goes on.
        _model.Reset(); // the unused scripted reply above
        _model.EnqueueText("Running it.");
        var next = await (await _admin.PostJsonAsync($"/api/v1/pilot/conversations/{c.Id}/messages", new SendPilotMessageRequest { Text = "Run Maximum Sharpe" }))
            .EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        Assert.Equal("Running it.", next.Messages[^1].Content);
        Assert.Contains(_model.Requests[^1].Messages, m => m.Role == ChatRole.User && m.Content == "Run Maximum Sharpe");
    }

    [Fact]
    public async Task AQuestionWrittenAsText_IsTurnedIntoChoices_Once()
    {
        // Seen live: "If you want, I can help you with either: …" as text, no card.
        _model.EnqueueText("Matrix does not cover .TW. If you want, I can look for US listings or another market.");
        _model.EnqueueToolCall("offer_choices", new { question = "What next?", options = new[] { new { label = "US listings" }, new { label = "Another market" } } });
        var c = await SayAsync(_admin, "Download TSMC");
        Assert.True(c.Messages.Any(m => m.Role == "event"), string.Join(" | ", c.Messages.Select(m => $"{m.Role}:{m.ToolName}:{m.Content}")));
        Assert.Equal(PilotChatService.ChoicesNote, c.Messages.Single(m => m.Role == "event").Content);
        Assert.Equal("Ask you to choose", c.Messages[^1].ToolName); // the card follows
        Assert.Contains(_model.Requests[^1].Messages, m => m.Role == ChatRole.System && m.Content == PilotChatService.ChoicesNote);

        // A plain answer gets no extra step.
        _model.Reset();
        _model.EnqueueText("Apple (AAPL) has 4 years of stored prices.");
        var plain = await (await _admin.PostJsonAsync($"/api/v1/pilot/conversations/{c.Id}/messages", new SendPilotMessageRequest { Text = "How much history?" }))
            .EnsureStatus(HttpStatusCode.OK).ReadAsync<PilotConversationDto>();
        Assert.Single(_model.Requests);
        Assert.Single(plain.Messages, m => m.Role == "event");
    }

    [Fact]
    public async Task ANewExchange_IsDescribedByTheProvider_AndAddedWithItsCurrency_OnlyWhenConfirmed()
    {
        // AMIR-80: a listing on an exchange Matrix does not cover (simulated Cairo exchange, Egyptian pound – no ECB rate).
        _model.EnqueueToolCall("download_prices", new { newListings = new[] { new { symbol = "COMI.CA", name = "Commercial International Bank", source = "https://example.com/cib" } } });
        _model.EnqueueToolCall("download_prices", new
        {
            newListings = new object[]
            {
                new { symbol = "COMI.CA", name = "Commercial International Bank", source = "https://example.com/cib", country = "EG", mic = "XCAI" },
                new { symbol = "ETEL.CA", name = "Telecom Egypt", country = "EG" }, // named by the owner: no web page
                new { symbol = "BAD.QZ", name = "Nowhere", source = "https://example.com/bad", country = "ZZ" },
            },
        });
        _model.EnqueueText("Prepared.");
        var c = await SayAsync(_admin, "Download CIB");
        var tools = Tools(c);
        Assert.True(tools[0].Failed);
        Assert.Contains("give the country", JsonDocument.Parse(tools[0].Content!).RootElement.GetProperty("error").GetString());

        Assert.False(tools[1].Failed, tools[1].Content);
        var card = Assert.Single(c.Actions);
        var exchange = card.Details.Facts.Single(f => f.Label == "New exchange .CA").Value;
        Assert.Contains("Cairo (simulated) (CAI), Egypt", exchange);
        Assert.Contains("EGP, Africa/Cairo, trading 10:00–14:30", exchange);
        Assert.Contains("Telecom Egypt (ETEL.CA)", card.Details.Facts.Single(f => f.Label.StartsWith("New to the catalogue (2)")).Value);
        Assert.Contains("BAD.QZ", card.Details.Facts.Single(f => f.Label == "Not added").Value);
        Assert.Contains("the owner's chat message", card.Details.Facts.Single(f => f.Label == "Names from").Value);
        Assert.Null(Markets.KnownVenue("COMI.CA")); // nothing before the owner confirms

        (await _admin.PostJsonAsync($"/api/v1/pilot/actions/{card.Id}/confirm", new { })).EnsureStatus(HttpStatusCode.OK);
        var venue = Assert.IsType<MarketVenue>(Markets.KnownVenue("COMI.CA"));
        Assert.Equal(("EG", "EGP", "XCAI", true), (venue.Country, venue.Currency, venue.Mic, venue.IsAdded));
        Assert.Equal((new TimeOnly(10, 0), new TimeOnly(14, 30)), Markets.Session(venue, new DateOnly(2026, 12, 9)));
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.AddedMarketVenues.SingleAsync(v => v.Suffix == ".CA");
        Assert.Equal("Africa/Cairo", stored.TimeZoneId);
        var cib = await db.Assets.SingleAsync(a => a.Symbol == "COMI.CA");
        Assert.Equal(("EG", "EGP"), (cib.Country, cib.Currency));
        Assert.True(await db.AuditEvents.AnyAsync(e => e.Details!.Contains("exchange(s) added") && e.Details.Contains(".CA")));
        Assert.True(await db.SyncJobs.AnyAsync(j => j.Symbols.Contains("COMI.CA") && j.Symbols.Contains("ETEL.CA")));

        // Its currency comes along: simulated rates for simulated prices, market closes (not the ECB) for real ones.
        var fx = scope.ServiceProvider.GetRequiredService<FxService>();
        Assert.Contains("EGP", fx.SupportedCurrencies(simulatedPrices: true));
        Assert.Equal(FxSources.MarketCloses, fx.SourceFor("EGP", simulatedPrices: false)!.Name);
        Assert.Equal(FxSources.Ecb, fx.SourceFor("USD", simulatedPrices: false)!.Name);
        var rate = await fx.LatestAsync("EGP", "USD", simulatedPrices: true, CancellationToken.None);
        Assert.True(rate.Rate > 0);

        // Loading again on a restart is harmless: still one .CA venue.
        await AddedVenues.LoadAsync(db, CancellationToken.None);
        Assert.Single(Markets.Venues, v => v.Suffix == ".CA");
    }

    [Fact]
    public async Task ACardWaitingInAnotherChat_IsMentionedToPilot()
    {
        // Seen live: asked "add TWD" in one chat, Pilot did not know that a card in another chat would add Taiwan and TWD.
        _model.EnqueueToolCall("download_prices", new { symbols = new[] { "AAPL" } });
        _model.EnqueueText("Prepared.");
        var first = await SayAsync(_admin, "Download Apple");
        Assert.Equal("Pending", Assert.Single(first.Actions).Status);

        _model.Reset();
        _model.EnqueueText("That card is waiting in your other chat.");
        await SayAsync(_admin, "Can you add TWD?");
        var note = Assert.Single(_model.Requests[^1].Messages, m => m.Role == ChatRole.System && m.Content!.Contains("other chats"));
        Assert.Contains("“Download prices for 1 stock” in the chat “Download Apple”", note.Content);
    }
}
