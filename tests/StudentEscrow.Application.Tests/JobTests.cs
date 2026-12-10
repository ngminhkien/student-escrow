using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Jobs;
using StudentEscrow.Application.Orders;
using StudentEscrow.Domain.Jobs;
using StudentEscrow.Domain.Kyc;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Domain.Users;
using StudentEscrow.Domain.Wallets;
using StudentEscrow.Infrastructure.Jobs;
using StudentEscrow.Infrastructure.Payments;
using StudentEscrow.Infrastructure.Persistence;
using Xunit;

namespace StudentEscrow.Application.Tests;

// Requests and offers on the marketplace (plan 4.2).
public sealed class JobRuleTests
{
    private static CreateJobRequest Job(int duration = 7, string? unit = null, long? budget = 500_000) => new()
    {
        Title = "Báo cáo", Description = "Viết báo cáo", AcceptanceCriteria = "Đủ 10 trang", Category = "documents",
        ProductType = "document", BudgetVnd = budget, Duration = duration, ReviewDuration = 3, DurationUnit = unit
    };
    private static string Code(Action action) => Assert.Throws<ApplicationError>(action).Code;

    [Fact]
    public void PricesAreWholeHundredsWithinTheLimits()
    {
        JobRules.Price(1_000, "Giá");
        JobRules.Price(10_000_000, "Giá");
        Assert.Equal("INVALID_PRICE", Code(() => JobRules.Price(1_050, "Giá")));
        Assert.Equal("INVALID_PRICE", Code(() => JobRules.Price(900, "Giá")));
        Assert.Equal("INVALID_PRICE", Code(() => JobRules.Price(10_000_100, "Giá")));
        Assert.Equal("INVALID_PRICE", Code(() => JobRules.Validate(Job(budget: 1_234), new JobSettings())));
    }

    [Fact]
    public void MinutesAreOnlyForTrying()
    {
        Assert.Equal("days", JobRules.Validate(Job(), new JobSettings()).Unit);
        Assert.Equal("INVALID_DURATION_UNIT", Code(() => JobRules.Validate(Job(unit: "minutes"), new JobSettings())));
        Assert.Equal("minutes", JobRules.Validate(Job(duration: 120, unit: "minutes"), new JobSettings { AllowMinutes = true }).Unit);
        Assert.Equal("INVALID_DURATION", Code(() => JobRules.Validate(Job(duration: 91), new JobSettings())));
        Assert.Equal("INVALID_DURATION", Code(() => JobRules.Validate(Job(duration: 0), new JobSettings())));
        Assert.Equal(60, JobUnits.Seconds("minutes"));
        Assert.Equal(86_400, JobUnits.Seconds("days"));
    }

    [Fact]
    public void TheBudgetOnlyFlagsAnOffer()
    {
        Assert.True(JobRules.OverBudget(600_000, 500_000));
        Assert.False(JobRules.OverBudget(500_000, 500_000));
        Assert.False(JobRules.OverBudget(9_000_000, null));
        Assert.Equal("INVALID_PRODUCT_TYPE", Code(() => JobRules.Validate(new CreateJobRequest
        {
            Title = "x", Description = "x", AcceptanceCriteria = "x", Category = "other", ProductType = "video", Duration = 1, ReviewDuration = 1
        }, new JobSettings())));
    }
}

