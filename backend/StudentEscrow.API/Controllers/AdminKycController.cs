using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Kyc;
using StudentEscrow.Infrastructure.Kyc;
using StudentEscrow.Infrastructure.Orders;

namespace StudentEscrow.API.Controllers;

// eKYC review queue. Every call checks the Admin role on chain first.
[Route("api/admin/kyc")]
[EnableRateLimiting("orders")]
public sealed class AdminKycController(CustodialChainService custody, EkycService ekyc) : AuthenticatedController
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<KycAdminRow>>> Queue([FromQuery] string? status, CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await ekyc.QueueAsync(status, ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<KycAdminDetail>> Detail(Guid id, CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await ekyc.DetailAsync(id, ct));
    }

    [HttpGet("{id:guid}/images/{name}")]
    public async Task<IActionResult> Image(Guid id, string name, CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        var image = await ekyc.ImageAsync(id, name, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "no-store";
        return File(image, "image/jpeg");
    }

    [HttpPost("{id:guid}/decision")]
    public async Task<ActionResult<KycAdminDetail>> Decide(Guid id, KycDecisionRequest request, CancellationToken ct)
    {
        var admin = await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await ekyc.DecideAsync(admin.UserId, id, request, ct));
    }
}
