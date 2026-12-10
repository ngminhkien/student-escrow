using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Jobs;
using StudentEscrow.Application.Orders;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Jobs;
using StudentEscrow.Domain.Kyc;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Domain.Wallets;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Payments;
using StudentEscrow.Infrastructure.Persistence;
using StudentEscrow.Infrastructure.Wallets;

namespace StudentEscrow.Infrastructure.Jobs;

// Requests and offers (plan 4.2). Picking an offer creates the OrderDraft; from there the existing escrow flow takes over.
public sealed class JobService(StudentEscrowDbContext db, IOrderService orders, RoleSettings roles, JobSettings settings,
    TimeProvider clock, IChainGateway? chain = null)
{
    private static ApplicationError Missing() => new("JOB_NOT_FOUND", "Không tìm thấy yêu cầu.", 404);

    public async Task<JobResponse> CreateAsync(Guid userId, CreateJobRequest request, CancellationToken ct)
    {
        var (unit, productType, category) = JobRules.Validate(request, settings);
        await RequireParticipantAsync(userId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "job-buyer:" + userId, ct);
        await ExpireAsync(ct);
        if (await db.Set<JobPost>().CountAsync(post => post.BuyerUserId == userId && post.Status == JobStatus.Open, ct) >= JobLimits.MaxOpenPosts)
            throw new ApplicationError("TOO_MANY_OPEN_JOBS", $"Bạn đang có {JobLimits.MaxOpenPosts} yêu cầu mở. Đóng bớt rồi đăng tiếp.", 409);
        var now = clock.GetUtcNow();
        var post = new JobPost { Id = Guid.NewGuid(), BuyerUserId = userId, Title = request.Title.Trim(), Description = request.Description.Trim(),
            AcceptanceCriteria = request.AcceptanceCriteria.Trim(), ProductType = productType, Category = category, BudgetVnd = request.BudgetVnd,
            Duration = request.Duration, ReviewDuration = request.ReviewDuration, DurationUnit = unit, Status = JobStatus.Open,
            CreatedAt = now, ExpiresAt = now.AddMinutes(settings.OpenMinutes) };
        db.Add(post);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await GetAsync(userId, post.Id, ct);
    }

    // The marketplace: open requests, newest first.
    public async Task<IReadOnlyList<JobResponse>> SearchAsync(Guid userId, JobQuery query, CancellationToken ct)
    {
        await ExpireAsync(ct);
        var posts = db.Set<JobPost>().AsNoTracking().Where(post => post.Status == JobStatus.Open);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var text = query.Search.Trim();
            posts = posts.Where(post => post.Title.Contains(text) || post.Description.Contains(text));
        }
        if (!string.IsNullOrWhiteSpace(query.ProductType))
        {
            var type = ProductTypes.Normalize(query.ProductType);
            posts = posts.Where(post => post.ProductType == type);
        }
        if (query.MaxBudgetVnd is { } max) posts = posts.Where(post => post.BudgetVnd == null || post.BudgetVnd <= max);
        var page = await posts.OrderByDescending(post => post.CreatedAt).Skip(Math.Max(0, query.Skip)).Take(JobLimits.PageSize).ToListAsync(ct);
        return await ResponsesAsync(userId, page, ct);
    }

    // The Buyer's own requests, every status.
    public async Task<IReadOnlyList<JobResponse>> MineAsync(Guid userId, int skip, CancellationToken ct)
    {
        await ExpireAsync(ct);
        var page = await db.Set<JobPost>().AsNoTracking().Where(post => post.BuyerUserId == userId)
            .OrderByDescending(post => post.CreatedAt).Skip(Math.Max(0, skip)).Take(JobLimits.PageSize).ToListAsync(ct);
        return await ResponsesAsync(userId, page, ct);
    }

    // The offers this Seller sent, with the request they belong to.
    public async Task<IReadOnlyList<OfferResponse>> MyOffersAsync(Guid userId, int skip, CancellationToken ct)
    {
        await ExpireAsync(ct);
        var rows = await (from offer in db.Set<JobOffer>().AsNoTracking()
                          join post in db.Set<JobPost>().AsNoTracking() on offer.JobPostId equals post.Id
                          where offer.SellerUserId == userId
                          orderby offer.UpdatedAt descending
                          select new { offer, post }).Skip(Math.Max(0, skip)).Take(JobLimits.PageSize).ToListAsync(ct);
        var names = await NamesAsync(rows.Select(row => row.offer.SellerUserId), ct);
        return rows.ConvertAll(row => ToResponse(row.offer, row.post, names));
    }

    public async Task<JobResponse> GetAsync(Guid userId, Guid id, CancellationToken ct)
    {
        await ExpireAsync(ct);
        var post = await db.Set<JobPost>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct) ?? throw Missing();
        // A request that is no longer open stays visible only to the people involved in it.
        if (post.Status != JobStatus.Open && post.BuyerUserId != userId
            && !await db.Set<JobOffer>().AnyAsync(offer => offer.JobPostId == id && offer.SellerUserId == userId, ct))
            throw Missing();
        return (await ResponsesAsync(userId, [post], ct))[0];
    }

    public async Task<JobResponse> CloseAsync(Guid userId, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "job:" + id, ct);
        await ExpireAsync(ct);
        var post = await db.Set<JobPost>().SingleOrDefaultAsync(item => item.Id == id && item.BuyerUserId == userId, ct) ?? throw Missing();
        if (post.Status != JobStatus.Open) throw NotOpen(post);
        post.Status = JobStatus.Closed;
        post.ClosedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await CloseOffersAsync(ct);
        await transaction.CommitAsync(ct);
        return await GetAsync(userId, id, ct);
    }

    // Sends or changes the caller's offer.
    public async Task<JobResponse> SubmitOfferAsync(Guid userId, Guid id, SubmitOfferRequest request, CancellationToken ct)
    {
        await RequireParticipantAsync(userId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "job:" + id, ct);
        await ExpireAsync(ct);
        var post = await db.Set<JobPost>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct) ?? throw Missing();
        if (post.BuyerUserId == userId) throw new ApplicationError("OWN_JOB", "Bạn không thể gửi đề xuất cho yêu cầu của chính mình.", 409);
        if (post.Status != JobStatus.Open) throw NotOpen(post);
        JobRules.Validate(request, post.DurationUnit);
        var now = clock.GetUtcNow();
        var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(item => item.JobPostId == id && item.SellerUserId == userId, ct);
        if (offer is null)
        {
            offer = new JobOffer { Id = Guid.NewGuid(), JobPostId = id, SellerUserId = userId, CreatedAt = now };
            db.Add(offer);
        }
        else if (offer.Status is not (OfferStatus.Pending or OfferStatus.Withdrawn))
            throw new ApplicationError("OFFER_LOCKED", "Đề xuất này không còn sửa được.", 409);
        offer.PriceVnd = request.PriceVnd;
        offer.Duration = request.Duration;
        offer.Message = request.Message?.Trim() ?? "";
        offer.Status = OfferStatus.Pending;
        offer.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await GetAsync(userId, id, ct);
    }

    public async Task<JobResponse> WithdrawOfferAsync(Guid userId, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "job:" + id, ct);
        await ExpireAsync(ct);
        var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(item => item.JobPostId == id && item.SellerUserId == userId, ct)
            ?? throw new ApplicationError("OFFER_NOT_FOUND", "Bạn chưa gửi đề xuất cho yêu cầu này.", 404);
        if (offer.Status != OfferStatus.Pending) throw new ApplicationError("OFFER_LOCKED", "Đề xuất này không còn rút được.", 409);
        offer.Status = OfferStatus.Withdrawn;
        offer.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await GetAsync(userId, id, ct);
    }

    // The Buyer picks an offer: the order is drafted with the offer's price and time, the other offers close.
    public async Task<JobResponse> AcceptOfferAsync(Guid userId, Guid id, Guid offerId, AcceptOfferRequest request, CancellationToken ct)
    {
        if (request.AcceptedTermsVersion != StandardTerms.Current.Version)
            throw new ApplicationError("TERMS_NOT_ACCEPTED", "Bạn cần đọc và đồng ý với điều khoản giao dịch hiện hành.", 400);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "job:" + id, ct);
        await ExpireAsync(ct);
        var post = await db.Set<JobPost>().SingleOrDefaultAsync(item => item.Id == id && item.BuyerUserId == userId, ct) ?? throw Missing();
        if (post.Status != JobStatus.Open) throw NotOpen(post);
        var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(item => item.Id == offerId && item.JobPostId == id, ct)
            ?? throw new ApplicationError("OFFER_NOT_FOUND", "Không tìm thấy đề xuất.", 404);
        if (offer.Status != OfferStatus.Pending) throw new ApplicationError("OFFER_LOCKED", "Seller đã rút đề xuất này.", 409);
        if (offer.PriceVnd != request.PriceVnd || offer.Duration != request.Duration)
            throw new ApplicationError("OFFER_CHANGED", "Seller vừa sửa đề xuất. Xem lại giá và thời gian rồi chọn lại.", 409);
        if (!await db.WalletLinks.AsNoTracking().AnyAsync(link => link.UserId == offer.SellerUserId, ct))
            throw new ApplicationError("SELLER_UNAVAILABLE", "Seller không còn ví liên kết.", 409);

        var unit = JobUnits.Seconds(post.DurationUnit);
        var start = await NowOnChainAsync(ct);
        var draft = await orders.PrepareJobAsync(userId, offer.SellerUserId, new JobDraftTerms(
            ExchangeRate.Format(ExchangeRate.VndToWei(offer.PriceVnd)), post.Title + "\n\n" + post.Description, post.AcceptanceCriteria,
            post.ProductType, post.Category, start + offer.Duration * unit, post.ReviewDuration * unit), ct);
        var now = clock.GetUtcNow();
        post.Status = JobStatus.Assigned;
        post.ClosedAt = now;
        post.DraftId = draft.Id;
        offer.Status = OfferStatus.Accepted;
        offer.DraftId = draft.Id;
        offer.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await CloseOffersAsync(ct);
        await transaction.CommitAsync(ct);
        return await GetAsync(userId, id, ct);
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

    // The Admin is the Arbiter and the contract forbids an Arbiter from being a party; the Accountant holds platform money.
    private async Task<WalletLink> RequireParticipantAsync(Guid userId, CancellationToken ct)
    {
        var accountant = roles.AccountantEmail.Trim().ToUpperInvariant();
        if (accountant.Length > 0 && await db.Users.AsNoTracking().AnyAsync(user => user.Id == userId && user.NormalizedEmail == accountant, ct))
            throw new ApplicationError("ACCOUNTANT_NOT_ALLOWED", "Tài khoản Kế toán không tham gia sàn giao dịch.", 403);
        var wallet = await db.WalletLinks.AsNoTracking().SingleOrDefaultAsync(link => link.UserId == userId, ct)
            ?? throw new ApplicationError("WALLET_REQUIRED", "Liên kết ví trước khi dùng sàn giao dịch.", 409);
        if (await db.Set<ChainArbiter>().AsNoTracking().AnyAsync(arbiter => arbiter.Address == wallet.Address && arbiter.Approved, ct))
            throw new ApplicationError("ARBITER_NOT_ALLOWED", "Arbiter không đăng yêu cầu hay gửi đề xuất, vì Arbiter không được là một bên của đơn.", 403);
        return wallet;
    }

    // Requests past their open period expire on the next read or write; there is no timer to miss.
    private async Task ExpireAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (await db.Set<JobPost>().Where(post => post.Status == JobStatus.Open && post.ExpiresAt <= now)
                .ExecuteUpdateAsync(set => set.SetProperty(post => post.Status, JobStatus.Expired).SetProperty(post => post.ClosedAt, now), ct) > 0)
            await CloseOffersAsync(ct);
    }

    private Task<int> CloseOffersAsync(CancellationToken ct) =>
        db.Set<JobOffer>().Where(offer => offer.Status == OfferStatus.Pending
                && db.Set<JobPost>().Any(post => post.Id == offer.JobPostId && post.Status != JobStatus.Open))
            .ExecuteUpdateAsync(set => set.SetProperty(offer => offer.Status, OfferStatus.Closed), ct);

    private static ApplicationError NotOpen(JobPost post) => new("JOB_NOT_OPEN", post.Status switch
    {
        JobStatus.Assigned => "Yêu cầu đã chọn được Seller.",
        JobStatus.Expired => "Yêu cầu đã hết hạn nhận đề xuất.",
        JobStatus.Hidden => "Yêu cầu đã bị Admin ẩn vì vi phạm quy định.",
        _ => "Yêu cầu đã đóng."
    }, 409);

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(user => list.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.FullName, ct);
    }

    private async Task<IReadOnlyList<JobResponse>> ResponsesAsync(Guid userId, IReadOnlyList<JobPost> posts, CancellationToken ct)
    {
        if (posts.Count == 0) return [];
        var ids = posts.Select(post => post.Id).ToList();
        var counts = await db.Set<JobOffer>().AsNoTracking()
            .Where(offer => ids.Contains(offer.JobPostId) && offer.Status != OfferStatus.Withdrawn)
            .GroupBy(offer => offer.JobPostId).Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Count, ct);
        var owned = posts.Where(post => post.BuyerUserId == userId).Select(post => post.Id).ToList();
        // The Buyer sees every offer on its own requests; anyone else sees only their own.
        var visible = await db.Set<JobOffer>().AsNoTracking()
            .Where(offer => ids.Contains(offer.JobPostId) && (offer.SellerUserId == userId || (owned.Contains(offer.JobPostId) && offer.Status != OfferStatus.Withdrawn)))
            .OrderBy(offer => offer.PriceVnd).ThenBy(offer => offer.CreatedAt).ToListAsync(ct);
        var names = await NamesAsync(posts.Select(post => post.BuyerUserId).Concat(visible.Select(offer => offer.SellerUserId)), ct);
        return posts.Select(post =>
        {
            var mine = post.BuyerUserId == userId;
            var offers = visible.Where(offer => offer.JobPostId == post.Id).Select(offer => ToResponse(offer, post, names)).ToList();
            // Anyone but the Buyer sees at most their own offer.
            var myOffer = mine ? null : offers.FirstOrDefault();
            // The order link goes only to its two parties.
            var draftId = mine || myOffer?.Status == OfferStatus.Accepted ? post.DraftId : null;
            return new JobResponse(post.Id, post.Title, post.Description, post.AcceptanceCriteria, post.ProductType, post.Category,
                post.BudgetVnd, post.Duration, post.ReviewDuration, post.DurationUnit, post.Status, post.CreatedAt, post.ExpiresAt,
                names.GetValueOrDefault(post.BuyerUserId, ""), mine, counts.GetValueOrDefault(post.Id), myOffer, draftId, offers);
        }).ToList();
    }

    // Only the Buyer of the request sees the profiles of the Sellers who offered on it.
    public async Task<SellerProfileResponse> SellerProfileAsync(Guid userId, Guid id, Guid offerId, CancellationToken ct)
    {
        var post = await db.Set<JobPost>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct) ?? throw Missing();
        if (post.BuyerUserId != userId) throw Missing();
        var sellerId = await db.Set<JobOffer>().AsNoTracking().Where(item => item.Id == offerId && item.JobPostId == id).Select(item => (Guid?)item.SellerUserId)
            .SingleOrDefaultAsync(ct) ?? throw new ApplicationError("OFFER_NOT_FOUND", "Không tìm thấy đề xuất.", 404);
        var user = await db.Users.AsNoTracking().Where(item => item.Id == sellerId).Select(item => new { item.FullName, item.CreatedAt }).SingleAsync(ct);
        var verified = await db.KycSubmissions.AsNoTracking().AnyAsync(item => item.UserId == sellerId && item.Status == KycStatus.Verified, ct);
        var address = await db.WalletLinks.AsNoTracking().Where(item => item.UserId == sellerId).Select(item => item.Address).SingleOrDefaultAsync(ct);
        var rows = address is null ? [] : await (from draft in db.Set<OrderDraft>().AsNoTracking()
                                                 join order in db.Set<ChainOrder>().AsNoTracking()
                                                     on new { draft.DeploymentId, draft.Buyer, draft.ClientReference } equals new { order.DeploymentId, order.Buyer, order.ClientReference }
                                                 where draft.Seller == address && !draft.IsWithdrawal && order.TermsHash == draft.TermsHash
                                                 select new { order.State, Disputed = db.Set<DisputeCase>().Any(item => item.DraftId == draft.Id), draft.AmountWei,
                                                     draft.Category, draft.ProductType, draft.CreatedAt }).ToListAsync(ct);
        return SellerStats.Build(user.FullName, user.CreatedAt, verified,
            rows.ConvertAll(row => (row.State, row.Disputed, row.AmountWei, (string?)row.Category, (string?)row.ProductType, row.CreatedAt)));
    }

    private static OfferResponse ToResponse(JobOffer offer, JobPost post, IReadOnlyDictionary<Guid, string> names) =>
        new(offer.Id, post.Id, post.Title, post.Status, names.GetValueOrDefault(offer.SellerUserId, ""), offer.PriceVnd, offer.Duration,
            post.DurationUnit, offer.Message, offer.Status, JobRules.OverBudget(offer.PriceVnd, post.BudgetVnd),
            offer.CreatedAt, offer.UpdatedAt, offer.DraftId);
}
