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

/// <summary>Event: a note written by Matrix, not the model – the owner confirmed or declined an action, and what came of it (AMIR-76).</summary>
public enum PilotMessageRole { User, Assistant, Tool, Event }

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

public enum PilotActionKind { SaveOptimization, CreatePortfolio, CompareOptimizations, CreateTradeProposal, ExecuteTrades, DownloadPrices }

/// <summary>Superseded: a newer card for the same thing replaced it before the owner decided (AMIR-78); nothing ran.</summary>
public enum PilotActionStatus { Pending, Running, Done, Declined, Failed, Expired, Superseded }

/// <summary>
/// Something Matrix Pilot prepared that changes data (AMIR-76): save an optimization, create a portfolio, start a comparison,
/// create a trade proposal or execute simulated trades. The model only prepares it; nothing happens until the owner confirms
/// it in the chat with a request of their own, and then it runs once, through the same service as the app's own button.
/// <see cref="Title"/> and <see cref="DetailsJson"/> are written by Matrix from the stored data, never by the model.
/// </summary>
public class PilotAction
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Guid ConversationId { get; set; }
    /// <summary>The tool call that prepared it (the chat shows the action under that call).</summary>
    public string ToolCallId { get; set; } = "";
    public PilotActionKind Kind { get; set; }
    public string Title { get; set; } = "";
    /// <summary>What will happen, for the confirmation card: facts and, for trades, every order.</summary>
    public string DetailsJson { get; set; } = "{}";
    /// <summary>The exact request that runs on confirmation (ids, names, settings).</summary>
    public string PayloadJson { get; set; } = "{}";
    public PilotActionStatus Status { get; set; }
    /// <summary>Done: what was created (ids, a link into the app). Failed: why.</summary>
    public string? ResultJson { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
}

/// <summary>
/// One user's Matrix Pilot use on one UTC day (AMIR-77): messages sent and the model's tokens. Kept apart from the chats, so
/// deleting a chat does not reset the daily limit and administrators can see what Pilot costs.
/// </summary>
public class PilotUsage
{
    public Guid OwnerId { get; set; }
    public DateOnly Date { get; set; }
    public int Messages { get; set; }
    public int ModelCalls { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
}
