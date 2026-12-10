using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Application.Risk;
using StudentEscrow.Application.Common;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Payments;
using StudentEscrow.Infrastructure.Risk;

namespace StudentEscrow.API.Controllers;

[Route("api/orders")]
[EnableRateLimiting("orders")]
public sealed class OrdersController(IOrderService orders, CustodialChainService custody, RiskService risk, AccountingAccess accounting) : AuthenticatedController
{
    [HttpPost]
    public async Task<IActionResult> Create(CreateDraftRequest request, CancellationToken ct)
    {
        // The Accountant holds platform money, so it only ever appears in withdrawal orders, never in ordinary ones.
        if (accounting.IsAccountantEmail(request.SellerEmail) || await accounting.IsAccountantAsync(CurrentUserId, ct))
            throw new ApplicationError("ACCOUNTANT_NOT_ALLOWED", "Tài khoản Kế toán không tham gia đơn hàng thông thường.", 403);
        var result = await orders.CreateAsync(CurrentUserId, request, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Draft.Id }, result);
    }
    [HttpGet("terms")]
    public ActionResult<StandardTermsResponse> Terms([FromQuery] string? version)
    {
        var document = version is null ? StandardTerms.Current : StandardTerms.Find(version);
        if (document is null) return NotFound();
        return Ok(new StandardTermsResponse(document.Version, document.Title, document.Text, document.Hash));
    }
    [HttpGet("arbiters")]
    public async Task<ActionResult<IReadOnlyList<ArbiterResponse>>> Arbiters(CancellationToken ct) => Ok(await orders.ArbitersAsync(ct));
    // POST keeps the email out of URLs and access logs. Exact match only, behind login and the rate limit.
    [HttpPost("party-lookup")]
    public async Task<ActionResult<PartyLookupResponse>> FindParty(PartyLookupRequest request, CancellationToken ct) =>
        Ok(await orders.FindPartyAsync(CurrentUserId, request.Email, ct));
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int skip, CancellationToken ct) => Ok(await orders.ListAsync(CurrentUserId, skip, ct));
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await orders.GetAsync(CurrentUserId, id, ct));
    [HttpGet("{id:guid}/risk")]
    public async Task<ActionResult<RiskResponse>> Risk(Guid id, CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await risk.AssessAsync(id, ct));
    }
    // GĐ 9: levels for the Admin's order list, up to 100 orders per call.
    [HttpPost("risk")]
    public async Task<ActionResult<IReadOnlyDictionary<Guid, RiskResponse>>> RiskMany([FromBody] Guid[] ids, CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        if (ids is null || ids.Length > RiskService.MaxBatch) throw new StudentEscrow.Application.Common.ApplicationError("INVALID_REQUEST", "Tối đa 100 đơn mỗi lần.", 400);
        return Ok(await risk.AssessManyAsync(ids, ct));
    }
    [HttpGet("{id:guid}/events")]
    public async Task<IActionResult> Events(Guid id, [FromQuery] int skip, CancellationToken ct) =>
        Ok(await orders.HistoryAsync(CurrentUserId, id, skip, ct));
    [HttpPost("{id:guid}/actions")]
    public async Task<ActionResult<ChainActionResponse>> Action(Guid id, OrderActionRequest request, CancellationToken ct) =>
        Ok(await custody.ExecuteAsync(CurrentUserId, id, request, ct));
    [HttpPost("{id:guid}/files")]
    [RequestSizeLimit(51_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 51_000_000)]
    public async Task<IActionResult> Upload(Guid id, [FromForm] UploadOrderFile request, CancellationToken ct)
    {
        await using var stream = request.File.OpenReadStream();
        return Ok(await orders.UploadAsync(CurrentUserId, id, request.Kind, request.File.FileName, stream, ct));
    }
    [HttpGet("{id:guid}/files/{fileId:guid}")]
    public async Task<IActionResult> Download(Guid id, Guid fileId, CancellationToken ct)
    {
        var file = await orders.DownloadAsync(CurrentUserId, id, fileId, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "no-store";
        return File(file.Content, "application/octet-stream", file.FileName);
    }
}

public sealed class UploadOrderFile
{
    [System.ComponentModel.DataAnnotations.Required] public string Kind { get; init; } = "";
    [System.ComponentModel.DataAnnotations.Required] public IFormFile File { get; init; } = null!;
}
