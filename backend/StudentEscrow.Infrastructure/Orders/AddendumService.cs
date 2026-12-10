using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Jobs;
using StudentEscrow.Application.Orders;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Infrastructure.Persistence;
using StudentEscrow.Infrastructure.Wallets;

namespace StudentEscrow.Infrastructure.Orders;

// Extra work on a funded order. The original order is never touched: an accepted proposal drafts a parallel order, which then
// goes through the normal escrow steps, so the Seller's acceptance and the Buyer's deposit are still recorded on chain.
public sealed class AddendumService(StudentEscrowDbContext db, IOrderService orders, TimeProvider clock, IChainGateway? chain = null)
{
    private static ApplicationError Missing() => new("ORDER_NOT_FOUND", "Order or file not found.", 404);

    private async Task<(OrderDraft Draft, string Role)> PartyAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var address = await db.WalletLinks.AsNoTracking().Where(link => link.UserId == userId).Select(link => link.Address).SingleOrDefaultAsync(ct)
            ?? throw new ApplicationError("WALLET_REQUIRED", "Link a wallet before using orders.", 409);
        var draft = await db.Set<OrderDraft>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct) ?? throw Missing();
        var role = address == draft.Buyer ? ChatRules.Buyer : address == draft.Seller ? ChatRules.Seller : address == draft.Arbiter ? ChatRules.Arbiter : null;
        if (role is null) throw Missing();
        if (role == ChatRules.Arbiter) throw new ApplicationError("FORBIDDEN", "Chỉ Buyer và Seller của đơn được đề xuất hoặc trả lời phần phát sinh.", 403);
        return (draft, role);
    }

    private async Task RequireFundedAsync(OrderDraft root, CancellationToken ct)
    {
        var order = await db.Set<ChainOrder>().AsNoTracking().SingleOrDefaultAsync(item => item.DeploymentId == root.DeploymentId
            && item.Buyer == root.Buyer && item.ClientReference == root.ClientReference, ct);
        if (order is null || order.State != "Funded" || !OrderRules.Matches(root, order))
            throw new ApplicationError("ADDENDUM_NOT_ALLOWED", "Chỉ thêm phần phát sinh khi đơn gốc đã ký quỹ và chưa bàn giao.", 409);
    }

    private Task<int> ChildrenAsync(Guid rootId, CancellationToken ct) =>
        // Milestones and the warranty order share the parent but are not extra work.
        db.Set<OrderDraft>().AsNoTracking().CountAsync(item => item.ParentDraftId == rootId && (item.Kind == null || item.Kind == OrderKinds.Addendum), ct);

    public async Task<AddendumView> ProposeAsync(Guid userId, Guid id, ProposeAddendumRequest request, CancellationToken ct)
    {
        AddendumRules.Validate(request);
        var (root, role) = await PartyAsync(userId, id, ct);
        if (root.ParentDraftId is not null) throw new ApplicationError("ADDENDUM_NOT_ALLOWED", "Hãy đề xuất phần phát sinh từ đơn gốc.", 409);
        if (root.IsWithdrawal) throw new ApplicationError("ADDENDUM_NOT_ALLOWED", "Đơn rút tiền không có phần phát sinh.", 409);
        if (ProductTypes.Of(root.ProductType) != ProductTypes.Source)
            throw new ApplicationError("ADDENDUM_NOT_ALLOWED", "Đơn phát sinh chỉ áp dụng cho sản phẩm mã nguồn.", 409);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "addendum:" + root.Id, ct);
        await RequireFundedAsync(root, ct);
        var now = clock.GetUtcNow();
        var open = await db.Set<OrderAddendum>().AsNoTracking().CountAsync(item => item.RootDraftId == root.Id
            && item.Status == AddendumRules.Pending && item.ExpiresAt > now, ct);
        // Open proposals count, otherwise several could be accepted past the limit.
        if (await ChildrenAsync(root.Id, ct) + open >= AddendumRules.MaxPerOrder)
            throw new ApplicationError("ADDENDUM_LIMIT", $"Mỗi đơn gốc có tối đa {AddendumRules.MaxPerOrder} đơn phát sinh, tính cả đề xuất đang chờ.", 409);
        var block = await db.Set<ChainDeployment>().AsNoTracking().Where(item => item.Id == root.DeploymentId).Select(item => item.LastBlock).SingleAsync(ct);
        var addendum = new OrderAddendum { Id = Guid.NewGuid(), RootDraftId = root.Id, ProposerUserId = userId, ProposerRole = role,
            AmountWei = ExchangeRate.Format(ExchangeRate.VndToWei(request.PriceVnd)), Description = request.Description.Trim(),
            AcceptanceCriteria = request.AcceptanceCriteria.Trim(), DeliveryDays = request.DeliveryDays, Status = AddendumRules.Pending,
            ChainBlock = block, CreatedAt = now, ExpiresAt = now.Add(AddendumRules.Lifetime) };
        db.Add(addendum);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AddendumRules.ToView(addendum, userId, role, now);
    }

    public async Task<AddendumView> DecideAsync(Guid userId, Guid id, Guid addendumId, DecideAddendumRequest request, CancellationToken ct)
    {
        var (draft, role) = await PartyAsync(userId, id, ct);
        var rootId = draft.ParentDraftId ?? draft.Id;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "addendum:" + rootId, ct);
        var addendum = await db.Set<OrderAddendum>().SingleOrDefaultAsync(item => item.Id == addendumId && item.RootDraftId == rootId, ct)
            ?? throw new ApplicationError("ADDENDUM_NOT_FOUND", "Không tìm thấy đề xuất.", 404);
        if (addendum.ProposerUserId == userId) throw new ApplicationError("FORBIDDEN", "Bên còn lại mới được trả lời đề xuất này.", 403);
        var now = clock.GetUtcNow();
        var status = AddendumRules.Status(addendum, now);
        if (status == AddendumRules.Expired) throw new ApplicationError("ADDENDUM_EXPIRED", "Đề xuất đã hết hạn.", 409);
        if (status != AddendumRules.Pending) throw new ApplicationError("ADDENDUM_CLOSED", "Đề xuất đã được trả lời.", 409);
        if (request.Accept)
        {
            var root = await db.Set<OrderDraft>().AsNoTracking().SingleAsync(item => item.Id == rootId, ct);
            await RequireFundedAsync(root, ct);
            if (await ChildrenAsync(rootId, ct) >= AddendumRules.MaxPerOrder)
                throw new ApplicationError("ADDENDUM_LIMIT", $"Mỗi đơn gốc có tối đa {AddendumRules.MaxPerOrder} đơn phát sinh.", 409);
            var start = await NowOnChainAsync(ct);
            var created = await orders.PrepareAddendumAsync(root, new AddendumDraftTerms(addendum.AmountWei, addendum.Description, addendum.AcceptanceCriteria,
                start + addendum.DeliveryDays * JobUnits.Seconds(JobUnits.Days)), ct);
            addendum.DraftId = created.Id;
        }
        addendum.Status = request.Accept ? AddendumRules.Accepted : AddendumRules.Rejected;
        addendum.DecidedAt = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return AddendumRules.ToView(addendum, userId, role, now);
    }

    // The local chain may run ahead of the machine clock; a deadline taken from the clock alone could already be past on chain.
    private async Task<long> NowOnChainAsync(CancellationToken ct)
    {
        long chainNow = 0;
        if (chain is not null)
            try { chainNow = await chain.PendingTimestampAsync(ct); }
            catch (Exception exception) when (exception is not OperationCanceledException) { }
        return Math.Max(clock.GetUtcNow().ToUnixTimeSeconds(), chainNow);
    }
}
