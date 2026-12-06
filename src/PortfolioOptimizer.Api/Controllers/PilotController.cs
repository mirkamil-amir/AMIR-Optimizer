using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PortfolioOptimizer.Api.Security;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.Pilot;

namespace PortfolioOptimizer.Api.Controllers;

/// <summary>
/// Matrix Pilot, the chat copilot (D-88). Administrators only for now (owner, 2026-12-06). Conversations are private to
/// their owner; another user's conversation id answers 404. Pilot reads, runs unsaved drafts and prepares actions; an action
/// runs only when the owner confirms it here (AMIR-76) – the model has no way to call these endpoints.
/// </summary>
[ApiController]
[Route("api/v1/pilot")]
[Authorize(Policy = Policies.Administrator)]
public sealed class PilotController(PilotChatService pilot) : ControllerBase
{
    /// <summary>Whether Pilot can answer, the model, and the tools it may use.</summary>
    [HttpGet("status")]
    public PilotStatusDto Status() => pilot.Status();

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
