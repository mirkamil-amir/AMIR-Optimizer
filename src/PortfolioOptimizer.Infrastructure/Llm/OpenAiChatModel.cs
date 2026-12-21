using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PortfolioOptimizer.Application.Abstractions;

namespace PortfolioOptimizer.Infrastructure.Llm;

/// <summary>Settings of Matrix Pilot's chat model (section <c>Pilot</c>, D-88).</summary>
public sealed class PilotModelOptions
{
    public const string Section = "Pilot";

    /// <summary>None (default: Pilot is unavailable), OpenAI, or Mock (tests and the e2e stack: a test script, not an AI).</summary>
    public string Provider { get; set; } = "None";
    /// <summary>OpenAI model id (no default is assumed; compose sets one).</summary>
    public string? Model { get; set; }
    /// <summary>Secret: supply as environment variable Pilot__ApiKey (compose reads OPENAI_API_KEY); never commit or log it.</summary>
    public string? ApiKey { get; set; }
    public int TimeoutSeconds { get; set; } = 90;
    public int MaxRetries { get; set; } = 2;
    public double RetryBaseSeconds { get; set; } = 3;
    public double MaxRetryWaitSeconds { get; set; } = 30;
    /// <summary>Lets Pilot search the web with the same key and model (AMIR-79, D-89); on unless switched off.</summary>
    public bool WebSearch { get; set; } = true;
}

/// <summary>
/// OpenAI chat completions with function tools (<c>POST https://api.openai.com/v1/chat/completions</c>). Sends only the
/// messages and tools the caller built; the key goes in the <c>Authorization</c> header and is never logged; failures
/// are mapped to <see cref="LanguageModelException"/> (status only in the log – the body can echo the request).
/// </summary>
public sealed class OpenAiChatModel : IChatModel
{
    public const string Endpoint = "https://api.openai.com/v1/chat/completions";

    private readonly HttpClient _http;
    private readonly PilotModelOptions _options;
    private readonly ILogger<OpenAiChatModel> _logger;
    private readonly string? _key;

    public OpenAiChatModel(HttpClient http, PilotModelOptions options, ILogger<OpenAiChatModel> logger)
    {
        _http = http;
        _options = options;
        _logger = logger;
        _key = string.IsNullOrWhiteSpace(options.ApiKey) ? null : options.ApiKey.Trim();
        Model = string.IsNullOrWhiteSpace(options.Model) ? "" : options.Model.Trim();
    }

    public string Provider => "OpenAI";
    public string Model { get; }
    public bool IsAvailable => _key is not null && Model.Length > 0;

