using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.Pilot;

/// <summary>What a clean-up did.</summary>
public sealed record PilotCleanUp(int ChatsDeleted, int ActionsExpired, int UsageDaysDeleted);

/// <summary>
/// Matrix Pilot's housekeeping (AMIR-77), across all users and run by Matrix itself (never by the model): chats unused for
/// <see cref="PilotOptions.RetentionDays"/> are deleted with their entries and actions; pending actions past their expiry are
/// marked expired; daily usage is kept for about 13 months. At start-up, actions a restart interrupted while running are marked
/// failed with a note in their chat – they are never run again automatically.
/// </summary>
public sealed class PilotMaintenance(IApplicationDbContext db, IOptionsMonitor<PilotOptions> options, TimeProvider clock, ILogger<PilotMaintenance> logger)
{
    public static readonly TimeSpan UsageKept = TimeSpan.FromDays(400);

    public async Task<PilotCleanUp> CleanUpAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expired = await db.PilotActions.Where(a => a.Status == PilotActionStatus.Pending && a.ExpiresAtUtc <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, PilotActionStatus.Expired), ct);
        var chats = 0;
        if (options.CurrentValue.RetentionDays > 0)
        {
            var cutoff = now.AddDays(-options.CurrentValue.RetentionDays);
            // Not while an action of the chat is running; entries and actions go with the chat (cascade).
            chats = await db.PilotConversations
                .Where(c => c.UpdatedAtUtc < cutoff && !db.PilotActions.Any(a => a.ConversationId == c.Id && a.Status == PilotActionStatus.Running))
                .ExecuteDeleteAsync(ct);
        }
        var oldest = DateOnly.FromDateTime(now - UsageKept);
        var usage = await db.PilotUsage.Where(u => u.Date < oldest).ExecuteDeleteAsync(ct);
        if (chats + expired + usage > 0)
            logger.LogInformation("Matrix Pilot clean-up: {Chats} chat(s) deleted, {Actions} action(s) expired, {Usage} usage day(s) deleted", chats, expired, usage);
        return new PilotCleanUp(chats, expired, usage);
    }

    /// <summary>At start-up: actions still "running" were interrupted by the restart. Marks them failed and says so in their chat.</summary>
    public async Task<int> RecoverInterruptedAsync(CancellationToken ct)
    {
        var interrupted = await db.PilotActions.Where(a => a.Status == PilotActionStatus.Running).ToListAsync(ct);
        foreach (var a in interrupted)
        {
            a.Status = PilotActionStatus.Failed;
            a.Error = "Matrix restarted while this action was running; it was not run again. Check the app before asking Pilot to prepare it again.";
            var last = await db.PilotMessages.Where(m => m.ConversationId == a.ConversationId).MaxAsync(m => (int?)m.Sequence, ct) ?? -1;
            db.PilotMessages.Add(new PilotMessage
            {
                Id = Guid.NewGuid(), ConversationId = a.ConversationId, Sequence = last + 1, Role = PilotMessageRole.Event,
                Content = $"Matrix: “{a.Title}” was interrupted by a restart and did not finish; it was not run again. Check the app for what changed.",
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            });
            await db.SaveChangesAsync(ct);
        }
        if (interrupted.Count > 0) logger.LogWarning("Matrix Pilot: {Count} action(s) interrupted by a restart were marked failed", interrupted.Count);
        return interrupted.Count;
    }
}
