using System.ComponentModel.DataAnnotations;

namespace PortfolioOptimizer.Application.Dtos;

/// <summary>Whether Matrix Pilot can answer, with which model, and the tools it may use (D-88).</summary>
public sealed record PilotStatusDto(bool Available, string Provider, string Model, string? Reason, bool IsTestScript, IReadOnlyList<PilotToolInfoDto> Tools);

/// <summary><paramref name="Kind"/>: "Read" (looks data up) or "Analyze" (computes an unsaved draft – nothing is stored, D-80).</summary>
public sealed record PilotToolInfoDto(string Name, string Label, string Description, string Kind);

public sealed record PilotConversationSummaryDto(Guid Id, string Title, DateTime CreatedAtUtc, DateTime UpdatedAtUtc, int Messages);

public sealed record PilotConversationDto(Guid Id, string Title, DateTime CreatedAtUtc, DateTime UpdatedAtUtc, IReadOnlyList<PilotMessageDto> Messages);

public sealed record PilotToolCallDto(string Id, string Name, string Label, string Arguments);

/// <summary>
/// One entry of a conversation. <paramref name="Role"/>: "user", "assistant" (model text and the tool calls it made) or "tool"
/// (a tool result as JSON). <paramref name="Failed"/> on an assistant entry: written by Matrix because the model could not answer.
/// </summary>
public sealed record PilotMessageDto(
    Guid Id,
    int Sequence,
    string Role,
    string? Content,
    IReadOnlyList<PilotToolCallDto> ToolCalls,
    string? ToolCallId,
    string? ToolName,
    bool Failed,
    string? Model,
    DateTime CreatedAtUtc);

public sealed record SendPilotMessageRequest
{
    [Required, StringLength(4000, MinimumLength = 1)] public string Text { get; init; } = "";
}
