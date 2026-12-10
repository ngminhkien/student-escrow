using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Ai;
using StudentEscrow.Infrastructure.Ai;

namespace StudentEscrow.API.Controllers;

// GĐ 13. Suggestions only; nothing here changes an order, money or a ruling.
[Route("api/ai")]
[EnableRateLimiting("ai")]
public sealed class AiController(AiService ai) : AuthenticatedController
{
    [HttpGet("status")]
    public ActionResult<AiStatusResponse> Status() => Ok(ai.Status());

    [HttpPost("criteria")]
    public async Task<ActionResult<CriteriaSuggestion>> Criteria(SuggestCriteriaRequest request, CancellationToken ct) =>
        Ok(await ai.SuggestCriteriaAsync(CurrentUserId, request, ct));

    [HttpPost("orders/{id:guid}/dispute-summary")]
    public async Task<ActionResult<DisputeSummary>> DisputeSummary(Guid id, [FromQuery] bool refresh, CancellationToken ct) =>
        Ok(await ai.DisputeSummaryAsync(CurrentUserId, id, refresh, ct));

    [HttpPost("moderation/jobs")]
    public async Task<ActionResult<ModerationResult>> Moderate(CancellationToken ct) => Ok(await ai.ModerateJobsAsync(CurrentUserId, ct));

    [HttpPost("moderation/jobs/{id:guid}/hide")]
    public async Task<IActionResult> Hide(Guid id, CancellationToken ct)
    {
        await ai.HideJobAsync(CurrentUserId, id, ct);
        return NoContent();
    }
}