    public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken ct)
    {
        if (!IsAvailable) throw new LanguageModelException(LlmFailure.Unavailable, "No OpenAI key or model is configured for Matrix Pilot.");
        var retry = new LanguageModelOptions
        {
            MaxRetries = _options.MaxRetries, RetryBaseSeconds = _options.RetryBaseSeconds, MaxRetryWaitSeconds = _options.MaxRetryWaitSeconds,
        };
        var sw = Stopwatch.StartNew();
        for (var attempt = 0; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(request.Timeout ?? TimeSpan.FromSeconds(_options.TimeoutSeconds));
            HttpResponseMessage response;
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = JsonContent.Create(BuildRequest(request, Model)) };
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
                response = await _http.SendAsync(message, timeout.Token);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new LanguageModelException(LlmFailure.Timeout, "The language model did not answer in time.", ex);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning("Chat call {Purpose} to OpenAI failed: {Type}", request.Purpose, ex.GetType().Name);
                throw new LanguageModelException(LlmFailure.Unavailable, "The language-model provider could not be reached.", ex);
            }

            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                if (response.IsSuccessStatusCode) return Parse(text, Model, sw.Elapsed.TotalMilliseconds);
                var status = (int)response.StatusCode;
                if (LlmRetry.Delay(response.StatusCode, response.Headers.RetryAfter, null, attempt, retry, DateTimeOffset.UtcNow) is { } wait)
                {
                    _logger.LogInformation("Chat call {Purpose} to OpenAI: HTTP {Status}, retry {Attempt} in {Seconds:0.#} s", request.Purpose, status, attempt + 1, wait.TotalSeconds);
                    await Task.Delay(wait, ct);
                    continue;
                }
                _logger.LogWarning("Chat call {Purpose} to OpenAI failed: HTTP {Status}", request.Purpose, status);
                throw response.StatusCode switch
                {
                    HttpStatusCode.TooManyRequests => new LanguageModelException(LlmFailure.RateLimited, "The language-model provider is rate limiting requests (quota)."),
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new LanguageModelException(LlmFailure.Unauthorized, "The language-model provider rejected the API key."),
                    HttpStatusCode.NotFound => new LanguageModelException(LlmFailure.ModelNotFound, $"The model {Model} is not available for this key."),
                    _ => new LanguageModelException(LlmFailure.ProviderError, $"The language-model provider returned HTTP {status}."),
                };
            }
        }
    }

    /// <summary>The chat-completions body: messages in order, function tools, and a token limit that leaves room for reasoning.</summary>
    public static JsonObject BuildRequest(ChatRequest request, string model)
    {
        var messages = new JsonArray();
        foreach (var m in request.Messages)
        {
            var o = new JsonObject
            {
                ["role"] = m.Role switch { ChatRole.System => "system", ChatRole.User => "user", ChatRole.Assistant => "assistant", _ => "tool" },
                ["content"] = m.Content,
            };
            if (m.ToolCalls is { Count: > 0 } calls)
                o["tool_calls"] = new JsonArray([.. calls.Select(c => (JsonNode)new JsonObject
                {
                    ["id"] = c.Id, ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments },
                })]);
            if (m.Role == ChatRole.Tool) o["tool_call_id"] = m.ToolCallId;
            messages.Add(o);
        }
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages,
            // Reasoning models count their reasoning as output: the limit gets room for it.
            ["max_completion_tokens"] = request.MaxOutputTokens + 8000,
        };
        if (request.Tools.Count > 0)
            body["tools"] = new JsonArray([.. request.Tools.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = JsonNode.Parse(t.Parameters.GetRawText()),
                },
            })]);
        return body;
    }

    /// <summary>Maps a chat-completions response; a cut-off or filtered answer is a failure, never a partial answer.</summary>
    public static ChatResponse Parse(string responseBody, string model, double latencyMs)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(responseBody).RootElement; }
        catch (JsonException ex) { throw new LanguageModelException(LlmFailure.InvalidOutput, "The provider's response was not valid JSON.", ex); }
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            throw new LanguageModelException(LlmFailure.InvalidOutput, "The provider returned no answer.");
        var choice = choices[0];
        switch (choice.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null)
        {
            case "length": throw new LanguageModelException(LlmFailure.InvalidOutput, "The model's answer was cut off.");
            case "content_filter": throw new LanguageModelException(LlmFailure.Refused, "The model declined the request (content_filter).");
        }
        if (!choice.TryGetProperty("message", out var message))
            throw new LanguageModelException(LlmFailure.InvalidOutput, "The provider returned no message.");
        var content = message.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        var calls = new List<ChatToolCall>();
        if (message.TryGetProperty("tool_calls", out var tc) && tc.ValueKind == JsonValueKind.Array)
            foreach (var call in tc.EnumerateArray())
            {
                if (!call.TryGetProperty("function", out var fn)) continue;
                var id = call.TryGetProperty("id", out var i) ? i.GetString() : null;
                var name = fn.TryGetProperty("name", out var n) ? n.GetString() : null;
                var args = fn.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : "{}";
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) continue;
                calls.Add(new ChatToolCall(id, name, args ?? "{}"));
            }
        if (string.IsNullOrWhiteSpace(content) && calls.Count == 0)
            throw new LanguageModelException(LlmFailure.InvalidOutput, "The model returned neither text nor a tool call.");
        int Count(string name) => root.TryGetProperty("usage", out var u) && u.TryGetProperty(name, out var v) && v.TryGetInt32(out var x) ? x : 0;
        var version = root.TryGetProperty("model", out var mv) && mv.ValueKind == JsonValueKind.String && mv.GetString() is { Length: > 0 } s ? s : model;
        return new ChatResponse(content, calls, version, Count("prompt_tokens"), Count("completion_tokens"), latencyMs);
    }
}

