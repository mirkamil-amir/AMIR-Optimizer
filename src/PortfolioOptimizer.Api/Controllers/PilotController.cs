using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PortfolioOptimizer.Api.Security;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.Pilot;

namespace PortfolioOptimizer.Api.Controllers;

/// <summary>
/// Matrix Pilot, the chat copilot (D-88). Administrators, or every approved user when `Pilot:Access` is ApprovedUsers (AMIR-77;
/// administrators until the owner opens it, 2026-12-06). Conversations are private to
/// their owner; another user's conversation id answers 404. Pilot reads, runs unsaved drafts and prepares actions; an action
/// runs only when the owner confirms it here (AMIR-76) – the model has no way to call these endpoints.
/// </summary>
[ApiController]
[Route("api/v1/pilot")]
[Authorize(Policy = Policies.PilotUser)]
public sealed class PilotController(PilotChatService pilot) : ControllerBase
{
    /// <summary>Whether Pilot can answer, the model, and the tools it may use.</summary>
    [HttpGet("status")]
    public Task<PilotStatusDto> Status(CancellationToken ct) => pilot.StatusAsync(ct);

    /// <summary>The caller's answer in progress (204 when Pilot is not answering): the panel polls it while it waits.</summary>
    [HttpGet("progress")]
    [ProducesResponseType<PilotProgressDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public IActionResult Progress() => pilot.Progress() is { } p ? Ok(p) : NoContent();

    /// <summary>Stops the caller's answer in progress; the answer request then returns with what was found (204; 404 when none runs).</summary>
    [HttpPost("stop")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult Stop() => pilot.Stop() ? NoContent() : NotFound();

    /// <summary>All users' Pilot use per day, with a cost estimate when prices are configured (administrators).</summary>
    [HttpGet("usage")]
    [Authorize(Policy = Policies.Administrator)]
    public Task<PilotUsageReportDto> Usage([FromQuery] int days, CancellationToken ct) => pilot.UsageReportAsync(days <= 0 ? 30 : days, ct);

    /// <summary>The caller's conversations, most recently used first.</summary>
    [HttpGet("conversations")]
    public Task<IReadOnlyList<PilotConversationSummaryDto>> List(CancellationToken ct) => pilot.ListAsync(ct);

    [HttpGet("conversations/{id:guid}")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<PilotConversationDto> Get(Guid id, CancellationToken ct) => pilot.GetAsync(id, ct);

    /// <summary>Starts a conversation with a first message and returns it with Pilot's answer (409 without a configured model).</summary>
    [HttpPost("conversations")]
    [EnableRateLimiting(RateLimitPolicies.Expensive)]
    [ProducesResponseType<PilotConversationDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PilotConversationDto>> Start(SendPilotMessageRequest request, CancellationToken ct)
    {
        var conversation = await pilot.SendAsync(null, request.Text, ct);
        return Created($"/api/v1/pilot/conversations/{conversation.Id}", conversation);
    }

    /// <summary>Sends a message in a conversation and returns the conversation with Pilot's answer.</summary>
    [HttpPost("conversations/{id:guid}/messages")]
    [EnableRateLimiting(RateLimitPolicies.Expensive)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<PilotConversationDto> Send(Guid id, SendPilotMessageRequest request, CancellationToken ct) => pilot.SendAsync(id, request.Text, ct);

    /// <summary>The owner confirms an action Pilot prepared; it runs once and the conversation is returned with the outcome.</summary>
    [HttpPost("actions/{actionId:guid}/confirm")]
    [EnableRateLimiting(RateLimitPolicies.Expensive)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<PilotConversationDto> Confirm(Guid actionId, CancellationToken ct) => pilot.DecideAsync(actionId, confirm: true, ct);

    /// <summary>The owner declines an action Pilot prepared; nothing runs.</summary>
    [HttpPost("actions/{actionId:guid}/decline")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<PilotConversationDto> Decline(Guid actionId, CancellationToken ct) => pilot.DecideAsync(actionId, confirm: false, ct);

    [HttpDelete("conversations/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await pilot.DeleteAsync(id, ct);
        return NoContent();
    }
}
