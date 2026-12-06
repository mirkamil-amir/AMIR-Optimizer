namespace PortfolioOptimizer.Domain;

/// <summary>
/// A chat between one user and Matrix Pilot, the copilot of the app (D-88). Private to its owner; deleting the account
/// deletes it. Pilot works through tools that call the platform's own owner-scoped services; nothing here holds figures of
/// its own.
/// </summary>
public class PilotConversation
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    /// <summary>The start of the first message (shortened); the owner sees it in the list of conversations.</summary>
    public string Title { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public List<PilotMessage> Messages { get; set; } = [];
}

public enum PilotMessageRole { User, Assistant, Tool }

/// <summary>
/// One entry of a conversation, in order (<see cref="Sequence"/>): the user's text, the model's text and the tool calls it
/// asked for, or the result of one tool call. Stored as sent and received – no hidden reasoning is requested or kept.
/// </summary>
public class PilotMessage
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public int Sequence { get; set; }
    public PilotMessageRole Role { get; set; }
    /// <summary>User or model text; for a tool entry the result as JSON (what the model was given).</summary>
    public string? Content { get; set; }
    /// <summary>Assistant entries: the tool calls the model asked for, as JSON (<c>[{id, name, arguments}]</c>).</summary>
    public string? ToolCallsJson { get; set; }
    /// <summary>Tool entries: the call this result answers and the tool's name.</summary>
    public string? ToolCallId { get; set; }
    public string? ToolName { get; set; }
    /// <summary>
    /// A tool entry whose call failed (its content says why), or an assistant entry written by Matrix – not the model – because
    /// the model could not answer. Failed assistant entries are never sent back to the model.
    /// </summary>
    public bool Failed { get; set; }
    /// <summary>Assistant entries: provider, model and usage of the call.</summary>
    public string? Model { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
