using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Ledger;
using StudentEscrow.Infrastructure.Ledger;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Payments;

// Custodial balances out to a bank account. The ledger is debited when the request is made and credited back only if it is
// rejected or cancelled, so every state change and its ledger entry commit together. No ETH moves: the custodial wallet keeps
// its ETH, and FundAsync only ever tops a wallet up, so a surplus left behind by a withdrawal is harmless.
// MetaMask wallets withdraw through the same rows and queue, with the chain steps in WalletWithdrawalFlow (null in ledger-only tests).
public sealed class WithdrawalService(StudentEscrowDbContext db, LedgerService ledger, AccountingAccess access, TimeProvider clock,
    WalletWithdrawalFlow? wallets = null)
{
    private const int HistorySize = 20;

    public async Task<WithdrawalResponse> CreateAsync(Guid userId, CreateWithdrawalRequest request, CancellationToken ct)
    {
        if (request.Reference == Guid.Empty) throw new ApplicationError("VALIDATION_ERROR", "Thiếu mã tham chiếu của yêu cầu rút.", 400);
        if (request.AmountVnd is < WithdrawalLimits.MinVnd or > WithdrawalLimits.MaxVnd)
            throw new ApplicationError("WITHDRAWAL_AMOUNT_OUT_OF_RANGE",
                $"Số tiền rút phải từ {ExchangeRate.DisplayVnd(ExchangeRate.VndToWei(WithdrawalLimits.MinVnd))} đến {ExchangeRate.DisplayVnd(ExchangeRate.VndToWei(WithdrawalLimits.MaxVnd))}.", 400);
        var bankName = request.BankName.Trim();
        var accountName = request.AccountName.Trim().ToUpperInvariant();
        var accountNumber = request.AccountNumber.Trim();
        if (bankName.Length < 2 || accountName.Length < 2)
            throw new ApplicationError("VALIDATION_ERROR", "Nhập tên ngân hàng và tên chủ tài khoản.", 400);
        if (await access.IsAccountantAsync(userId, ct))
            throw new ApplicationError("ACCOUNTANT_CANNOT_WITHDRAW", "Tài khoản Kế toán giữ tiền của nền tảng nên không rút về ngân hàng.", 403);
        var link = await db.WalletLinks.AsNoTracking().SingleOrDefaultAsync(item => item.UserId == userId, ct);
        if (link is null || (!link.IsCustodial && wallets is null))
            throw new ApplicationError("CUSTODIAL_WALLET_REQUIRED", "Chỉ tài khoản ví lưu ký có số dư để rút. Ví MetaMask rút bằng cách bán ETH.", 409);
        if (!link.IsCustodial) WalletWithdrawalFlow.Check(request);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "withdrawal-user:" + userId, ct);
        var existing = await db.WithdrawalRequests.AsNoTracking().SingleOrDefaultAsync(item => item.UserId == userId && item.Reference == request.Reference, ct);
        if (existing is not null)
        {
            if (existing.AmountVnd != request.AmountVnd || existing.AccountNumber != accountNumber)
                throw new ApplicationError("WITHDRAWAL_REFERENCE_REUSED", "Mã tham chiếu này đã dùng cho một yêu cầu khác.", 409);
            return await DecorateAsync(existing);
        }
        if (await db.WithdrawalRequests.CountAsync(item => item.UserId == userId && item.Status == WithdrawalStatus.Pending, ct) >= WithdrawalLimits.MaxOpenRequests)
            throw new ApplicationError("TOO_MANY_OPEN_WITHDRAWALS", "Bạn đang có quá nhiều yêu cầu rút chờ xử lý.", 409);
        if (!link.IsCustodial)
        {
            var sale = await wallets!.CreateAsync(userId, request, bankName, accountNumber, accountName, ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return await DecorateAsync(sale);
        }
        var withdrawal = new WithdrawalRequest(Guid.NewGuid(), userId, request.AmountVnd, request.Reference, bankName, accountNumber, accountName, clock.GetUtcNow());
        db.Add(withdrawal);
        await db.SaveChangesAsync(ct);
        // The ledger takes its own per-user lock and checks the balance under it, so concurrent requests and escrow holds cannot overdraw.
        await ledger.PostAsync(new LedgerPosting(userId, LedgerEntryType.Withdrawal, -ExchangeRate.VndToWei(request.AmountVnd),
            Key(withdrawal.Id), Note: $"Rút về {bankName} {Mask(accountNumber)}"), ct);
        await transaction.CommitAsync(ct);
        return ToResponse(withdrawal);
    }

    public async Task<IReadOnlyList<WithdrawalResponse>> ListAsync(Guid userId, CancellationToken ct)
    {
        if (wallets is not null) await wallets.SettleAsync(userId, ct);
        var rows = await db.WithdrawalRequests.AsNoTracking().Where(item => item.UserId == userId)
            .OrderByDescending(item => item.CreatedAt).Take(HistorySize).ToListAsync(ct);
        var states = await StatesAsync(rows, ct);
        return rows.ConvertAll(item => ToResponse(item, states: states));
    }

    public Task<WithdrawalResponse> CancelAsync(Guid userId, Guid id, CancellationToken ct) =>
        FinishAsync(id, item => item.UserId == userId, WithdrawalStatus.Cancelled, null, null, null, ct,
            item => wallets!.CheckCancelAsync(userId, item, ct));

    // MetaMask only: the user's createOrder is on chain, so the Accountant accepts it and the user can lock the ETH.
    public async Task<WithdrawalResponse> AcceptAsync(Guid userId, Guid id, CancellationToken ct)
    {
        if (wallets is null) throw new ApplicationError("WITHDRAWAL_NOT_FOUND", "Không tìm thấy yêu cầu rút.", 404);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "withdrawal:" + id, ct);
        var withdrawal = await db.WithdrawalRequests.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId && item.DraftId != null, ct)
            ?? throw new ApplicationError("WITHDRAWAL_NOT_FOUND", "Không tìm thấy yêu cầu rút.", 404);
        if (withdrawal.Status != WithdrawalStatus.Pending)
            throw new ApplicationError("WITHDRAWAL_ALREADY_FINAL", "Yêu cầu rút này đã được xử lý.", 409);
        await wallets.AcceptAsync(withdrawal, ct);
        await transaction.CommitAsync(ct);
        return await DecorateAsync(withdrawal);
    }

    public async Task<IReadOnlyList<WithdrawalResponse>> ListForStaffAsync(Guid staffId, string? status, CancellationToken ct)
    {
        await access.RequireStaffAsync(staffId, ct);
        if (wallets is not null) await wallets.SettleAsync(null, ct);
        var query = db.WithdrawalRequests.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(item => item.Status == status);
        var rows = await (from item in query
                          join user in db.Users.AsNoTracking() on item.UserId equals user.Id
                          orderby item.Status == WithdrawalStatus.Pending descending, item.CreatedAt
                          select new { item, user.Email, user.FullName }).Take(200).ToListAsync(ct);
        var states = await StatesAsync(rows.Select(row => row.item), ct);
        return rows.ConvertAll(row => ToResponse(row.item, row.Email, row.FullName, states));
    }

    public async Task<WithdrawalResponse> PayAsync(Guid accountantId, Guid id, PayWithdrawalRequest request, CancellationToken ct)
    {
        await access.RequireAccountantAsync(accountantId, ct);
        var reference = request.BankReference.Trim();
        return await FinishAsync(id, _ => true, WithdrawalStatus.Paid, accountantId, reference, null, ct,
            item => wallets!.PayAsync(accountantId, item, reference, ct));
    }

    public async Task<WithdrawalResponse> RejectAsync(Guid accountantId, Guid id, RejectWithdrawalRequest request, CancellationToken ct)
    {
        await access.RequireAccountantAsync(accountantId, ct);
        var reason = request.Reason.Trim();
        if (reason.Length == 0) throw new ApplicationError("VALIDATION_ERROR", "Nhập lý do từ chối.", 400);
        return await FinishAsync(id, _ => true, WithdrawalStatus.Rejected, accountantId, null, reason, ct,
            item => wallets!.RejectAsync(accountantId, item, ct));
    }

    // Pay, reject and cancel race each other; the row lock lets exactly one of them leave Pending.
    // onChain runs for a MetaMask withdrawal under the same lock, before the row changes: if the chain step fails, the row stays Pending.
    private async Task<WithdrawalResponse> FinishAsync(Guid id, Func<WithdrawalRequest, bool> allowed, string status, Guid? actor,
        string? bankReference, string? reason, CancellationToken ct, Func<WithdrawalRequest, Task>? onChain = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "withdrawal:" + id, ct);
        var withdrawal = await db.WithdrawalRequests.SingleOrDefaultAsync(item => item.Id == id, ct);
        if (withdrawal is null || !allowed(withdrawal))
            throw new ApplicationError("WITHDRAWAL_NOT_FOUND", "Không tìm thấy yêu cầu rút.", 404);
        if (withdrawal.Status == status && status == WithdrawalStatus.Cancelled) return ToResponse(withdrawal);
        if (withdrawal.Status != WithdrawalStatus.Pending)
            throw new ApplicationError("WITHDRAWAL_ALREADY_FINAL", "Yêu cầu rút này đã được xử lý.", 409);
        if (withdrawal.DraftId is not null)
        {
            if (wallets is null || onChain is null) throw new ApplicationError("WITHDRAWAL_NOT_FOUND", "Không tìm thấy yêu cầu rút.", 404);
            await onChain(withdrawal);
        }
        withdrawal.Finish(status, actor, bankReference, reason, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        if (status != WithdrawalStatus.Paid && withdrawal.DraftId is null)
            await ledger.PostAsync(new LedgerPosting(withdrawal.UserId, LedgerEntryType.WithdrawalReturn, ExchangeRate.VndToWei(withdrawal.AmountVnd),
                Key(withdrawal.Id) + ":return", ActorUserId: actor,
                Note: status == WithdrawalStatus.Rejected ? "Hoàn tiền: yêu cầu rút bị từ chối" : "Hoàn tiền: đã hủy yêu cầu rút"), ct);
        await transaction.CommitAsync(ct);
        return await DecorateAsync(withdrawal);
    }

    private async Task<Dictionary<Guid, WalletOrderState>> StatesAsync(IEnumerable<WithdrawalRequest> rows, CancellationToken ct) =>
        wallets is null ? [] : await wallets.StatesAsync(rows.Where(item => item.DraftId is not null).Select(item => item.DraftId!.Value), ct);

    private async Task<WithdrawalResponse> DecorateAsync(WithdrawalRequest item) =>
        ToResponse(item, states: await StatesAsync([item], CancellationToken.None));

    private static string Key(Guid id) => $"withdrawal:{id:N}";
    private static string Mask(string accountNumber) => accountNumber.Length <= 4 ? accountNumber : "…" + accountNumber[^4..];

    private static WithdrawalResponse ToResponse(WithdrawalRequest item, string? email = null, string? fullName = null,
        Dictionary<Guid, WalletOrderState>? states = null)
    {
        var chain = item.DraftId is { } draft && states is not null && states.TryGetValue(draft, out var state) ? state : null;
        return new(item.Id, item.AmountVnd, ExchangeRate.Format(ExchangeRate.VndToWei(item.AmountVnd)), item.Status, item.BankName, item.AccountNumber,
            item.AccountName, item.CreatedAt, item.ProcessedAt, item.BankReference, item.Reason, email, fullName,
            item.DraftId, chain?.State, chain?.DeliveryDeadline, chain?.ReviewDeadline);
    }
}