[Collection("Sql")]
public sealed class JobSqlTests
{
    private static StudentEscrowDbContext Database() => new(new DbContextOptionsBuilder<StudentEscrowDbContext>()
        .UseSqlServer(Environment.GetEnvironmentVariable("STUDENT_ESCROW_SQL_TEST_CONNECTION")).Options);
    private static string Address() => "0x" + Guid.NewGuid().ToString("N") + "00000000";
    private static string Hash() => "0x" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // Stands in for OrderService, which needs a live deployment; it records the terms and adds a plain draft.
    private sealed class Orders(StudentEscrowDbContext db, Guid deployment) : IOrderService
    {
        public List<JobDraftTerms> Drafted { get; } = [];
        public Task<OrderDraft> PrepareJobAsync(Guid buyerUserId, Guid sellerUserId, JobDraftTerms terms, CancellationToken ct)
        {
            Drafted.Add(terms);
            var draft = new OrderDraft { Id = Guid.NewGuid(), BuyerUserId = buyerUserId, DeploymentId = deployment, Buyer = Address(), Seller = Address(),
                Arbiter = Address(), AmountWei = terms.AmountWei, ClientReference = Hash(), TermsHash = Hash(), CreatedAt = DateTimeOffset.UtcNow,
                ProductType = terms.ProductType };
            db.Add(draft);
            return Task.FromResult(draft);
        }
        public Task<OrderDraft> PrepareAddendumAsync(OrderDraft parent, AddendumDraftTerms terms, CancellationToken ct) => throw new NotSupportedException();
        public Task<OrderView> CreateAsync(Guid userId, CreateDraftRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<OrderDraft> PrepareWithdrawalAsync(Guid userId, string accountantEmail, string amountWei, string description, string acceptanceCriteria,
            long deliveryDeadline, long reviewWindow, CancellationToken ct) => throw new NotSupportedException();
        public Task<PartyLookupResponse> FindPartyAsync(Guid userId, string email, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<ArbiterResponse>> ArbitersAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<OrderView>> ListAsync(Guid userId, int skip, CancellationToken ct) => throw new NotSupportedException();
        public Task<OrderView> GetAsync(Guid userId, Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<ChainEvent>> HistoryAsync(Guid userId, Guid id, int skip, CancellationToken ct) => throw new NotSupportedException();
        public Task<FileSummary> UploadAsync(Guid userId, Guid id, string kind, string name, Stream content, CancellationToken ct) => throw new NotSupportedException();
        public Task<OrderFile> DownloadAsync(Guid userId, Guid id, Guid fileId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed record World(Guid Buyer, Guid Seller, Guid OtherSeller, Guid Unverified, Guid Arbiter, Guid Accountant, string AccountantEmail, Guid Deployment);

    private static async Task<World> WorldAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var deployment = new ChainDeployment { Id = Guid.NewGuid(), ChainId = 31337, ContractAddress = Address(), DeploymentBlock = 1,
            DeploymentBlockHash = Hash(), TransactionHash = Hash(), LastBlock = 1, LastBlockHash = Hash(), Status = "Ready" };
        var ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
        var accountantEmail = $"{Guid.NewGuid():N}@accountant.test";
        await using var db = Database();
        db.Add(deployment);
        for (var i = 0; i < ids.Length; i++)
        {
            var address = Address();
            var link = new WalletLink(Guid.NewGuid(), ids[i], address, 31337, now);
            db.Add(new User(ids[i], i == 5 ? accountantEmail : $"{Guid.NewGuid():N}@example.test", $"User {i}", "hash", now));
            db.Add(link);
            if (i is 1 or 2 or 4 or 5)
            {
                var kyc = new KycSubmission(Guid.NewGuid(), ids[i], link.Id, $"User {i}", Guid.NewGuid().ToString("N")[..12], "doc", "selfie", now);
                kyc.ApplyMockDecision(true, true, now);
                db.Add(kyc);
            }
            if (i == 4) db.Add(new ChainArbiter { DeploymentId = deployment.Id, Address = address, Approved = true });
        }
        await db.SaveChangesAsync();
        return new World(ids[0], ids[1], ids[2], ids[3], ids[4], ids[5], accountantEmail, deployment.Id);
    }

    private static (JobService Jobs, Orders Orders) Service(StudentEscrowDbContext db, World world, TimeProvider? clock = null)
    {
        var orders = new Orders(db, world.Deployment);
        return (new JobService(db, orders, new RoleSettings { AccountantEmail = world.AccountantEmail },
            new JobSettings { OpenMinutes = 30, AllowMinutes = true }, clock ?? TimeProvider.System), orders);
    }

    private static CreateJobRequest Job(long? budget = 500_000) => new()
    {
        Title = "Slide bảo vệ", Description = "20 slide tiếng Việt", AcceptanceCriteria = "Đủ 20 slide", Category = "documents",
        ProductType = "document", BudgetVnd = budget, Duration = 5, ReviewDuration = 2
    };

    private static async Task<string> FailsAsync(Func<Task> action) => (await Assert.ThrowsAsync<ApplicationError>(action)).Code;

    [SqlFact]
    public async Task TheBuyerSeesTheSellersTrackRecordFromChainStates()
    {
        var world = await WorldAsync();
        await using var db = Database();
        var (jobs, _) = Service(db, world);
        var post = await jobs.CreateAsync(world.Buyer, Job(), default);
        await jobs.SubmitOfferAsync(world.Seller, post.Id, new SubmitOfferRequest { PriceVnd = 450_000, Duration = 4 }, default);
        var offerId = (await jobs.GetAsync(world.Buyer, post.Id, default)).Offers.Single().Id;
        var links = await db.WalletLinks.AsNoTracking().Where(link => link.UserId == world.Buyer || link.UserId == world.Seller).ToListAsync();
        var (buyer, seller) = (links.Single(link => link.UserId == world.Buyer).Address, links.Single(link => link.UserId == world.Seller).Address);
        var arbiter = Address();
        var index = 0;
        foreach (var (state, withdrawal, matches, disputed) in new[] { ("Completed", false, true, false), ("Completed", false, true, false), ("Refunded", false, true, false),
                     ("Resolved", false, true, true), ("Funded", false, true, false), ("Cancelled", false, true, false), ("Completed", true, true, false), ("Completed", false, false, false) })
        {
            var draft = new OrderDraft { Id = Guid.NewGuid(), BuyerUserId = world.Buyer, DeploymentId = world.Deployment, Buyer = buyer, Seller = seller, Arbiter = arbiter,
                AmountWei = "1000", ClientReference = Hash(), TermsHash = Hash(), DeliveryDeadline = 4102444800, ReviewWindow = 60, IsWithdrawal = withdrawal,
                Category = "web", CreatedAt = DateTimeOffset.UtcNow.AddMinutes(index++) };
            db.Add(draft);
            db.Add(new ChainOrder { DeploymentId = world.Deployment, OrderId = $"p{index}{Guid.NewGuid():N}"[..20], ClientReference = draft.ClientReference, Buyer = buyer,
                Seller = seller, Arbiter = arbiter, AmountWei = "1000", TermsHash = matches ? draft.TermsHash : Hash(), DeliveryDeadline = 4102444800, ReviewWindow = 60, State = state });
            if (disputed) db.Add(new DisputeCase { Id = Guid.NewGuid(), DraftId = draft.Id, OpenedByUserId = world.Buyer, OpenedByRole = "Buyer", Reason = "other", Detail = "x", CreatedAt = DateTimeOffset.UtcNow });
        }
        await db.SaveChangesAsync();

        var profile = await jobs.SellerProfileAsync(world.Buyer, post.Id, offerId, default);
        Assert.Equal(("User 1", true), (profile.FullName, profile.KycVerified));
        // The withdrawal and the order whose terms do not match the chain are left out.
        Assert.Equal((6, 2, 1, 1, 1, 1), (profile.Orders, profile.Completed, profile.Disputed, profile.Refunded, profile.Cancelled, profile.Active));
        Assert.Equal(50, profile.CompletionPercent);
        Assert.Equal("2000", profile.CompletedVolumeWei);
        Assert.Equal(["Resolved", "Refunded", "Completed", "Completed"], profile.Recent.Select(item => item.State));
        Assert.Equal("JOB_NOT_FOUND", await FailsAsync(() => jobs.SellerProfileAsync(world.Seller, post.Id, offerId, default)));
        Assert.Equal("OFFER_NOT_FOUND", await FailsAsync(() => jobs.SellerProfileAsync(world.Buyer, post.Id, Guid.NewGuid(), default)));
    }

    [SqlFact]
    public async Task OffersArePrivateToTheBuyerAndTheirSeller()
    {
        var world = await WorldAsync();
        await using var db = Database();
        var (jobs, _) = Service(db, world);
        var post = await jobs.CreateAsync(world.Buyer, Job(), default);
        await jobs.SubmitOfferAsync(world.Seller, post.Id, new SubmitOfferRequest { PriceVnd = 450_000, Duration = 4, Message = "Làm trong 4 ngày" }, default);
        await jobs.SubmitOfferAsync(world.OtherSeller, post.Id, new SubmitOfferRequest { PriceVnd = 600_000, Duration = 3 }, default);

        var buyerView = await jobs.GetAsync(world.Buyer, post.Id, default);
        Assert.Equal(2, buyerView.OfferCount);
        Assert.Equal([450_000L, 600_000L], buyerView.Offers.Select(offer => offer.PriceVnd));
        Assert.Equal([false, true], buyerView.Offers.Select(offer => offer.OverBudget));
        Assert.Null(buyerView.MyOffer);

        var sellerView = await jobs.GetAsync(world.Seller, post.Id, default);
        Assert.Equal(2, sellerView.OfferCount);
        Assert.Equal("Làm trong 4 ngày", Assert.Single(sellerView.Offers).Message);
        Assert.Equal(450_000, sellerView.MyOffer!.PriceVnd);

        var outsider = await jobs.GetAsync(world.Unverified, post.Id, default);
        Assert.Equal(2, outsider.OfferCount);
        Assert.Empty(outsider.Offers);
        Assert.Null(outsider.MyOffer);
        Assert.Contains(await jobs.SearchAsync(world.Unverified, new JobQuery("Slide", "document", null, 0), default), item => item.Id == post.Id);
        Assert.DoesNotContain(await jobs.SearchAsync(world.Unverified, new JobQuery("Slide", "source", null, 0), default), item => item.Id == post.Id);
    }

    [SqlFact]
    public async Task AnyOutsiderMayOfferWithoutKyc()
    {
        var world = await WorldAsync();
        await using var db = Database();
        var (jobs, _) = Service(db, world);
        var post = await jobs.CreateAsync(world.Buyer, Job(), default);
        var offer = new SubmitOfferRequest { PriceVnd = 100_000, Duration = 2 };
        Assert.Equal(100_000, (await jobs.SubmitOfferAsync(world.Unverified, post.Id, offer, default)).MyOffer!.PriceVnd);
        Assert.Equal("ARBITER_NOT_ALLOWED", await FailsAsync(() => jobs.SubmitOfferAsync(world.Arbiter, post.Id, offer, default)));
        Assert.Equal("ACCOUNTANT_NOT_ALLOWED", await FailsAsync(() => jobs.SubmitOfferAsync(world.Accountant, post.Id, offer, default)));
        Assert.Equal("ARBITER_NOT_ALLOWED", await FailsAsync(() => jobs.CreateAsync(world.Arbiter, Job(), default)));
        Assert.Equal("ACCOUNTANT_NOT_ALLOWED", await FailsAsync(() => jobs.CreateAsync(world.Accountant, Job(), default)));
        Assert.Equal("INVALID_PRICE", await FailsAsync(() => jobs.SubmitOfferAsync(world.Seller, post.Id, new SubmitOfferRequest { PriceVnd = 100_050, Duration = 2 }, default)));
    }

    [SqlFact]
    public async Task PickingAnOfferDraftsTheOrderAndClosesTheRest()
    {
        var world = await WorldAsync();
        await using var db = Database();
        var clock = new Clock(DateTimeOffset.UtcNow);
        var (jobs, orders) = Service(db, world, clock);
        var post = await jobs.CreateAsync(world.Buyer, Job(), default);
        await jobs.SubmitOfferAsync(world.Seller, post.Id, new SubmitOfferRequest { PriceVnd = 450_000, Duration = 4 }, default);
        await jobs.SubmitOfferAsync(world.OtherSeller, post.Id, new SubmitOfferRequest { PriceVnd = 300_000, Duration = 6 }, default);
        var chosen = (await jobs.GetAsync(world.Buyer, post.Id, default)).Offers.Single(offer => offer.PriceVnd == 450_000);

        var terms = new AcceptOfferRequest { AcceptedTermsVersion = StandardTerms.Current.Version, PriceVnd = 450_000, Duration = 4 };
        Assert.Equal("TERMS_NOT_ACCEPTED", await FailsAsync(() => jobs.AcceptOfferAsync(world.Buyer, post.Id, chosen.Id,
            new AcceptOfferRequest { AcceptedTermsVersion = "old", PriceVnd = 450_000, Duration = 4 }, default)));
        Assert.Equal("JOB_NOT_FOUND", await FailsAsync(() => jobs.AcceptOfferAsync(world.Seller, post.Id, chosen.Id, terms, default)));
        // The Seller changed the price after the Buyer looked, so the old figures no longer match.
        await jobs.SubmitOfferAsync(world.Seller, post.Id, new SubmitOfferRequest { PriceVnd = 480_000, Duration = 4 }, default);
        Assert.Equal("OFFER_CHANGED", await FailsAsync(() => jobs.AcceptOfferAsync(world.Buyer, post.Id, chosen.Id, terms, default)));

        var picked = await jobs.AcceptOfferAsync(world.Buyer, post.Id, chosen.Id,
            new AcceptOfferRequest { AcceptedTermsVersion = StandardTerms.Current.Version, PriceVnd = 480_000, Duration = 4 }, default);
        Assert.Equal(JobStatus.Assigned, picked.Status);
        Assert.NotNull(picked.DraftId);
        var drafted = Assert.Single(orders.Drafted);
        Assert.Equal("48000000000000000000", drafted.AmountWei);
        Assert.Equal("document", drafted.ProductType);
        Assert.Equal("Slide bảo vệ\n\n20 slide tiếng Việt", drafted.Description);
        Assert.Equal(clock.Now.ToUnixTimeSeconds() + 4 * 86_400, drafted.DeliveryDeadline);
        Assert.Equal(2 * 86_400, drafted.ReviewWindow);
        Assert.Equal([OfferStatus.Accepted, OfferStatus.Closed], picked.Offers.OrderByDescending(o => o.PriceVnd).Select(o => o.Status));

        Assert.Equal(picked.DraftId, (await jobs.GetAsync(world.Seller, post.Id, default)).DraftId);
        Assert.Null((await jobs.GetAsync(world.OtherSeller, post.Id, default)).DraftId);
        Assert.Equal("JOB_NOT_FOUND", await FailsAsync(() => jobs.GetAsync(world.Unverified, post.Id, default)));
        Assert.Equal("JOB_NOT_OPEN", await FailsAsync(() => jobs.SubmitOfferAsync(world.OtherSeller, post.Id, new SubmitOfferRequest { PriceVnd = 200_000, Duration = 1 }, default)));
        Assert.DoesNotContain(await jobs.SearchAsync(world.Unverified, new JobQuery(null, null, null, 0), default), item => item.Id == post.Id);
    }

    [SqlFact]
    public async Task UnpickedRequestsExpireAndWithdrawnOffersCanBeSentAgain()
    {
        var world = await WorldAsync();
        await using var db = Database();
        var clock = new Clock(DateTimeOffset.UtcNow);
        var (jobs, _) = Service(db, world, clock);
        var post = await jobs.CreateAsync(world.Buyer, Job(), default);
        await jobs.SubmitOfferAsync(world.Seller, post.Id, new SubmitOfferRequest { PriceVnd = 100_000, Duration = 2 }, default);
        Assert.Equal(OfferStatus.Withdrawn, (await jobs.WithdrawOfferAsync(world.Seller, post.Id, default)).MyOffer!.Status);
        Assert.Equal(0, (await jobs.GetAsync(world.Buyer, post.Id, default)).OfferCount);
        Assert.Equal(OfferStatus.Pending, (await jobs.SubmitOfferAsync(world.Seller, post.Id, new SubmitOfferRequest { PriceVnd = 120_000, Duration = 2 }, default)).MyOffer!.Status);

        clock.Now = clock.Now.AddMinutes(31);
        var expired = await jobs.GetAsync(world.Buyer, post.Id, default);
        Assert.Equal(JobStatus.Expired, expired.Status);
        Assert.Equal(OfferStatus.Closed, Assert.Single(expired.Offers).Status);
        Assert.Equal(JobStatus.Expired, Assert.Single(await jobs.MyOffersAsync(world.Seller, 0, default), offer => offer.JobPostId == post.Id).JobStatus);

        var second = await jobs.CreateAsync(world.Buyer, Job(), default);
        Assert.Equal(JobStatus.Closed, (await jobs.CloseAsync(world.Buyer, second.Id, default)).Status);
        Assert.Equal("JOB_NOT_FOUND", await FailsAsync(() => jobs.CloseAsync(world.Seller, second.Id, default)));
    }
}
