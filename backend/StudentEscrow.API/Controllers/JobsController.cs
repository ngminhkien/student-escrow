using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Jobs;
using StudentEscrow.Infrastructure.Jobs;

namespace StudentEscrow.API.Controllers;

// The marketplace (plan 4.2): requests, offers, and picking one, which drafts the order.
[Route("api/jobs")]
[EnableRateLimiting("orders")]
public sealed class JobsController(JobService jobs, JobSettings settings) : AuthenticatedController
{
    // Lets the form offer minute durations only where the server accepts them.
    [HttpGet("settings")]
    public ActionResult<JobSettingsResponse> Settings() => Ok(new JobSettingsResponse(settings.AllowMinutes, settings.OpenMinutes));

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<JobResponse>>> Search([FromQuery] string? q, [FromQuery] string? productType,
        [FromQuery] long? maxBudgetVnd, [FromQuery] int skip, CancellationToken ct) =>
        Ok(await jobs.SearchAsync(CurrentUserId, new JobQuery(q, productType, maxBudgetVnd, skip), ct));

    [HttpGet("mine")]
    public async Task<ActionResult<IReadOnlyList<JobResponse>>> Mine([FromQuery] int skip, CancellationToken ct) =>
        Ok(await jobs.MineAsync(CurrentUserId, skip, ct));

    [HttpGet("offers")]
    public async Task<ActionResult<IReadOnlyList<OfferResponse>>> MyOffers([FromQuery] int skip, CancellationToken ct) =>
        Ok(await jobs.MyOffersAsync(CurrentUserId, skip, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<JobResponse>> Get(Guid id, CancellationToken ct) => Ok(await jobs.GetAsync(CurrentUserId, id, ct));

    [HttpGet("{id:guid}/offers/{offerId:guid}/seller")]
    public async Task<ActionResult<SellerProfileResponse>> SellerProfile(Guid id, Guid offerId, CancellationToken ct) =>
        Ok(await jobs.SellerProfileAsync(CurrentUserId, id, offerId, ct));

    [HttpPost]
    public async Task<ActionResult<JobResponse>> Create(CreateJobRequest request, CancellationToken ct)
    {
        var result = await jobs.CreateAsync(CurrentUserId, request, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }

    [HttpPost("{id:guid}/close")]
    public async Task<ActionResult<JobResponse>> Close(Guid id, CancellationToken ct) => Ok(await jobs.CloseAsync(CurrentUserId, id, ct));

    [HttpPut("{id:guid}/offer")]
    public async Task<ActionResult<JobResponse>> Offer(Guid id, SubmitOfferRequest request, CancellationToken ct) =>
        Ok(await jobs.SubmitOfferAsync(CurrentUserId, id, request, ct));

    [HttpPost("{id:guid}/offer/withdraw")]
    public async Task<ActionResult<JobResponse>> Withdraw(Guid id, CancellationToken ct) =>
        Ok(await jobs.WithdrawOfferAsync(CurrentUserId, id, ct));

    [HttpPost("{id:guid}/offers/{offerId:guid}/accept")]
    public async Task<ActionResult<JobResponse>> Accept(Guid id, Guid offerId, AcceptOfferRequest request, CancellationToken ct) =>
        Ok(await jobs.AcceptOfferAsync(CurrentUserId, id, offerId, request, ct));
}
