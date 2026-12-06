using System.ComponentModel.DataAnnotations;

namespace PortfolioOptimizer.Application.Dtos;

/// <summary>Whether Matrix Pilot can answer, with which model, and the tools it may use (D-88).</summary>
public sealed record PilotStatusDto(bool Available, string Provider, string Model, string? Reason, bool IsTestScript, IReadOnlyList<PilotToolInfoDto> Tools);

/// <summary><paramref name="Kind"/>: "Read" (looks data up), "Analyze" (computes an unsaved draft – nothing is stored, D-80) or
/// "Act" (prepares a change that runs only after the owner confirms it, AMIR-76).</summary>
public sealed record PilotToolInfoDto(string Name, string Label, string Description, string Kind);

public sealed record PilotConversationSummaryDto(Guid Id, string Title, DateTime CreatedAtUtc, DateTime UpdatedAtUtc, int Messages);

/// <summary>A chat with its entries and the actions Pilot prepared in it (each shown under the tool call that prepared it).</summary>
public sealed record PilotConversationDto(Guid Id, string Title, DateTime CreatedAtUtc, DateTime UpdatedAtUtc, IReadOnlyList<PilotMessageDto> Messages,
    IReadOnlyList<PilotActionDto> Actions);

public sealed record PilotToolCallDto(string Id, string Name, string Label, string Arguments);

/// <summary>
/// One entry of a conversation. <paramref name="Role"/>: "user", "assistant" (model text and the tool calls it made), "event" (a note
/// by Matrix: the owner confirmed or declined an action, AMIR-76) or "tool"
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

/// <summary>One fact of a prepared action, written by Matrix from stored data ("Portfolio", "Adil Demo Portfolio").</summary>
public sealed record PilotActionFactDto(string Label, string Value);

/// <summary>One order of a trade action: estimated at the proposal's prices; values in the portfolio currency.</summary>
public sealed record PilotOrderDto(string Action, string Symbol, string? Company, decimal Quantity, decimal? Price, string PriceCurrency,
    DateOnly? PriceDate, decimal EstimatedValue, decimal EstimatedCost, string ValueCurrency);

public sealed record PilotActionDetailsDto(IReadOnlyList<PilotActionFactDto> Facts, IReadOnlyList<PilotOrderDto> Orders, string? Note);

/// <summary>
/// An action Pilot prepared (AMIR-76). <paramref name="Status"/>: Pending (waits for the owner), Running, Done, Declined, Failed or
/// Expired. <paramref name="ConfirmLabel"/> names what the confirm button does ("Execute simulated trades").
/// </summary>
public sealed record PilotActionDto(
    Guid Id,
    string ToolCallId,
    string Kind,
    string Title,
    PilotActionDetailsDto Details,
    string ConfirmLabel,
    string Status,
    string? ResultText,
    string? OpenInApp,
    string? Error,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc,
    DateTime? DecidedAtUtc);
