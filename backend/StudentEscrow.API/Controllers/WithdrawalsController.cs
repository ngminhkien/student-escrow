using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Infrastructure.Payments;

namespace StudentEscrow.API.Controllers;

[Route("api/wallets/withdrawals")]
[EnableRateLimiting("wallet-kyc")]
public sealed class WithdrawalsController(WithdrawalService withdrawals) : AuthenticatedController
{
    [HttpPost]
    public async Task<ActionResult<WithdrawalResponse>> Create(CreateWithdrawalRequest request, CancellationToken ct) =>
        Ok(await withdrawals.CreateAsync(CurrentUserId, request, ct));

    [EnableRateLimiting("orders")]
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<WithdrawalResponse>>> List(CancellationToken ct) =>
        Ok(await withdrawals.ListAsync(CurrentUserId, ct));

    // MetaMask: the sell order is on chain, so the Accountant accepts it and the user can lock the ETH.
    [HttpPost("{id:guid}/accept")]
    public async Task<ActionResult<WithdrawalResponse>> Accept(Guid id, CancellationToken ct) =>
        Ok(await withdrawals.AcceptAsync(CurrentUserId, id, ct));

    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<WithdrawalResponse>> Cancel(Guid id, CancellationToken ct) =>
        Ok(await withdrawals.CancelAsync(CurrentUserId, id, ct));
}
