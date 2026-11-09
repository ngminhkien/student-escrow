using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Infrastructure.Payments;

namespace StudentEscrow.API.Controllers;

// The Accountant pays withdrawals and settles unmatched transfers. The Admin may read every queue here but change none of them.
[Route("api/accounting")]
[EnableRateLimiting("orders")]
public sealed class AccountingController(AccountingAccess access, WithdrawalService withdrawals, SepayService sepay, ReconciliationService reconciliation)
    : AuthenticatedController
{
    [HttpGet("role")]
    public async Task<ActionResult<AccountingRoleResponse>> Role(CancellationToken ct) => Ok(await access.RoleAsync(CurrentUserId, ct));

    [HttpGet("withdrawals")]
    public async Task<ActionResult<IReadOnlyList<WithdrawalResponse>>> Withdrawals([FromQuery] string? status, CancellationToken ct) =>
        Ok(await withdrawals.ListForStaffAsync(CurrentUserId, status, ct));

    [HttpPost("withdrawals/{id:guid}/pay")]
    public async Task<ActionResult<WithdrawalResponse>> Pay(Guid id, PayWithdrawalRequest request, CancellationToken ct) =>
        Ok(await withdrawals.PayAsync(CurrentUserId, id, request, ct));

    [HttpPost("withdrawals/{id:guid}/reject")]
    public async Task<ActionResult<WithdrawalResponse>> Reject(Guid id, RejectWithdrawalRequest request, CancellationToken ct) =>
        Ok(await withdrawals.RejectAsync(CurrentUserId, id, request, ct));

    [HttpGet("bank-transactions")]
    public async Task<ActionResult<IReadOnlyList<BankTransactionResponse>>> BankTransactions([FromQuery] string? status, CancellationToken ct)
    {
        await access.RequireStaffAsync(CurrentUserId, ct);
        return Ok(await sepay.ListAsync(status, ct));
    }

    [HttpPost("bank-transactions/{id:guid}/resolve")]
    public async Task<ActionResult<BankTransactionResponse>> Resolve(Guid id, ResolveBankTransactionRequest request, CancellationToken ct)
    {
        await access.RequireAccountantAsync(CurrentUserId, ct);
        return Ok(await sepay.ResolveAsync(CurrentUserId, id, request, ct));
    }

    [HttpGet("reconciliation")]
    public async Task<ActionResult<ReconciliationResponse>> Reconciliation(CancellationToken ct) =>
        Ok(await reconciliation.RunAsync(CurrentUserId, ct));
}
