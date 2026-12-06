using System.Text.Json;

namespace PortfolioOptimizer.Application.Abstractions;

public enum ChatRole { System, User, Assistant, Tool }

/// <summary>A tool call the model asked for; <paramref name="Arguments"/> is the model's JSON text, checked by the tool.</summary>
public sealed record ChatToolCall(string Id, string Name, string Arguments);

/// <summary>
/// One message of a chat request. System messages are written by the application (trusted); user and tool messages are
/// data. An assistant message carries the tool calls it made; a tool message answers one of them (<paramref name="ToolCallId"/>).
/// </summary>
public sealed record ChatTurn(ChatRole Role, string? Content, IReadOnlyList<ChatToolCall>? ToolCalls = null, string? ToolCallId = null);

/// <summary>A tool the model may call: its name, what it does and a JSON schema of its arguments.</summary>
public sealed record ChatToolDefinition(string Name, string Description, JsonElement Parameters);

public sealed record ChatRequest(
    string Purpose,
    IReadOnlyList<ChatTurn> Messages,
    IReadOnlyList<ChatToolDefinition> Tools,
    int MaxOutputTokens = 4000,
    TimeSpan? Timeout = null);

/// <summary>The model's answer: text, tool calls, or both.</summary>
public sealed record ChatResponse(string? Content, IReadOnlyList<ChatToolCall> ToolCalls, string Model, int InputTokens, int OutputTokens, double LatencyMs);

/// <summary>
/// A chat model with tool calling, used only by Matrix Pilot (D-88). Failures are <see cref="LanguageModelException"/>s;
/// the caller shows them and never substitutes an answer of its own.
/// </summary>
public interface IChatModel
{
    string Provider { get; }
    string Model { get; }
    bool IsAvailable { get; }
    Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken ct);
}
