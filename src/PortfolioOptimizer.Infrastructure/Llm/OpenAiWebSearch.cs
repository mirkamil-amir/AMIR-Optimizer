using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PortfolioOptimizer.Application.Abstractions;

namespace PortfolioOptimizer.Infrastructure.Llm;

/// <summary>
/// Matrix Pilot's web search (AMIR-79, D-89): OpenAI's Responses API with its <c>web_search</c> tool
/// (<c>POST https://api.openai.com/v1/responses</c>), same key and model as the chat. Returns the answer and every cited page
/// (url_citation annotations; the search call's own source list when the answer cites none). The key is only in the
/// Authorization header and never logged; the question is not logged either.
/// </summary>
public sealed class OpenAiWebSearch : IWebSearch
{
    public const string Endpoint = "https://api.openai.com/v1/responses";
    private const string Instructions =
        "Answer from current web pages, briefly and factually: company names, their stock tickers and exchanges, and what the " +
        "companies do. Cite the pages. Do not give stock prices, price targets, forecasts or buy/sell advice.";

    private readonly HttpClient _http;
    private readonly PilotModelOptions _options;
    private readonly ILogger<OpenAiWebSearch> _logger;
    private readonly string? _key;
    private readonly string _model;

    public OpenAiWebSearch(HttpClient http, PilotModelOptions options, ILogger<OpenAiWebSearch> logger)
    {
        _http = http;
        _options = options;
        _logger = logger;
        _key = string.IsNullOrWhiteSpace(options.ApiKey) ? null : options.ApiKey.Trim();
        _model = string.IsNullOrWhiteSpace(options.Model) ? "" : options.Model.Trim();
    }

    public bool IsAvailable => _options.WebSearch && _key is not null && _model.Length > 0;

    public async Task<WebSearchResult> SearchAsync(string question, CancellationToken ct)
    {
        if (!IsAvailable) throw new LanguageModelException(LlmFailure.Unavailable, "Web search is not configured for Matrix Pilot.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        HttpResponseMessage response;
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = JsonContent.Create(BuildRequest(question, _model)) };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
            response = await _http.SendAsync(message, timeout.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new LanguageModelException(LlmFailure.Timeout, "The web search did not answer in time.", ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("Web search to OpenAI failed: {Type}", ex.GetType().Name);
            throw new LanguageModelException(LlmFailure.Unavailable, "The web-search provider could not be reached.", ex);
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) return Parse(text);
            var status = (int)response.StatusCode;
            _logger.LogWarning("Web search to OpenAI failed: HTTP {Status}", status);
            throw response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => new LanguageModelException(LlmFailure.RateLimited, "The web-search provider is rate limiting requests (quota)."),
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new LanguageModelException(LlmFailure.Unauthorized, "The web-search provider rejected the API key."),
                _ => new LanguageModelException(LlmFailure.ProviderError, $"The web-search provider returned HTTP {status}."),
            };
        }
    }

    public static JsonObject BuildRequest(string question, string model) => new()
    {
        ["model"] = model,
        ["instructions"] = Instructions,
        ["input"] = question,
        ["tools"] = new JsonArray(new JsonObject { ["type"] = "web_search" }),
        ["include"] = new JsonArray("web_search_call.action.sources"),
        ["max_output_tokens"] = 6000,
    };

    /// <summary>The answer text and its sources (cited pages first, in order, without duplicates).</summary>
    public static WebSearchResult Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var answer = new List<string>();
        var cited = new List<WebSource>();
        var searched = new List<WebSource>();
        if (root.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
            foreach (var item in output.EnumerateArray())
            {
                var type = item.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (type == "message" && item.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                    foreach (var part in content.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String) answer.Add(tx.GetString()!);
                        if (part.TryGetProperty("annotations", out var notes) && notes.ValueKind == JsonValueKind.Array)
                            foreach (var n in notes.EnumerateArray())
                                if (n.TryGetProperty("type", out var nt) && nt.GetString() == "url_citation" && Source(n) is { } s) cited.Add(s);
                    }
                else if (type == "web_search_call" && item.TryGetProperty("action", out var action)
                         && action.TryGetProperty("sources", out var sources) && sources.ValueKind == JsonValueKind.Array)
                    foreach (var s in sources.EnumerateArray())
                        if (Source(s) is { } src) searched.Add(src);
            }
        var text = string.Join("\n", answer).Trim();
        if (text.Length == 0) throw new LanguageModelException(LlmFailure.InvalidOutput, "The web search returned no answer.");
        var all = (cited.Count > 0 ? cited : searched).DistinctBy(s => s.Url).Take(12).ToList();
        int Count(string name) => root.TryGetProperty("usage", out var u) && u.TryGetProperty(name, out var v) && v.TryGetInt32(out var x) ? x : 0;
        return new WebSearchResult(text, all, "OpenAI web search", Count("input_tokens"), Count("output_tokens"));
    }

    private static WebSource? Source(JsonElement e)
    {
        var url = e.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http")) return null;
        var title = e.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        return new WebSource(url, string.IsNullOrWhiteSpace(title) ? uri.Host : title!);
    }
}

/// <summary>No web search configured: Pilot says so.</summary>
public sealed class DisabledWebSearch : IWebSearch
{
    public bool IsAvailable => false;
    public Task<WebSearchResult> SearchAsync(string question, CancellationToken ct) =>
        throw new LanguageModelException(LlmFailure.Unavailable, "Web search is not configured for Matrix Pilot.");
}

/// <summary>Test script for web search – not the web. Tests enqueue answers; without one it returns a fixed answer with one example source.</summary>
public sealed class MockWebSearch : IWebSearch
{
    private readonly Queue<WebSearchResult> _scripted = new();
    private readonly Lock _gate = new();
    public bool IsAvailable { get; set; } = true;
    public List<string> Questions { get; } = [];

    public void Enqueue(WebSearchResult result) { lock (_gate) _scripted.Enqueue(result); }
    public void Reset() { lock (_gate) { _scripted.Clear(); Questions.Clear(); } }

    public Task<WebSearchResult> SearchAsync(string question, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        WebSearchResult? next;
        lock (_gate)
        {
            Questions.Add(question);
            _scripted.TryDequeue(out next);
        }
        if (!IsAvailable) throw new LanguageModelException(LlmFailure.Unavailable, "Mock web search disabled.");
        return Task.FromResult(next ?? new WebSearchResult("Test script – not the web. No pages were searched.",
            [new WebSource("https://example.test/web-search", "Test page")], "Test script", 0, 0));
    }
}
