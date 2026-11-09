using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Ledger;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Persistence;
using StudentEscrow.Infrastructure.Wallets;

namespace StudentEscrow.Infrastructure.Payments;

public sealed record WalletOrderState(string? State, long DeliveryDeadline, long? ReviewDeadline);

// A MetaMask withdrawal is an escrow order selling ETH to the Accountant (D12):
//   user createOrder → Accountant acceptOrder (signed here) → user deposit → Accountant transfers VND and markDelivered(hash of the
//   bank reference) → user confirmReceipt, or the Accountant claims after the review window.
// The contract protects both sides: no transfer by the deadline and the user takes the ETH back; a wrong transfer and the user disputes.
// WithdrawalService owns the row and its lock; this class adds the chain steps. Nothing touches the ledger.
public sealed class WalletWithdrawalFlow(StudentEscrowDbContext db, IOrderService orders, CustodialChainService custody, IChainGateway chain,
    RoleSettings roles, TimeProvider clock)
{
    private static readonly string[] Released = ["Cancelled", "Refunded"];

    public static void Check(CreateWithdrawalRequest request)
    {
        if (request.AmountVnd % WithdrawalLimits.WalletStepVnd != 0)
            throw new ApplicationError("WITHDRAWAL_AMOUNT_STEP", $"Ví MetaMask bán ETH theo bội số {WithdrawalLimits.WalletStepVnd} ₫.", 400);
        if (request.AcceptedTermsVersion != StandardTerms.Current.Version)
            throw new ApplicationError("TERMS_NOT_ACCEPTED", "Bạn cần đọc và đồng ý với điều khoản giao dịch hiện hành.", 400);
    }

    // Inside WithdrawalService's transaction and per-user lock. The caller saves.
    public async Task<WithdrawalRequest> CreateAsync(Guid userId, CreateWithdrawalRequest request, string bankName, string accountNumber,
        string accountName, CancellationToken ct)
    {
        long chainNow = 0;
        try { chainNow = await chain.PendingTimestampAsync(ct); }
        catch (Exception exception) when (exception is not OperationCanceledException) { }
        var start = Math.Max(clock.GetUtcNow().ToUnixTimeSeconds(), chainNow);
        var wei = ExchangeRate.VndToWei(request.AmountVnd);
        var vnd = ExchangeRate.DisplayVnd(wei);
        var eth = (wei / 1_000_000_000_000_000_000m).ToString("0.##################", CultureInfo.InvariantCulture);
        var minutes = WithdrawalLimits.WalletWindowSeconds / 60;
        var draft = await orders.PrepareWithdrawalAsync(userId, roles.AccountantEmail, ExchangeRate.Format(wei),
            $"Rút tiền: bán {eth} ETH cho nền tảng để nhận {vnd} chuyển khoản tới {bankName}, số tài khoản {accountNumber}, chủ tài khoản {accountName}.",
            $"Kế toán chuyển đúng {vnd} tới tài khoản trên trong {minutes} phút kể từ khi tạo đơn và ghi mã giao dịch ngân hàng lên blockchain. "
            + $"Người bán xác nhận đã nhận tiền trong {minutes} phút sau đó; nếu chưa nhận được thì mở tranh chấp để Admin phân xử.",
            start + WithdrawalLimits.WalletWindowSeconds, WithdrawalLimits.WalletWindowSeconds, ct);
        var withdrawal = new WithdrawalRequest(Guid.NewGuid(), userId, request.AmountVnd, request.Reference, bankName, accountNumber, accountName,
            clock.GetUtcNow(), draft.Id);
        db.Add(withdrawal);
        return withdrawal;
    }

    // The user asks for the next step once their createOrder is on chain; the Accountant's key signs acceptOrder.
    public async Task AcceptAsync(WithdrawalRequest withdrawal, CancellationToken ct)
    {
        var accountant = await AccountantIdAsync(ct);
        var view = await orders.GetAsync(accountant, withdrawal.DraftId!.Value, ct);
        if (view.Chain is null)
            throw new ApplicationError("ORDER_NOT_ON_CHAIN", "Đơn bán ETH chưa được đồng bộ từ blockchain. Thử lại sau vài giây.", 409);
        if (view.Chain.State == "Created") await custody.WithdrawalStepAsync(accountant, view, "accept", null, ct);
    }

    // The Accountant has transferred the money. The bank reference goes on chain as the delivery hash, so the user can check it.
    public async Task PayAsync(Guid accountantId, WithdrawalRequest withdrawal, string bankReference, CancellationToken ct)
    {
        var view = await orders.GetAsync(accountantId, withdrawal.DraftId!.Value, ct);
        if (view.Chain?.State != "Funded")
            throw new ApplicationError("WITHDRAWAL_NOT_FUNDED", "Người dùng chưa khóa ETH vào hợp đồng. Chưa chuyển khoản cho yêu cầu này.", 409);
        await custody.WithdrawalStepAsync(accountantId, view, "deliver", DeliveryHash(bankReference), ct);
    }

    // Before funding the Accountant cancels on chain. Once funded the contract only lets the user take the ETH back after the deadline.
    public async Task RejectAsync(Guid accountantId, WithdrawalRequest withdrawal, CancellationToken ct)
    {
        var view = await orders.GetAsync(accountantId, withdrawal.DraftId!.Value, ct);
        if (view.Chain?.State is "Created" or "Accepted") await custody.WithdrawalStepAsync(accountantId, view, "cancel", null, ct);
        else if (view.Chain?.State is not (null or "Funded" or "Cancelled" or "Refunded"))
            throw new ApplicationError("WITHDRAWAL_ALREADY_FINAL", "Đơn bán ETH đã qua bước chuyển khoản.", 409);
    }

    // The user signs cancelOrder or refundIfExpired in MetaMask themselves; the row follows once the chain shows it.
    public async Task CheckCancelAsync(Guid userId, WithdrawalRequest withdrawal, CancellationToken ct)
    {
        var state = (await orders.GetAsync(userId, withdrawal.DraftId!.Value, ct)).Chain?.State;
        if (state is "Created" or "Accepted")
            throw new ApplicationError("CANCEL_ON_CHAIN_FIRST", "Đơn bán ETH đã có trên blockchain. Hủy đơn trong MetaMask trước.", 409);
        if (state is not (null or "Cancelled" or "Refunded"))
            throw new ApplicationError("WITHDRAWAL_ALREADY_FINAL", "ETH đã khóa trong hợp đồng. Chờ quá hạn chuyển khoản để lấy lại ETH.", 409);
    }

    public static string DeliveryHash(string bankReference) => OrderRules.Hash(Encoding.UTF8.GetBytes(bankReference.Trim()));

    public async Task<Dictionary<Guid, WalletOrderState>> StatesAsync(IEnumerable<Guid> draftIds, CancellationToken ct)
    {
        var ids = draftIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        var rows = await (from draft in db.Set<OrderDraft>().AsNoTracking()
                          where ids.Contains(draft.Id)
                          join order in db.Set<ChainOrder>().AsNoTracking()
                              on new { draft.DeploymentId, draft.Buyer, draft.ClientReference } equals new { order.DeploymentId, order.Buyer, order.ClientReference } into chained
                          from order in chained.DefaultIfEmpty()
                          select new { draft.Id, draft.DeliveryDeadline, State = order == null ? null : order.State, ReviewDeadline = order == null ? null : order.ReviewDeadline })
            .ToListAsync(ct);
        return rows.ToDictionary(row => row.Id, row => new WalletOrderState(row.State, row.DeliveryDeadline, row.ReviewDeadline));
    }

    // A pending row whose order was cancelled or refunded on chain is over: nobody transfers anything for it any more.
    public async Task SettleAsync(Guid? userId, CancellationToken ct)
    {
        var open = await db.WithdrawalRequests.Where(item => item.DraftId != null && item.Status == WithdrawalStatus.Pending
            && (userId == null || item.UserId == userId)).ToListAsync(ct);
        if (open.Count == 0) return;
        var states = await StatesAsync(open.Select(item => item.DraftId!.Value), ct);
        foreach (var item in open.Where(item => states.TryGetValue(item.DraftId!.Value, out var state) && Released.Contains(state.State)))
            item.Finish(WithdrawalStatus.Cancelled, null, null,
                states[item.DraftId!.Value].State == "Refunded" ? "ETH đã hoàn về ví do quá hạn chuyển khoản" : "Đơn bán ETH đã hủy trên blockchain", clock.GetUtcNow());
        // Two lists settling the same row at once write the same values.
        await db.SaveChangesAsync(ct);
    }

    private async Task<Guid> AccountantIdAsync(CancellationToken ct)
    {
        var email = roles.AccountantEmail.Trim().ToUpperInvariant();
        return await db.Users.AsNoTracking().Where(user => email.Length > 0 && user.NormalizedEmail == email).Select(user => (Guid?)user.Id).FirstOrDefaultAsync(ct)
            ?? throw new ApplicationError("ACCOUNTANT_UNAVAILABLE", "Tài khoản Kế toán chưa được tạo.", 503);
    }
}
