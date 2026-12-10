using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Infrastructure.Orders;

namespace StudentEscrow.API.Controllers;

// GĐ 11: amendments, previews, the warranty start and the combined contract.
[Route("api/orders")]
[EnableRateLimiting("orders")]
public sealed class OrderContractController(ContractService contracts) : AuthenticatedController
{
    [HttpGet("{id:guid}/contract")]
    public async Task<ActionResult<ContractView>> Contract(Guid id, CancellationToken ct) => Ok(await contracts.ContractAsync(CurrentUserId, id, ct));

    [HttpPost("{id:guid}/amendments")]
    public async Task<ActionResult<AmendmentView>> Propose(Guid id, ProposeAmendmentRequest request, CancellationToken ct) =>
        Ok(await contracts.ProposeAmendmentAsync(CurrentUserId, id, request, ct));

    [HttpPost("{id:guid}/amendments/{amendmentId:guid}/decision")]
    public async Task<ActionResult<AmendmentView>> Decide(Guid id, Guid amendmentId, DecideAmendmentRequest request, CancellationToken ct) =>
        Ok(await contracts.DecideAmendmentAsync(CurrentUserId, id, amendmentId, request, ct));

    [HttpPost("{id:guid}/previews")]
    public async Task<ActionResult<PreviewView>> Preview(Guid id, SubmitPreviewRequest request, CancellationToken ct) =>
        Ok(await contracts.SubmitPreviewAsync(CurrentUserId, id, request, ct));

    [HttpPost("{id:guid}/previews/{previewId:guid}/decision")]
    public async Task<ActionResult<PreviewView>> DecidePreview(Guid id, Guid previewId, DecidePreviewRequest request, CancellationToken ct) =>
        Ok(await contracts.DecidePreviewAsync(CurrentUserId, id, previewId, request, ct));

    [HttpPost("{id:guid}/warranty/start")]
    public async Task<ActionResult<FileSummary>> StartWarranty(Guid id, CancellationToken ct) => Ok(await contracts.StartWarrantyAsync(CurrentUserId, id, ct));
}
