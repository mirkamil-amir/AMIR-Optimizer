namespace PortfolioOptimizer.Application.Pilot;

/// <summary>Who may use Matrix Pilot (AMIR-77). Administrators until the owner opens it (owner, 2026-12-06).</summary>
public enum PilotAccess { Administrators, ApprovedUsers }

/// <summary>
/// Matrix Pilot's limits, retention and access (section <c>Pilot</c>, AMIR-77). The model settings in the same section are
/// read by the Infrastructure's chat model.
/// </summary>
public sealed class PilotOptions
{
    public const string Section = "Pilot";

    /// <summary>Administrators (default) or every approved user. Checked on the server for every Pilot request.</summary>
    public PilotAccess Access { get; set; } = PilotAccess.Administrators;

    /// <summary>Messages per user and UTC day (0 = no limit).</summary>
    public int DailyMessageLimit { get; set; } = 100;

    /// <summary>Model tokens (input + output) per user and UTC day (0 = no limit). Checked before each message.</summary>
    public long DailyTokenLimit { get; set; } = 2_000_000;

    /// <summary>
    /// Whether the daily limits apply to administrators too. Off by default: administrators have no daily limit (owner,
    /// 2026-12-09); the limits per answer (model calls, tool calls, time) still apply to everyone.
    /// </summary>
    public bool LimitAdministrators { get; set; }

    /// <summary>Chats not used for this many days are deleted with their actions (0 = keep forever).</summary>
    public int RetentionDays { get; set; } = 180;

    /// <summary>
    /// The model's price per million input and output tokens, for a cost estimate (both unset = no estimate; Matrix never
    /// guesses a price). Take them from the provider's price list for the configured model.
    /// </summary>
    public decimal? InputPricePerMillionTokens { get; set; }
    public decimal? OutputPricePerMillionTokens { get; set; }
    public string PriceCurrency { get; set; } = "USD";

    public decimal? EstimateCost(long inputTokens, long outputTokens) =>
        InputPricePerMillionTokens is { } i && OutputPricePerMillionTokens is { } o
            ? Math.Round((inputTokens * i + outputTokens * o) / 1_000_000m, 4)
            : null;
}
