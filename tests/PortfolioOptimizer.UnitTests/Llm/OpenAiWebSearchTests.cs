using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Infrastructure.Llm;

namespace PortfolioOptimizer.UnitTests.Llm;

/// <summary>Matrix Pilot's web search over OpenAI's Responses API (synthetic payloads in the documented shape, AMIR-79).</summary>
public sealed class OpenAiWebSearchTests
{
    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Sent { get; private set; }
        public string? Authorization { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Authorization = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private const string Answer = """
        {"output":[
          {"type":"web_search_call","id":"ws_1","status":"completed","action":{"type":"search","sources":[{"type":"url","url":"https://searched.example/a"}]}},
          {"type":"message","role":"assistant","content":[{"type":"output_text","text":"Nvidia (NVDA) designs AI chips.",
            "annotations":[{"type":"url_citation","start_index":0,"end_index":6,"url":"https://example.com/nvidia","title":"Nvidia profile"},
                           {"type":"url_citation","start_index":0,"end_index":6,"url":"https://example.com/nvidia","title":"Nvidia profile"},
                           {"type":"url_citation","start_index":0,"end_index":6,"url":"javascript:alert(1)","title":"bad"}]}]}],
         "usage":{"input_tokens":900,"output_tokens":120}}
        """;

    private static OpenAiWebSearch Search(StubHandler handler, bool enabled = true) =>
        new(new HttpClient(handler), new PilotModelOptions { Provider = "OpenAI", Model = "gpt-test", ApiKey = "sk-test", WebSearch = enabled },
            NullLogger<OpenAiWebSearch>.Instance);

    [Fact]
    public async Task SendsTheWebSearchTool_AndReturnsTheAnswerWithItsCitedPages()
    {
        var handler = new StubHandler(HttpStatusCode.OK, Answer);
        var r = await Search(handler).SearchAsync("AI chip makers", CancellationToken.None);
        Assert.Contains("\"type\":\"web_search\"", handler.Sent);
        Assert.Contains("\"input\":\"AI chip makers\"", handler.Sent);
        Assert.Equal("Bearer sk-test", handler.Authorization);
        Assert.Equal("Nvidia (NVDA) designs AI chips.", r.Answer);
        var source = Assert.Single(r.Sources); // duplicates merged, non-web addresses dropped
        Assert.Equal(("https://example.com/nvidia", "Nvidia profile"), (source.Url, source.Title));
        Assert.Equal((900, 120), (r.InputTokens, r.OutputTokens));
    }

    [Fact]
    public void WithoutCitations_TheSearchedPagesAreTheSources()
    {
        var r = OpenAiWebSearch.Parse(Answer.Replace("url_citation", "file_citation"));
        Assert.Equal("https://searched.example/a", Assert.Single(r.Sources).Url);
    }

    [Fact]
    public async Task Failures_AreLanguageModelExceptions_AndSwitchedOffMeansUnavailable()
    {
        var limited = await Assert.ThrowsAsync<LanguageModelException>(() => Search(new StubHandler(HttpStatusCode.TooManyRequests, "{}")).SearchAsync("x", CancellationToken.None));
        Assert.Equal(LlmFailure.RateLimited, limited.Failure);
        Assert.Throws<LanguageModelException>(() => OpenAiWebSearch.Parse("""{"output":[]}"""));
        var off = Search(new StubHandler(HttpStatusCode.OK, Answer), enabled: false);
        Assert.False(off.IsAvailable);
        await Assert.ThrowsAsync<LanguageModelException>(() => off.SearchAsync("x", CancellationToken.None));
    }
}

public class PilotAsksTheOwnerTests
{
    [Theory]
    [InlineData("If you want, I can look for US listings.", true)]
    [InlineData("Would you like me to run it", true)]
    [InlineData("Shall I backtest it?", true)]
    [InlineData("Let me know which market you prefer.", true)]
    [InlineData("Apple (AAPL) has 4 years of prices.", false)]
    [InlineData("The ranking is above. Equal weight did better on the check year.", false)]
    [InlineData("", false)]
    public void RecognisesAQuestionForTheOwner(string text, bool asks) =>
        Assert.Equal(asks, PortfolioOptimizer.Application.Pilot.PilotChatService.AsksTheOwner(text));
}
