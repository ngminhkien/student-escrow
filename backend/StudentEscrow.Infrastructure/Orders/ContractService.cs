using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Orders;

// GĐ 11: amendments, previews, the warranty start and the combined contract page. Nothing here signs on chain or moves money.
public sealed class ContractService(StudentEscrowDbContext db, TimeProvider clock)
{
    private static ApplicationError Missing() => new("ORDER_NOT_FOUND", "Order or file not found.", 404);

    private async Task<(OrderDraft Draft, string Role)> PartyAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var address = await db.WalletLinks.AsNoTracking().Where(link => link.UserId == userId).Select(link => link.Address).SingleOrDefaultAsync(ct)
            ?? throw new ApplicationError("WALLET_REQUIRED", "Link a wallet before using orders.", 409);
        var draft = await db.Set<OrderDraft>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct) ?? throw Missing();
        var role = address == draft.Buyer ? ChatRules.Buyer : address == draft.Seller ? ChatRules.Seller : address == draft.Arbiter ? ChatRules.Arbiter : null;
        return role is null ? throw Missing() : (draft, role);
    }

    private static void RequireParty(string role)
    {
        if (role is not (ChatRules.Buyer or ChatRules.Seller))
            throw new ApplicationError("FORBIDDEN", "Chỉ Buyer và Seller của đơn làm được việc này.", 403);
    }

    // The chain state, only when the on-chain order matches the sealed terms.
    private async Task<string?> StateAsync(OrderDraft draft, CancellationToken ct)
    {
        var order = await db.Set<ChainOrder>().AsNoTracking().SingleOrDefaultAsync(item => item.DeploymentId == draft.DeploymentId
            && item.Buyer == draft.Buyer && item.ClientReference == draft.ClientReference, ct);
        return order is not null && OrderRules.Matches(draft, order) ? order.State : null;
    }

    private async Task RequireFundedAsync(OrderDraft draft, string message, CancellationToken ct)
    {
        if (await StateAsync(draft, ct) != "Funded") throw new ApplicationError("INVALID_ORDER_STATE", message, 409);
    }

    private Task<long> BlockAsync(Guid deploymentId, CancellationToken ct) =>
        db.Set<ChainDeployment>().AsNoTracking().Where(item => item.Id == deploymentId).Select(item => item.LastBlock).SingleAsync(ct);

    public async Task<AmendmentView> ProposeAmendmentAsync(Guid userId, Guid id, ProposeAmendmentRequest request, CancellationToken ct)
    {
        var title = request.Title?.Trim() ?? "";
        var content = request.Content?.Trim() ?? "";
        if (title.Length is 0 or > 200 || content.Length is 0 or > 4000)
            throw new ApplicationError("INVALID_AMENDMENT", "Nhập tiêu đề (tối đa 200 ký tự) và nội dung phụ lục (tối đa 4.000 ký tự).", 400);
        var (draft, role) = await PartyAsync(userId, id, ct);
        RequireParty(role);
        if (draft.IsWithdrawal) throw new ApplicationError("AMENDMENT_NOT_ALLOWED", "Đơn rút tiền không có phụ lục.", 409);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "contract:" + draft.Id, ct);
        await RequireFundedAsync(draft, "Chỉ thêm phụ lục khi đơn đã ký quỹ và chưa bàn giao.", ct);
        var now = clock.GetUtcNow();
        var existing = await db.Set<ContractAmendment>().AsNoTracking().Where(item => item.DraftId == draft.Id).ToListAsync(ct);
        if (existing.Any(item => ContractRules.AmendmentStatus(item, now) == ContractRules.Pending))
            throw new ApplicationError("AMENDMENT_PENDING", "Đơn đang có một phụ lục chờ trả lời.", 409);
        if (existing.Count(item => item.Status == ContractRules.Accepted) >= ContractRules.MaxAmendments)
            throw new ApplicationError("AMENDMENT_LIMIT", $"Mỗi đơn có tối đa {ContractRules.MaxAmendments} phụ lục.", 409);
        var amendment = new ContractAmendment { Id = Guid.NewGuid(), DraftId = draft.Id, RoomDraftId = draft.ParentDraftId ?? draft.Id, ProposerUserId = userId,
            ProposerRole = role, Title = title, Content = content, Status = ContractRules.Pending, ChainBlock = await BlockAsync(draft.DeploymentId, ct),
            CreatedAt = now, ExpiresAt = now.Add(ContractRules.AmendmentLifetime) };
        db.Add(amendment);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ContractRules.ToView(amendment, userId, role, now);
    }

    public async Task<AmendmentView> DecideAmendmentAsync(Guid userId, Guid id, Guid amendmentId, DecideAmendmentRequest request, CancellationToken ct)
    {
        var (draft, role) = await PartyAsync(userId, id, ct);
        RequireParty(role);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "contract:" + draft.Id, ct);
        var amendment = await db.Set<ContractAmendment>().SingleOrDefaultAsync(item => item.Id == amendmentId && item.DraftId == draft.Id, ct)
            ?? throw new ApplicationError("AMENDMENT_NOT_FOUND", "Không tìm thấy phụ lục.", 404);
        if (amendment.ProposerUserId == userId) throw new ApplicationError("FORBIDDEN", "Bên còn lại mới được trả lời phụ lục này.", 403);
        var now = clock.GetUtcNow();
        var status = ContractRules.AmendmentStatus(amendment, now);
        if (status == ContractRules.Expired) throw new ApplicationError("AMENDMENT_EXPIRED", "Phụ lục đã hết hạn.", 409);
        if (status != ContractRules.Pending) throw new ApplicationError("AMENDMENT_CLOSED", "Phụ lục đã được trả lời.", 409);
        amendment.DecidedAt = now;
        if (request.Accept)
        {
            await RequireFundedAsync(draft, "Đơn đã bàn giao hoặc kết thúc; phụ lục không còn áp dụng được.", ct);
            var last = await db.Set<ContractAmendment>().AsNoTracking().Where(item => item.DraftId == draft.Id && item.Status == ContractRules.Accepted)
                .OrderByDescending(item => item.Number).FirstOrDefaultAsync(ct);
            amendment.Number = (last?.Number ?? 0) + 1;
            amendment.PreviousHash = last?.Hash ?? draft.TermsHash;
            amendment.Status = ContractRules.Accepted;
            amendment.Hash = ContractRules.AmendmentHash(amendment, draft.TermsHash);
        }
        else amendment.Status = ContractRules.Rejected;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ContractRules.ToView(amendment, userId, role, now);
    }

    public async Task<PreviewView> SubmitPreviewAsync(Guid userId, Guid id, SubmitPreviewRequest request, CancellationToken ct)
    {
        var (draft, role) = await PartyAsync(userId, id, ct);
        if (role != ChatRules.Seller) throw new ApplicationError("FORBIDDEN", "Chỉ Seller gửi bản xem trước.", 403);
        if (draft.RevisionRounds is not { } rounds) throw new ApplicationError("PREVIEW_NOT_ALLOWED", "Đơn này tạo trước khi có bản xem trước.", 409);
        var note = request.Note?.Trim() ?? "";
        if (note.Length > 2000) throw new ApplicationError("INVALID_PREVIEW", "Ghi chú tối đa 2.000 ký tự.", 400);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "contract:" + draft.Id, ct);
        await RequireFundedAsync(draft, "Chỉ gửi bản xem trước khi đơn đã ký quỹ và chưa bàn giao.", ct);
        var file = await db.Set<OrderFile>().AsNoTracking().Where(item => item.Id == request.FileId && item.DraftId == draft.Id && item.Kind == "preview")
            .Select(item => new { item.Id, item.FileName }).SingleOrDefaultAsync(ct)
            ?? throw new ApplicationError("FILE_NOT_FOUND", "Tải ảnh hoặc PDF xem trước lên trước.", 404);
        var previous = await db.Set<PreviewRound>().AsNoTracking().Where(item => item.DraftId == draft.Id).ToListAsync(ct);
        if (previous.Any(item => item.Status == ContractRules.Pending)) throw new ApplicationError("PREVIEW_PENDING", "Bản xem trước trước đó chưa được Buyer trả lời.", 409);
        if (previous.Any(item => item.Status == ContractRules.Approved)) throw new ApplicationError("PREVIEW_APPROVED", "Buyer đã duyệt bản xem trước. Bạn có thể bàn giao.", 409);
        if (previous.Count >= rounds + 1)
            throw new ApplicationError("PREVIEW_ROUNDS_USED", "Đã hết số vòng xem trước theo điều khoản của đơn.", 409);
        if (previous.Any(item => item.FileId == file.Id)) throw new ApplicationError("INVALID_PREVIEW", "Tệp này đã được gửi ở vòng trước.", 409);
        var round = new PreviewRound { Id = Guid.NewGuid(), DraftId = draft.Id, RoomDraftId = draft.ParentDraftId ?? draft.Id, Round = previous.Count + 1,
            FileId = file.Id, Note = note, Status = ContractRules.Pending, ChainBlock = await BlockAsync(draft.DeploymentId, ct), CreatedAt = clock.GetUtcNow() };
        db.Add(round);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ContractRules.ToView(round, file.FileName, role, rounds, previous.Count(item => item.Status == ContractRules.ChangesRequested));
    }

    public async Task<PreviewView> DecidePreviewAsync(Guid userId, Guid id, Guid previewId, DecidePreviewRequest request, CancellationToken ct)
    {
        var (draft, role) = await PartyAsync(userId, id, ct);
        if (role != ChatRules.Buyer) throw new ApplicationError("FORBIDDEN", "Chỉ Buyer trả lời bản xem trước.", 403);
        var note = request.Note?.Trim() ?? "";
        if (note.Length > 2000) throw new ApplicationError("INVALID_PREVIEW", "Ghi chú tối đa 2.000 ký tự.", 400);
        if (!request.Approve && note.Length == 0) throw new ApplicationError("INVALID_PREVIEW", "Ghi rõ cần sửa gì.", 400);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "contract:" + draft.Id, ct);
        var rounds = await db.Set<PreviewRound>().Where(item => item.DraftId == draft.Id).ToListAsync(ct);
        var round = rounds.Find(item => item.Id == previewId) ?? throw new ApplicationError("PREVIEW_NOT_FOUND", "Không tìm thấy bản xem trước.", 404);
        if (round.Status != ContractRules.Pending) throw new ApplicationError("PREVIEW_CLOSED", "Bản xem trước đã được trả lời.", 409);
        var changes = rounds.Count(item => item.Status == ContractRules.ChangesRequested);
        var allowed = draft.RevisionRounds ?? 0;
        if (!request.Approve && changes >= allowed)
            throw new ApplicationError("PREVIEW_ROUNDS_USED", $"Đơn cho phép {allowed} lần yêu cầu sửa và đã dùng hết. Hãy duyệt, hoặc thỏa thuận thêm bằng đơn phát sinh.", 409);
        round.Status = request.Approve ? ContractRules.Approved : ContractRules.ChangesRequested;
        round.BuyerNote = note.Length == 0 ? null : note;
        round.DecidedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        var fileName = await db.Set<OrderFile>().AsNoTracking().Where(item => item.Id == round.FileId).Select(item => item.FileName).SingleAsync(ct);
        return ContractRules.ToView(round, fileName, role, allowed, changes + (request.Approve ? 0 : 1));
    }

    // The warranty order delivers the product the main order already delivered: it is copied in, so the usual delivery step signs its hash.
    public async Task<FileSummary> StartWarrantyAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var (draft, role) = await PartyAsync(userId, id, ct);
        if (role != ChatRules.Seller) throw new ApplicationError("FORBIDDEN", "Chỉ Seller bắt đầu bảo hành.", 403);
        if (draft.Kind != OrderKinds.Warranty || draft.ParentDraftId is not { } parentId)
            throw new ApplicationError("NOT_A_WARRANTY", "Đây không phải đơn bảo hành.", 409);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "escrow:files:" + draft.Id, ct);
        await RequireFundedAsync(draft, "Buyer cần ký quỹ đơn bảo hành trước.", ct);
        var parent = await db.Set<OrderDraft>().AsNoTracking().SingleAsync(item => item.Id == parentId, ct);
        if (await StateAsync(parent, ct) != "Completed")
            throw new ApplicationError("MAIN_ORDER_OPEN", "Bảo hành bắt đầu sau khi đơn chính hoàn tất.", 409);
        if (await db.Set<OrderFile>().AnyAsync(item => item.DraftId == draft.Id && item.Kind == "product", ct))
            throw new ApplicationError("WARRANTY_STARTED", "Đơn bảo hành đã có sản phẩm. Hãy xác nhận bàn giao.", 409);
        var product = await db.Set<OrderFile>().AsNoTracking().SingleOrDefaultAsync(item => item.DraftId == parent.Id && item.Kind == "product", ct)
            ?? throw new ApplicationError("FILE_NOT_FOUND", "Không tìm thấy sản phẩm của đơn chính.", 404);
        var copy = new OrderFile { Id = Guid.NewGuid(), DraftId = draft.Id, UploadedBy = userId, Kind = "product", FileName = product.FileName,
            Content = product.Content, Length = product.Length, Sha256 = product.Sha256, CreatedAt = clock.GetUtcNow() };
        db.Add(copy);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(copy.Id, copy.Kind, copy.FileName, copy.Length, copy.Sha256, copy.CreatedAt);
    }

    // Chat cards for one room. Shared by the chat page so both read the same views.
    public async Task<(IReadOnlyList<AmendmentView> Amendments, IReadOnlyList<PreviewView> Previews)> RoomCardsAsync(Guid roomId, Guid userId, string role, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var amendments = await db.Set<ContractAmendment>().AsNoTracking().Where(item => item.RoomDraftId == roomId).OrderBy(item => item.CreatedAt).ToListAsync(ct);
        var previews = await (from round in db.Set<PreviewRound>().AsNoTracking()
                              join file in db.Set<OrderFile>().AsNoTracking() on round.FileId equals file.Id
                              join draft in db.Set<OrderDraft>().AsNoTracking() on round.DraftId equals draft.Id
                              where round.RoomDraftId == roomId
                              orderby round.CreatedAt
                              select new { round, file.FileName, Rounds = draft.RevisionRounds ?? 0 }).ToListAsync(ct);
        return (amendments.ConvertAll(item => ContractRules.ToView(item, userId, role, now)),
            previews.ConvertAll(item => ContractRules.ToView(item.round, item.FileName, role, item.Rounds,
                previews.Count(other => other.round.DraftId == item.round.DraftId && other.round.Status == ContractRules.ChangesRequested))));
    }

    // Plan 12.3 B: the original order, its amendments in order, and every related order, for the parties and the Arbiter.
    public async Task<ContractView> ContractAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var (draft, role) = await PartyAsync(userId, id, ct);
        var roomId = draft.ParentDraftId ?? draft.Id;
        var drafts = await db.Set<OrderDraft>().AsNoTracking().Where(item => item.Id == roomId || item.ParentDraftId == roomId).ToListAsync(ct);
        var (amendments, previews) = await RoomCardsAsync(roomId, userId, role, ct);
        var orders = new List<ContractOrderView>();
        foreach (var item in drafts.OrderBy(item => item.Id == roomId ? 0 : 1).ThenBy(item => item.Kind == OrderKinds.Warranty ? 2 : 1)
                     .ThenBy(item => item.Sequence ?? 0).ThenBy(item => item.CreatedAt))
        {
            var accepted = amendments.Where(entry => entry.DraftId == item.Id && entry.Status == ContractRules.Accepted).OrderBy(entry => entry.Number).ToList();
            orders.Add(new(item.Id, item.Kind, item.Sequence, await StateAsync(item, ct) ?? "Draft", item.Description, item.AcceptanceCriteria, item.AmountWei,
                item.DeliveryDeadline, item.ReviewWindow, item.ProductType, item.License, item.Deliverables, item.SupportDays, item.RevisionRounds,
                item.StandardTermsVersion, item.TermsHash, accepted.LastOrDefault()?.Hash ?? item.TermsHash, accepted,
                previews.Where(entry => entry.DraftId == item.Id).ToList()));
        }
        var root = drafts.Single(item => item.Id == roomId);
        string[] wallets = [root.Buyer, root.Seller, root.Arbiter];
        var people = await (from link in db.WalletLinks.AsNoTracking()
                            join user in db.Users.AsNoTracking() on link.UserId equals user.Id
                            where wallets.Contains(link.Address)
                            select new { link.Address, user.FullName, user.Email }).ToListAsync(ct);
        OrderParty? Find(string address) => people.Where(row => row.Address == address).Select(row => new OrderParty(row.FullName, Mask(row.Email))).FirstOrDefault();
        return new(roomId, role, new(Find(root.Buyer), Find(root.Seller), Find(root.Arbiter)), orders, clock.GetUtcNow());
    }

    private static string Mask(string email)
    {
        var at = email.IndexOf('@');
        return at <= 0 ? "***" : email[..Math.Min(2, at)] + "***" + email[at..];
    }
}
