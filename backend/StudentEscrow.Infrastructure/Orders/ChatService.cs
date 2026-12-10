using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Domain.Jobs;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Orders;

// Reads run every few seconds per open order, so they fetch only the columns they use and never touch file content or users.
public sealed class ChatService(StudentEscrowDbContext db, ManifestProvider manifests, BlockchainSettings settings, TimeProvider clock)
{
    // Id is the chat room: the original order, also for its extra-work orders. State belongs to the order being viewed.
    private sealed record Room(Guid Id, Guid DeploymentId, string Role, string State, string? RootChainOrderId, IReadOnlyList<string> ChainOrderIds, bool CanSend);

    private async Task<string> AddressAsync(Guid userId, CancellationToken ct) =>
        await db.WalletLinks.AsNoTracking().Where(link => link.UserId == userId).Select(link => link.Address).SingleOrDefaultAsync(ct)
        ?? throw new ApplicationError("WALLET_REQUIRED", "Link a wallet before using orders.", 409);

    private async Task<Room> RoomAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var address = await AddressAsync(userId, ct);
        var draft = await db.Set<OrderDraft>().AsNoTracking().Where(item => item.Id == id)
            .Select(item => new { item.DeploymentId, item.Buyer, item.Seller, item.Arbiter, item.ClientReference, item.ParentDraftId }).SingleOrDefaultAsync(ct);
        var role = draft is null ? null : address == draft.Buyer ? ChatRules.Buyer : address == draft.Seller ? ChatRules.Seller : address == draft.Arbiter ? ChatRules.Arbiter : null;
        if (draft is null || role is null) throw new ApplicationError("ORDER_NOT_FOUND", "Order or file not found.", 404);
        var roomId = draft.ParentDraftId ?? id;
        var members = await db.Set<OrderDraft>().AsNoTracking().Where(item => item.Id == roomId || item.ParentDraftId == roomId)
            .Select(item => new { item.Id, item.ClientReference }).ToListAsync(ct);
        var references = members.ConvertAll(item => item.ClientReference);
        var chains = await db.Set<ChainOrder>().AsNoTracking()
            .Where(item => item.DeploymentId == draft.DeploymentId && item.Buyer == draft.Buyer && references.Contains(item.ClientReference))
            .Select(item => new { item.ClientReference, item.State, item.OrderId }).ToListAsync(ct);
        string? Reference(Guid member) => members.Find(item => item.Id == member)?.ClientReference;
        var chain = chains.Find(item => item.ClientReference == draft.ClientReference);
        var state = chain?.State ?? ChatRules.NoChainOrder;
        // An extra-work order nobody has put on chain yet must not hold a finished room open.
        var rootChain = chains.Find(item => item.ClientReference == Reference(roomId));
        string[] states = [rootChain?.State ?? ChatRules.NoChainOrder, .. chains.Where(item => item != rootChain).Select(item => item.State)];
        if (!ChatRules.CanRead(role, states))
            throw new ApplicationError("CHAT_NOT_OPEN", "Arbiter chỉ vào trò chuyện khi đơn có tranh chấp.", 403);
        return new Room(roomId, draft.DeploymentId, role, state, rootChain?.OrderId, chains.ConvertAll(item => item.OrderId), ChatRules.CanSend(role, states));
    }

    public async Task<ChatPage> ReadAsync(Guid userId, Guid id, long? afterSeq, long? beforeSeq, CancellationToken ct)
    {
        var room = await RoomAsync(userId, id, ct);
        var messages = db.Set<ChatMessage>().AsNoTracking().Where(item => item.DraftId == room.Id);
        // The newest page reads backward from the end. A cursor read goes forward, so nothing is skipped in a long backlog.
        var page = afterSeq is { } after
            ? messages.Where(item => item.Seq > after).OrderBy(item => item.Seq)
            : (beforeSeq is { } before ? messages.Where(item => item.Seq < before) : messages).OrderByDescending(item => item.Seq);
        var rows = await page.Take(ChatRules.PageSize).ToListAsync(ct);
        rows.Sort((left, right) => left.Seq.CompareTo(right.Seq));
        var fileIds = rows.Where(item => item.FileId is not null).Select(item => item.FileId!.Value).Distinct().ToList();
        var files = fileIds.Count == 0 ? [] : await db.Set<OrderFile>().AsNoTracking().Where(item => fileIds.Contains(item.Id))
            .Select(item => new ChatFileView(item.Id, item.FileName, item.Length)).ToListAsync(ct);
        var latest = await messages.OrderByDescending(item => item.Seq).Select(item => item.Seq).FirstOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        var addenda = await db.Set<OrderAddendum>().AsNoTracking().Where(item => item.RootDraftId == room.Id).OrderBy(item => item.CreatedAt).ToListAsync(ct);
        var dispute = await DisputeAsync(id, ct);
        var (amendments, previews) = await new ContractService(db, clock).RoomCardsAsync(room.Id, userId, room.Role, ct);
        return new ChatPage(room.Role, room.State, room.CanSend, latest,
            rows.ConvertAll(item => ToView(item, userId, files.Find(file => file.Id == item.FileId))), await EventsAsync(room, ct),
            addenda.ConvertAll(item => AddendumRules.ToView(item, userId, room.Role, now)), dispute, amendments, previews);
    }

    private async Task<IReadOnlyList<ChatEventView>> EventsAsync(Room room, CancellationToken ct)
    {
        if (room.ChainOrderIds.Count == 0) return [];
        return await db.Set<ChainEvent>().AsNoTracking()
            .Where(item => item.DeploymentId == room.DeploymentId && room.ChainOrderIds.Contains(item.OrderId))
            .OrderBy(item => item.BlockNumber).ThenBy(item => item.LogIndex)
            .Select(item => new ChatEventView(item.Name, item.BlockNumber, item.LogIndex, item.OrderId != room.RootChainOrderId)).ToListAsync(ct);
    }

    public async Task<ChatMessageView> SendAsync(Guid userId, Guid id, SendChatMessageRequest request, CancellationToken ct)
    {
        var text = request.Text?.Trim() ?? "";
        if (text.Length == 0 && request.FileId is null) throw new ApplicationError("CHAT_EMPTY", "Hãy nhập nội dung tin nhắn.", 400);
        if (text.Length > ChatRules.MaxTextLength) throw new ApplicationError("CHAT_TOO_LONG", $"Tin nhắn không vượt quá {ChatRules.MaxTextLength} ký tự.", 400);
        var room = await RoomAsync(userId, id, ct);
        if (room.Role == ChatRules.Arbiter)
            throw new ApplicationError("ARBITER_READ_ONLY", "Arbiter chỉ xem cuộc trò chuyện; hãy dùng “Yêu cầu bổ sung bằng chứng”.", 403);
        if (!room.CanSend || await ArchivedAsync(room, ct))
            throw new ApplicationError("CHAT_READ_ONLY", "Đơn đã kết thúc nên cuộc trò chuyện chỉ còn để đọc.", 409);
        ChatFileView? file = null;
        if (request.FileId is { } fileId)
        {
            file = await db.Set<OrderFile>().AsNoTracking()
                .Where(item => item.Id == fileId && item.DraftId == id && item.Kind == "evidence" && item.UploadedBy == userId)
                .Select(item => new ChatFileView(item.Id, item.FileName, item.Length)).SingleOrDefaultAsync(ct)
                ?? throw new ApplicationError("CHAT_FILE_INVALID", "Chỉ đính kèm được file bằng chứng bạn đã tải lên đơn này.", 400);
        }
        var message = new ChatMessage { SenderUserId = userId, SenderRole = room.Role, Text = text, FileId = file?.Id };
        await AppendAsync(room, message, null, ct);
        return ToView(message, userId, file);
    }

    // Records why a party disputes, with a system message in the room. Sent before the chain call, so a MetaMask user can
    // still sign afterwards; a retry after a failed signature finds the case already there and goes on.
    public async Task<DisputeView> OpenDisputeAsync(Guid userId, Guid id, OpenDisputeRequest request, CancellationToken ct)
    {
        var (reason, detail) = DisputeRules.Validate(request);
        var room = await RoomAsync(userId, id, ct);
        if (!DisputeRules.CanOpen(room.Role, room.State) || await ArchivedAsync(room, ct))
            throw new ApplicationError("DISPUTE_NOT_ALLOWED", "Chỉ Buyer hoặc Seller mở tranh chấp khi đơn đã ký quỹ hoặc đã bàn giao.", 409);
        var existing = await db.Set<DisputeCase>().SingleOrDefaultAsync(item => item.DraftId == id, ct);
        if (existing is { OpenedByUserId: not null }) return ToView(existing);
        if (existing is not null)
        {
            // The Arbiter wrote a ruling first on a dispute raised without a reason; the party's reason still belongs to it.
            (existing.OpenedByUserId, existing.OpenedByRole, existing.Reason, existing.Detail) = (userId, room.Role, reason, detail);
            await AppendAsync(room, new ChatMessage { SenderUserId = userId, SenderRole = ChatKinds.System, Kind = ChatKinds.DisputeOpened,
                Text = DisputeRules.OpenedText(room.Role, reason, detail) }, null, ct);
            return ToView(existing);
        }
        var dispute = new DisputeCase { Id = Guid.NewGuid(), DraftId = id, OpenedByUserId = userId, OpenedByRole = room.Role, Reason = reason, Detail = detail,
            CreatedAt = clock.GetUtcNow() };
        var message = new ChatMessage { SenderUserId = userId, SenderRole = ChatKinds.System, Kind = ChatKinds.DisputeOpened,
            Text = DisputeRules.OpenedText(room.Role, reason, detail) };
        try { await AppendAsync(room, message, dispute, ct); }
        catch (DbUpdateException)
        {
            // The other party opened one at the same moment; theirs stands.
            var theirs = await db.Set<DisputeCase>().AsNoTracking().SingleOrDefaultAsync(item => item.DraftId == id, ct);
            if (theirs is null) throw;
            return ToView(theirs);
        }
        return ToView(dispute);
    }

    // D11: the Arbiter's only way to speak in the room, as a system message naming who must answer and by when.
    public async Task<ChatMessageView> RequestEvidenceAsync(Guid userId, Guid id, EvidenceRequest request, CancellationToken ct)
    {
        var (from, text, due) = DisputeRules.Validate(request);
        var room = await RoomAsync(userId, id, ct);
        if (room.Role != ChatRules.Arbiter || room.State != "Disputed" || await ArchivedAsync(room, ct))
            throw new ApplicationError("EVIDENCE_REQUEST_NOT_ALLOWED", "Chỉ Arbiter của đơn yêu cầu bằng chứng khi đơn đang tranh chấp.", 403);
        var message = new ChatMessage { SenderUserId = userId, SenderRole = ChatKinds.System, Kind = ChatKinds.EvidenceRequest,
            Text = text, RequestedFrom = from, DueAt = clock.GetUtcNow() + due };
        await AppendAsync(room, message, null, ct);
        return ToView(message, userId, null);
    }

    // Written just before the Arbiter signs resolveDispute; it may be rewritten until the order is resolved.
    // The custodial resolve refuses a share that differs from the one written here (CustodialChainService).
    public async Task<DisputeView> RecordRulingAsync(Guid userId, Guid id, RulingRequest request, CancellationToken ct)
    {
        var (bps, text) = DisputeRules.Validate(request);
        var room = await RoomAsync(userId, id, ct);
        if (room.Role != ChatRules.Arbiter || room.State != "Disputed" || await ArchivedAsync(room, ct))
            throw new ApplicationError("RULING_NOT_ALLOWED", "Chỉ Arbiter của đơn ghi phán quyết khi đơn đang tranh chấp.", 403);
        var dispute = await db.Set<DisputeCase>().SingleOrDefaultAsync(item => item.DraftId == id, ct);
        if (dispute is null)
        {
            dispute = new DisputeCase { Id = Guid.NewGuid(), DraftId = id, CreatedAt = clock.GetUtcNow() };
            db.Add(dispute);
        }
        (dispute.RuledByUserId, dispute.RulingSellerShareBps, dispute.RulingText, dispute.RuledAt) = (userId, bps, text, clock.GetUtcNow());
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // A party opened the case at the same moment: write the ruling onto theirs.
            db.ChangeTracker.Clear();
            dispute = await db.Set<DisputeCase>().SingleAsync(item => item.DraftId == id, ct);
            (dispute.RuledByUserId, dispute.RulingSellerShareBps, dispute.RulingText, dispute.RuledAt) = (userId, bps, text, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
        }
        return ToView(dispute);
    }

    public async Task<DisputeDossier> DossierAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var room = await RoomAsync(userId, id, ct);
        if (room.Role != ChatRules.Arbiter)
            throw new ApplicationError("DOSSIER_NOT_ALLOWED", "Chỉ Arbiter của đơn xem hồ sơ tranh chấp.", 403);
        var draft = await db.Set<OrderDraft>().AsNoTracking().SingleAsync(item => item.Id == id, ct);
        var chain = await db.Set<ChainOrder>().AsNoTracking().SingleOrDefaultAsync(item => item.DeploymentId == draft.DeploymentId
            && item.Buyer == draft.Buyer && item.ClientReference == draft.ClientReference, ct);
        var users = await db.WalletLinks.AsNoTracking().Where(link => link.Address == draft.Buyer || link.Address == draft.Seller || link.Address == draft.Arbiter)
            .Select(link => new { link.UserId, link.Address }).ToListAsync(ct);
        string RoleOf(Guid user) => users.Find(item => item.UserId == user)?.Address is { } address
            ? address == draft.Buyer ? ChatRules.Buyer : address == draft.Seller ? ChatRules.Seller : ChatRules.Arbiter : "";
        // The order's own files plus evidence posted in the room it shares with related orders.
        var roomDrafts = await db.Set<OrderDraft>().AsNoTracking().Where(item => item.Id == room.Id || item.ParentDraftId == room.Id).Select(item => item.Id).ToListAsync(ct);
        var files = await db.Set<OrderFile>().AsNoTracking().Where(item => item.DraftId == id || (item.Kind == "evidence" && roomDrafts.Contains(item.DraftId)))
            .OrderBy(item => item.CreatedAt).Select(item => new { item.Id, item.Kind, item.FileName, item.Length, item.Sha256, item.UploadedBy, item.CreatedAt }).ToListAsync(ct);
        var fileIds = files.ConvertAll(item => item.Id);
        var downloads = await db.Set<FileDownloadLog>().AsNoTracking().Where(item => fileIds.Contains(item.FileId)).OrderBy(item => item.DownloadedAt).ToListAsync(ct);
        var events = chain is null ? [] : await (from item in db.Set<ChainEvent>().AsNoTracking()
            where item.DeploymentId == draft.DeploymentId && item.OrderId == chain.OrderId
            join block in db.Set<ChainBlock>().AsNoTracking() on new { item.DeploymentId, Number = item.BlockNumber } equals new { block.DeploymentId, block.Number } into blocks
            from block in blocks.DefaultIfEmpty()
            orderby item.BlockNumber, item.LogIndex
            select new DossierEvent(item.Name, item.BlockNumber, item.TransactionHash, block == null ? null : (long?)block.Timestamp)).ToListAsync(ct);
        var addenda = await db.Set<OrderAddendum>().AsNoTracking().Where(item => item.RootDraftId == room.Id).OrderBy(item => item.CreatedAt).ToListAsync(ct);
        var now = clock.GetUtcNow();
        var messages = await db.Set<ChatMessage>().AsNoTracking().Where(item => item.DraftId == room.Id).GroupBy(_ => 1)
            .Select(group => new { All = group.Count(), Requests = group.Count(item => item.Kind == ChatKinds.EvidenceRequest) }).SingleOrDefaultAsync(ct);
        var job = await db.Set<JobPost>().AsNoTracking().Where(item => item.DraftId == id).Select(item => item.Title).FirstOrDefaultAsync(ct);
        return new DisputeDossier(room.State, draft.Description, draft.AcceptanceCriteria, draft.Category, draft.ProductType, draft.AmountWei,
            draft.DeliveryDeadline, draft.ReviewWindow, chain?.ReviewDeadline, chain?.DeliveryHash, draft.StandardTermsVersion, draft.TermsHash, job,
            await DisputeAsync(id, ct),
            files.ConvertAll(item => new DossierFile(item.Id, item.Kind, item.FileName, item.Length, item.Sha256, RoleOf(item.UploadedBy), item.CreatedAt,
                item.Kind == "product" && chain?.DeliveryHash is { } hash ? string.Equals(hash, item.Sha256, StringComparison.OrdinalIgnoreCase) : null)),
            downloads.ConvertAll(item => { var file = files.Find(entry => entry.Id == item.FileId)!; return new DossierDownload(file.FileName, file.Kind, item.Role, item.DownloadedAt); }),
            events,
            addenda.ConvertAll(item => new DossierAddendum(item.ProposerRole, item.AmountWei, item.Description, item.AcceptanceCriteria, item.DeliveryDays,
                AddendumRules.Status(item, now), item.CreatedAt)),
            messages?.All ?? 0, messages?.Requests ?? 0);
    }

    private async Task<DisputeView?> DisputeAsync(Guid id, CancellationToken ct)
    {
        var dispute = await db.Set<DisputeCase>().AsNoTracking().SingleOrDefaultAsync(item => item.DraftId == id, ct);
        if (dispute is null) return null;
        var view = ToView(dispute);
        if (dispute.RulingSellerShareBps is not { } bps) return view;
        var paid = await (from draft in db.Set<OrderDraft>().AsNoTracking()
                          where draft.Id == id
                          join chain in db.Set<ChainOrder>().AsNoTracking()
                              on new { draft.DeploymentId, draft.Buyer, draft.ClientReference } equals new { chain.DeploymentId, chain.Buyer, chain.ClientReference }
                          where chain.State == "Resolved"
                          select new { chain.AmountWei, chain.SellerNetWei, chain.PlatformFeeWei }).SingleOrDefaultAsync(ct);
        return paid is null ? view : view with { RulingMatchesChain = DisputeRules.PaidShareIs(paid.AmountWei, paid.SellerNetWei, paid.PlatformFeeWei, bps) };
    }

    // Gives the message its place in the room under the room's lock, together with any record that must exist with it.
    private async Task AppendAsync(Room room, ChatMessage message, object? with, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "chat:" + room.Id, ct);
        var last = await db.Set<ChatMessage>().Where(item => item.DraftId == room.Id).OrderByDescending(item => item.Seq)
            .Select(item => new { item.Seq, item.ChainBlock }).FirstOrDefaultAsync(ct);
        var synced = await db.Set<ChainDeployment>().AsNoTracking().Where(item => item.Id == room.DeploymentId).Select(item => item.LastBlock).SingleAsync(ct);
        message.DraftId = room.Id;
        message.Seq = (last?.Seq ?? 0) + 1;
        message.ChainBlock = Math.Max(last?.ChainBlock ?? 0, synced);
        message.CreatedAt = clock.GetUtcNow();
        db.Add(message);
        if (with is not null) db.Add(with);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
        await transaction.CommitAsync(ct);
    }

    public async Task MarkReadAsync(Guid userId, Guid id, long seq, CancellationToken ct)
    {
        var roomId = (await RoomAsync(userId, id, ct)).Id;
        var latest = await db.Set<ChatMessage>().AsNoTracking().Where(item => item.DraftId == roomId).OrderByDescending(item => item.Seq).Select(item => item.Seq).FirstOrDefaultAsync(ct);
        var target = Math.Min(seq, latest);
        if (target <= 0) return;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, $"chat-read:{roomId}:{userId}", ct);
        var state = await db.Set<ChatReadState>().SingleOrDefaultAsync(item => item.DraftId == roomId && item.UserId == userId, ct);
        if (state is null) db.Add(new ChatReadState { DraftId = roomId, UserId = userId, LastReadSeq = target });
        else if (state.LastReadSeq < target) state.LastReadSeq = target;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<ChatUnreadView>> UnreadAsync(Guid userId, CancellationToken ct)
    {
        var address = await AddressAsync(userId, ct);
        var reads = db.Set<ChatReadState>().AsNoTracking().Where(item => item.UserId == userId);
        return await (from message in db.Set<ChatMessage>().AsNoTracking()
                      join draft in db.Set<OrderDraft>().AsNoTracking() on message.DraftId equals draft.Id
                      where message.SenderUserId != userId
                          && (draft.Buyer == address || draft.Seller == address
                              || (draft.Arbiter == address && db.Set<OrderDraft>().Any(member => (member.Id == draft.Id || member.ParentDraftId == draft.Id)
                                  && db.Set<ChainOrder>().Any(order => order.DeploymentId == member.DeploymentId
                                      && order.Buyer == member.Buyer && order.ClientReference == member.ClientReference && order.State == "Disputed"))))
                          && message.Seq > (reads.Where(item => item.DraftId == draft.Id).Select(item => (long?)item.LastReadSeq).FirstOrDefault() ?? 0)
                      group message by message.DraftId into items
                      select new ChatUnreadView(items.Key, items.Count())).ToListAsync(ct);
    }

    // An order from an earlier chain stays readable, but nothing can happen on it any more.
    private async Task<bool> ArchivedAsync(Room room, CancellationToken ct)
    {
        if (!settings.Enabled) return false;
        try { return (await manifests.ReadAsync(ct)).DeploymentId != room.DeploymentId; }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or JsonException) { return false; }
    }

    private static ChatMessageView ToView(ChatMessage item, Guid userId, ChatFileView? file) =>
        new(item.Seq, item.SenderRole, item.SenderUserId == userId, item.Text, file, item.ChainBlock, item.CreatedAt, item.Kind, item.RequestedFrom, item.DueAt);

    private static DisputeView ToView(DisputeCase item) => new(item.OpenedByRole, item.Reason,
        DisputeRules.Reasons.TryGetValue(item.Reason, out var label) ? label : "Không ghi lý do", item.Detail, item.CreatedAt,
        item.RulingSellerShareBps, item.RulingText, item.RuledAt);
}