/// <summary>Matrix Pilot is not configured: the chat says so and nothing is sent anywhere.</summary>
public sealed class DisabledChatModel : IChatModel
{
    public string Provider => "None";
    public string Model => "none";
    public bool IsAvailable => false;
    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken ct) =>
        throw new LanguageModelException(LlmFailure.Unavailable, "Matrix Pilot has no language model configured.");
}

/// <summary>
/// Deterministic test script for automated tests and the e2e stack – not an AI. Tests enqueue answers; without one it
/// calls the first tool once (if any) and then answers with a fixed sentence naming how many results it saw.
/// </summary>
public sealed class MockChatModel : IChatModel
{
    private readonly Queue<Func<ChatRequest, ChatResponse>> _scripted = new();
    private readonly Lock _gate = new();

    public string Provider => "Mock";
    public string Model => "test-script";
    public bool IsAvailable { get; set; } = true;
    public List<ChatRequest> Requests { get; } = [];

    public void Enqueue(Func<ChatRequest, ChatResponse> next) { lock (_gate) _scripted.Enqueue(next); }
    public void EnqueueText(string text) => Enqueue(_ => Answer(text, []));
    public void EnqueueToolCall(string name, object arguments) =>
        Enqueue(_ => Answer(null, [new ChatToolCall($"call_{Guid.NewGuid():N}", name, JsonSerializer.Serialize(arguments))]));
    public void EnqueueFailure(LlmFailure failure) => Enqueue(_ => throw new LanguageModelException(failure, $"Simulated {failure}."));
    public void Reset() { lock (_gate) { _scripted.Clear(); Requests.Clear(); } }

    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); // like a real call: a stopped or timed-out answer gets no further reply
        Func<ChatRequest, ChatResponse>? next;
        lock (_gate)
        {
            Requests.Add(request);
            _scripted.TryDequeue(out next);
        }
        if (!IsAvailable) throw new LanguageModelException(LlmFailure.Unavailable, "Mock chat model disabled.");
        if (next is not null) return Task.FromResult(next(request));
        // Default script: one tool call after a user message, then a fixed answer.
        var last = request.Messages[^1];
        if (last.Role == ChatRole.User && request.Tools.Count > 0)
        {
            // "Create the portfolio <name>" prepares that action (e2e: the confirmation card, AMIR-76).
            const string create = "Create the portfolio ";
            if (last.Content is { } said && said.StartsWith(create, StringComparison.Ordinal) && request.Tools.Any(t => t.Name == "create_portfolio"))
                return Task.FromResult(Answer(null, [new ChatToolCall($"call_{Guid.NewGuid():N}", "create_portfolio",
                    JsonSerializer.Serialize(new { name = said[create.Length..].Trim() }))]));
            var tool = request.Tools.FirstOrDefault(t => t.Name == "list_portfolios") ?? request.Tools[0];
            return Task.FromResult(Answer(null, [new ChatToolCall($"call_{Guid.NewGuid():N}", tool.Name, "{}")]));
        }
        var results = request.Messages.Count(m => m.Role == ChatRole.Tool);
        return Task.FromResult(Answer($"Test script – not an AI. I looked at {results} tool result(s).", []));
    }

    private ChatResponse Answer(string? text, IReadOnlyList<ChatToolCall> calls) => new(text, calls, Model, 100, 20, 1);
}
