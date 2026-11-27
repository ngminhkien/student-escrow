using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;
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
        return new ChatPage(room.Role, room.State, room.CanSend, latest,
            rows.ConvertAll(item => ToView(item, userId, files.Find(file => file.Id == item.FileId))), await EventsAsync(room, ct),
            addenda.ConvertAll(item => AddendumRules.ToView(item, userId, room.Role, now)));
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
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "chat:" + room.Id, ct);
        var last = await db.Set<ChatMessage>().Where(item => item.DraftId == room.Id).OrderByDescending(item => item.Seq)
            .Select(item => new { item.Seq, item.ChainBlock }).FirstOrDefaultAsync(ct);
        var synced = await db.Set<ChainDeployment>().AsNoTracking().Where(item => item.Id == room.DeploymentId).Select(item => item.LastBlock).SingleAsync(ct);
        var message = new ChatMessage { DraftId = room.Id, Seq = (last?.Seq ?? 0) + 1, SenderUserId = userId, SenderRole = room.Role, Text = text, FileId = file?.Id,
            ChainBlock = Math.Max(last?.ChainBlock ?? 0, synced), CreatedAt = clock.GetUtcNow() };
        db.Add(message);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToView(message, userId, file);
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
        new(item.Seq, item.SenderRole, item.SenderUserId == userId, item.Text, file, item.ChainBlock, item.CreatedAt);
}
