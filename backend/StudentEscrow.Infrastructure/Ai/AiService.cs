using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Ai;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Domain.Jobs;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Ai;

// GĐ 13. Builds each prompt from the work only, runs it through PrivacyFilter, and reads back a suggestion that a person then checks.
// The Admin role is read from the contract; this seam lets tests stand in for it.
public interface IAdminGate
{
    Task RequireAdminAsync(Guid userId, CancellationToken ct);
}

public sealed class ChainAdminGate(CustodialChainService custody) : IAdminGate
{
    public Task RequireAdminAsync(Guid userId, CancellationToken ct) => custody.RequireAdminAsync(userId, ct);
}

public sealed class AiService(StudentEscrowDbContext db, IAiClient ai, AiSettings settings, ChatService chat, IAdminGate admins, TimeProvider clock)
{
    // A summary is reused until the conversation or the order changes, so re-opening the panel does not spend free quota.
    private static readonly ConcurrentDictionary<string, DisputeSummary> Summaries = new();

    public AiStatusResponse Status() => new(settings.Ready, "Google Gemini");

    private void RequireReady()
    {
        if (!settings.Ready) throw new ApplicationError("AI_DISABLED", "Tính năng AI chưa bật hoặc chưa có khoá API.", 503);
    }

    private async Task<PrivacyFilter> FilterAsync(IEnumerable<(Guid UserId, string Label)> people, CancellationToken ct)
    {
        var ids = people.Select(item => item.UserId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(user => ids.Contains(user.Id)).Select(user => new { user.Id, user.FullName, user.Email }).ToListAsync(ct);
        var kyc = await db.KycSubmissions.AsNoTracking().Where(item => ids.Contains(item.UserId)).Select(item => new { item.UserId, item.FullName }).ToListAsync(ct);
        string Label(Guid id) => people.First(item => item.UserId == id).Label;
        return new PrivacyFilter(users.SelectMany(user => new[] { ((string?)user.FullName, Label(user.Id)), (user.Email, Label(user.Id)) })
            .Concat(kyc.Select(item => ((string?)item.FullName, Label(item.UserId)))));
    }

    public async Task<CriteriaSuggestion> SuggestCriteriaAsync(Guid userId, SuggestCriteriaRequest request, CancellationToken ct)
    {
        RequireReady();
        if (string.IsNullOrWhiteSpace(request.Title)) throw new ApplicationError("INVALID_REQUEST", "Nhập tiêu đề hoặc nội dung công việc trước.", 400);
        var filter = await FilterAsync([(userId, "Buyer")], ct);
        var (system, prompt) = AiPrompts.Criteria(request, filter);
        return AiPrompts.ReadCriteria(await ai.GenerateJsonAsync(system, prompt, ct));
    }

    public async Task<DisputeSummary> DisputeSummaryAsync(Guid userId, Guid id, bool refresh, CancellationToken ct)
    {
        RequireReady();
        // Same gate as the dossier: only this order's Arbiter, and only once a dispute exists.
        var dossier = await chat.DossierAsync(userId, id, ct);
        var draft = await db.Set<OrderDraft>().AsNoTracking().SingleAsync(item => item.Id == id, ct);
        var roomId = draft.ParentDraftId ?? draft.Id;
        var messages = await db.Set<ChatMessage>().AsNoTracking().Where(item => item.DraftId == roomId).OrderByDescending(item => item.Seq)
            .Take(AiPrompts.MaxMessages).Select(item => new { item.Seq, item.SenderRole, item.Text, item.SenderUserId }).ToListAsync(ct);
        var key = $"{id}|{dossier.State}|{messages.FirstOrDefault()?.Seq ?? 0}|{dossier.Dispute?.Detail?.Length ?? 0}";
        if (!refresh && Summaries.TryGetValue(key, out var cached)) return cached;
        var parties = await db.WalletLinks.AsNoTracking().Where(link => link.Address == draft.Buyer || link.Address == draft.Seller || link.Address == draft.Arbiter)
            .Select(link => new { link.UserId, link.Address }).ToListAsync(ct);
        var filter = await FilterAsync(parties.Select(item => (item.UserId,
            item.Address == draft.Buyer ? "Buyer" : item.Address == draft.Seller ? "Seller" : "Arbiter")), ct);
        var amendments = await db.Set<ContractAmendment>().AsNoTracking().Where(item => item.DraftId == id && item.Status == ContractRules.Accepted)
            .OrderBy(item => item.Number).Select(item => new { item.Number, item.Title, item.Content }).ToListAsync(ct);
        var previews = await db.Set<PreviewRound>().AsNoTracking().Where(item => item.DraftId == id).OrderBy(item => item.Round)
            .Select(item => new { item.Round, item.Status, item.Note, item.BuyerNote }).ToListAsync(ct);
        messages.Reverse();
        var facts = new DisputeFacts(filter.Clean(dossier.Description, 3000), filter.Clean(dossier.AcceptanceCriteria, 2000), dossier.ProductType, dossier.State,
            dossier.Dispute?.OpenedByRole, dossier.Dispute?.ReasonLabel, filter.Clean(dossier.Dispute?.Detail, 2000),
            amendments.ConvertAll(item => $"Phụ lục {item.Number}: {filter.Clean(item.Title, 200)} - {filter.Clean(item.Content, 1000)}"),
            previews.ConvertAll(item => $"Vòng {item.Round} ({item.Status}): Seller ghi \"{filter.Clean(item.Note, 300)}\"; Buyer ghi \"{filter.Clean(item.BuyerNote, 300)}\""),
            // File names may carry a name or a number, so they are filtered like text; the content is never sent.
            dossier.Files.Select(item => $"{item.UploadedByRole} tải lên {item.Kind}: {filter.Clean(item.FileName, 150)}" +
                (item.MatchesDeliveryHash is { } match ? (match ? " (khớp hash bàn giao trên chain)" : " (không khớp hash bàn giao)") : "")).ToList(),
            dossier.Events.Select(item => item.Name).ToList(),
            messages.Where(item => !string.IsNullOrWhiteSpace(item.Text))
                .Select(item => (item.SenderRole == "System" ? "Hệ thống" : item.SenderRole, filter.Clean(item.Text, 600))).ToList());
        var (system, prompt) = AiPrompts.Dispute(facts);
        var summary = AiPrompts.ReadDispute(await ai.GenerateJsonAsync(system, prompt, ct), clock.GetUtcNow());
        Summaries[key] = summary;
        return summary;
    }

    // Admin only. Checks the newest open requests; flags are advice, the Admin decides whether to hide.
    public async Task<ModerationResult> ModerateJobsAsync(Guid userId, CancellationToken ct)
    {
        await admins.RequireAdminAsync(userId, ct);
        RequireReady();
        var posts = await db.Set<JobPost>().AsNoTracking().Where(post => post.Status == JobStatus.Open).OrderByDescending(post => post.CreatedAt)
            .Take(AiPrompts.MaxPosts).Select(post => new { post.Id, post.BuyerUserId, post.Title, post.Description, post.AcceptanceCriteria }).ToListAsync(ct);
        if (posts.Count == 0) return new(0, [], "Không có yêu cầu đang mở.");
        var filter = await FilterAsync(posts.Select(post => (post.BuyerUserId, "Người đăng")), ct);
        var (system, prompt) = AiPrompts.Moderation(posts.ConvertAll(post => (post.Title, post.Description, post.AcceptanceCriteria)), filter);
        var verdicts = AiPrompts.ReadModeration(await ai.GenerateJsonAsync(system, prompt, ct), posts.Count);
        var flags = verdicts.Where(item => item.Flagged).Select(item => new ModerationFlag(posts[item.Index - 1].Id, posts[item.Index - 1].Title, true,
            item.Category, item.Reason)).ToList();
        return new(posts.Count, flags, "Kết quả do AI đánh giá, chỉ để Admin tham khảo trước khi ẩn bài.");
    }

    // Plan 6: the Admin hides a request that breaks the rules. Pending offers close with it.
    public async Task HideJobAsync(Guid userId, Guid jobId, CancellationToken ct)
    {
        await admins.RequireAdminAsync(userId, ct);
        var post = await db.Set<JobPost>().SingleOrDefaultAsync(item => item.Id == jobId, ct)
            ?? throw new ApplicationError("JOB_NOT_FOUND", "Không tìm thấy yêu cầu.", 404);
        if (post.Status != JobStatus.Open) throw new ApplicationError("JOB_NOT_OPEN", "Chỉ ẩn được yêu cầu đang mở.", 409);
        post.Status = JobStatus.Hidden;
        post.ClosedAt = clock.GetUtcNow();
        await db.Set<JobOffer>().Where(offer => offer.JobPostId == jobId && offer.Status == OfferStatus.Pending)
            .ExecuteUpdateAsync(set => set.SetProperty(offer => offer.Status, OfferStatus.Closed), ct);
        await db.SaveChangesAsync(ct);
    }
}
