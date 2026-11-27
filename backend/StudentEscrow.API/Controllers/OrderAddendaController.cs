using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Infrastructure.Orders;

namespace StudentEscrow.API.Controllers;

[Route("api/orders")]
[EnableRateLimiting("orders")]
public sealed class OrderAddendaController(AddendumService addenda) : AuthenticatedController
{
    [HttpPost("{id:guid}/addenda")]
    public async Task<ActionResult<AddendumView>> Propose(Guid id, ProposeAddendumRequest request, CancellationToken ct) =>
        Ok(await addenda.ProposeAsync(CurrentUserId, id, request, ct));

    [HttpPost("{id:guid}/addenda/{addendumId:guid}/decision")]
    public async Task<ActionResult<AddendumView>> Decide(Guid id, Guid addendumId, DecideAddendumRequest request, CancellationToken ct) =>
        Ok(await addenda.DecideAsync(CurrentUserId, id, addendumId, request, ct));
}
