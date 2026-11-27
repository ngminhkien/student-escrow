using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Domain.Users;
using StudentEscrow.Domain.Wallets;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Persistence;
using Xunit;

namespace StudentEscrow.Application.Tests;

public sealed class AddendumRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 9, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(999, 3, "a", "b")]
    [InlineData(1050, 3, "a", "b")]
    [InlineData(10_000, 0, "a", "b")]
    [InlineData(10_000, 91, "a", "b")]
    [InlineData(10_000, 3, " ", "b")]
    [InlineData(10_000, 3, "a", " ")]
    public void InvalidProposalsAreRefused(long price, int days, string description, string criteria) =>
        Assert.Throws<ApplicationError>(() => AddendumRules.Validate(new ProposeAddendumRequest
            { PriceVnd = price, DeliveryDays = days, Description = description, AcceptanceCriteria = criteria }));

    [Fact]
    public void AProposalExpiresAfterItsDeadlineAndOnlyWhilePending()
    {
        var item = new OrderAddendum { Status = AddendumRules.Pending, ExpiresAt = Now };
        Assert.Equal(AddendumRules.Pending, AddendumRules.Status(item, Now.AddSeconds(-1)));
        Assert.Equal(AddendumRules.Expired, AddendumRules.Status(item, Now));
        item.Status = AddendumRules.Rejected;
        Assert.Equal(AddendumRules.Rejected, AddendumRules.Status(item, Now.AddDays(1)));
    }

    [Fact]
    public void TheRoomFollowsAnyOrderThatStillAllowsIt()
    {
        Assert.True(ChatRules.CanSend(ChatRules.Buyer, ["Completed", "Funded"]));
        Assert.False(ChatRules.CanSend(ChatRules.Buyer, ["Completed", "Refunded"]));
        Assert.True(ChatRules.CanRead(ChatRules.Arbiter, ["Funded", "Disputed"]));
        Assert.False(ChatRules.CanRead(ChatRules.Arbiter, ["Funded", "Delivered"]));
    }
}

[Collection("Sql")]
public sealed class AddendumSqlTests
{
    private static StudentEscrowDbContext Database() => new(new DbContextOptionsBuilder<StudentEscrowDbContext>()
        .UseSqlServer(Environment.GetEnvironmentVariable("STUDENT_ESCROW_SQL_TEST_CONNECTION")).Options);
    private static string Address() => "0x" + Guid.NewGuid().ToString("N") + "00000000";
    private static string Hash() => "0x" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    private static readonly ProposeAddendumRequest Proposal = new() { PriceVnd = 20_000, DeliveryDays = 3, Description = "  Thêm trang quản trị  ", AcceptanceCriteria = "Chạy được" };

    private sealed record Fixture(Guid Id, Guid Deployment, string Buyer, Guid BuyerId, Guid SellerId, Guid ArbiterId, Guid OutsiderId);

    private static AddendumService Service(StudentEscrowDbContext db, TimeProvider? clock = null) => new(db, new Orders(db), clock ?? TimeProvider.System);
    private static ChatService Chat(StudentEscrowDbContext db)
    {
        var settings = new BlockchainSettings { Enabled = false };
        return new ChatService(db, new ManifestProvider(settings), settings, TimeProvider.System);
    }

    private static async Task<Fixture> OrderAsync(string state, bool matches = true, string? productType = null)
    {
        var now = DateTimeOffset.UtcNow;
        var (buyer, seller, arbiter, reference, terms) = (Address(), Address(), Address(), Hash(), Hash());
        var (buyerId, sellerId, arbiterId, outsiderId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var deployment = new ChainDeployment { Id = Guid.NewGuid(), ChainId = 31337, ContractAddress = Address(), DeploymentBlock = 1,
            DeploymentBlockHash = Hash(), TransactionHash = Hash(), LastBlock = 7, LastBlockHash = Hash(), Status = "Ready" };
        var draft = new OrderDraft { Id = Guid.NewGuid(), BuyerUserId = buyerId, DeploymentId = deployment.Id, Buyer = buyer, Seller = seller, Arbiter = arbiter,
            AmountWei = "1000", ClientReference = reference, TermsHash = terms, DeliveryDeadline = 4102444800, ReviewWindow = 3600, CreatedAt = now, ProductType = productType };
        await using var db = Database();
        foreach (var (id, address) in new[] { (buyerId, buyer), (sellerId, seller), (arbiterId, arbiter), (outsiderId, Address()) })
        {
            db.Add(new User(id, $"{Guid.NewGuid():N}@example.test", "Addendum Test", "hash", now));
            db.Add(new WalletLink(Guid.NewGuid(), id, address, 31337, now));
        }
        db.AddRange(deployment, draft);
        db.Add(new ChainOrder { DeploymentId = deployment.Id, OrderId = "1", ClientReference = reference, Buyer = buyer, Seller = seller, Arbiter = arbiter,
            AmountWei = "1000", TermsHash = matches ? terms : Hash(), DeliveryDeadline = 4102444800, ReviewWindow = 3600, State = state });
        await db.SaveChangesAsync();
        return new Fixture(draft.Id, deployment.Id, buyer, buyerId, sellerId, arbiterId, outsiderId);
    }

    private static async Task SetStateAsync(Fixture order, string state, string orderId = "1")
    {
        await using var db = Database();
        await db.Set<ChainOrder>().Where(item => item.DeploymentId == order.Deployment && item.OrderId == orderId)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.State, state));
    }

    private static async Task PutOnChainAsync(Fixture order, Guid draftId, string state)
    {
        await using var db = Database();
        var draft = await db.Set<OrderDraft>().SingleAsync(item => item.Id == draftId);
        db.Add(new ChainOrder { DeploymentId = order.Deployment, OrderId = "2", ClientReference = draft.ClientReference, Buyer = draft.Buyer, Seller = draft.Seller,
            Arbiter = draft.Arbiter, AmountWei = draft.AmountWei, TermsHash = draft.TermsHash, DeliveryDeadline = draft.DeliveryDeadline, ReviewWindow = draft.ReviewWindow, State = state });
        await db.SaveChangesAsync();
    }

    private static async Task<string> FailsAsync(Func<Task> action) => (await Assert.ThrowsAsync<ApplicationError>(action)).Code;

    [SqlFact]
    public async Task EitherPartyProposesAndAnAcceptedProposalBecomesAParallelOrder()
    {
        var order = await OrderAsync("Funded");
        await using var db = Database();
        var service = Service(db);

        var proposed = await service.ProposeAsync(order.SellerId, order.Id, Proposal, default);
        Assert.Equal("Seller", proposed.ProposerRole);
        Assert.True(proposed.Mine);
        Assert.False(proposed.CanDecide);
        Assert.Equal("Thêm trang quản trị", proposed.Description);
        Assert.Equal(7, proposed.ChainBlock);

        var card = Assert.Single((await Chat(db).ReadAsync(order.BuyerId, order.Id, null, null, default)).Addenda);
        Assert.True(card.CanDecide);

        var accepted = await service.DecideAsync(order.BuyerId, order.Id, proposed.Id, new DecideAddendumRequest { Accept = true }, default);
        Assert.Equal(AddendumRules.Accepted, accepted.Status);
        await using var check = Database();
        var child = await check.Set<OrderDraft>().AsNoTracking().SingleAsync(item => item.Id == accepted.DraftId);
        Assert.Equal(order.Id, child.ParentDraftId);
        Assert.Equal(order.Buyer, child.Buyer);
        Assert.Equal(accepted.AmountWei, child.AmountWei);
        // The original order is left exactly as it was.
        Assert.Equal("Funded", (await check.Set<ChainOrder>().AsNoTracking().SingleAsync(item => item.DeploymentId == order.Deployment)).State);
    }

    [SqlFact]
    public async Task OnlyTheOtherPartyAnswersAndOnlyOnce()
    {
        var order = await OrderAsync("Funded");
        await using var db = Database();
        var service = Service(db);
        var proposed = await service.ProposeAsync(order.BuyerId, order.Id, Proposal, default);
        Assert.Equal("FORBIDDEN", await FailsAsync(() => service.DecideAsync(order.BuyerId, order.Id, proposed.Id, new DecideAddendumRequest { Accept = true }, default)));
        Assert.Equal("ORDER_NOT_FOUND", await FailsAsync(() => service.DecideAsync(order.OutsiderId, order.Id, proposed.Id, new DecideAddendumRequest { Accept = true }, default)));
        Assert.Equal("FORBIDDEN", await FailsAsync(() => service.DecideAsync(order.ArbiterId, order.Id, proposed.Id, new DecideAddendumRequest { Accept = true }, default)));

        var rejected = await service.DecideAsync(order.SellerId, order.Id, proposed.Id, new DecideAddendumRequest { Accept = false }, default);
        Assert.Equal(AddendumRules.Rejected, rejected.Status);
        Assert.Null(rejected.DraftId);
        Assert.Equal("ADDENDUM_CLOSED", await FailsAsync(() => service.DecideAsync(order.SellerId, order.Id, proposed.Id, new DecideAddendumRequest { Accept = true }, default)));
    }

    [SqlFact]
    public async Task ProposalsNeedAFundedOrder()
    {
        foreach (var state in new[] { "Created", "Accepted", "Delivered", "Disputed", "Completed" })
        {
            var order = await OrderAsync(state);
            await using var db = Database();
            Assert.Equal("ADDENDUM_NOT_ALLOWED", await FailsAsync(() => Service(db).ProposeAsync(order.BuyerId, order.Id, Proposal, default)));
        }
    }

    [SqlFact]
    public async Task OnlySourceCodeOrdersTakeAddenda()
    {
        var document = await OrderAsync("Funded", productType: ProductTypes.Document);
        await using var db = Database();
        Assert.Equal("ADDENDUM_NOT_ALLOWED", await FailsAsync(() => Service(db).ProposeAsync(document.BuyerId, document.Id, Proposal, default)));
        var source = await OrderAsync("Funded", productType: ProductTypes.Source);
        Assert.Equal(AddendumRules.Pending, (await Service(db).ProposeAsync(source.BuyerId, source.Id, Proposal, default)).Status);
    }

    [SqlFact]
    public async Task AChainOrderWithOtherTermsIsNotFunded()
    {
        var order = await OrderAsync("Funded", matches: false);
        await using var db = Database();
        Assert.Equal("ADDENDUM_NOT_ALLOWED", await FailsAsync(() => Service(db).ProposeAsync(order.BuyerId, order.Id, Proposal, default)));
    }

    [SqlFact]
    public async Task AcceptingAfterDeliveryIsRefused()
    {
        var order = await OrderAsync("Funded");
        await using var db = Database();
        var service = Service(db);
        var proposed = await service.ProposeAsync(order.BuyerId, order.Id, Proposal, default);
        await SetStateAsync(order, "Delivered");
        Assert.Equal("ADDENDUM_NOT_ALLOWED", await FailsAsync(() => service.DecideAsync(order.SellerId, order.Id, proposed.Id, new DecideAddendumRequest { Accept = true }, default)));
    }

    [SqlFact]
    public async Task AProposalCannotBeAnsweredAfter24Hours()
    {
        var order = await OrderAsync("Funded");
        var clock = new Clock { Now = DateTimeOffset.UtcNow };
        await using var db = Database();
        var service = Service(db, clock);
        var proposed = await service.ProposeAsync(order.BuyerId, order.Id, Proposal, default);
        clock.Now += AddendumRules.Lifetime;
        Assert.Equal("ADDENDUM_EXPIRED", await FailsAsync(() => service.DecideAsync(order.SellerId, order.Id, proposed.Id, new DecideAddendumRequest { Accept = true }, default)));
        // An expired proposal no longer takes up a place.
        await service.ProposeAsync(order.BuyerId, order.Id, Proposal, default);
    }

    [SqlFact]
    public async Task AnOrderHasAtMostThreeAddendaCountingOpenProposals()
    {
        var order = await OrderAsync("Funded");
        await using var db = Database();
        var service = Service(db);
        var first = await service.ProposeAsync(order.BuyerId, order.Id, Proposal, default);
        await service.DecideAsync(order.SellerId, order.Id, first.Id, new DecideAddendumRequest { Accept = true }, default);
        await service.ProposeAsync(order.BuyerId, order.Id, Proposal, default);
        var third = await service.ProposeAsync(order.SellerId, order.Id, Proposal, default);
        Assert.Equal("ADDENDUM_LIMIT", await FailsAsync(() => service.ProposeAsync(order.BuyerId, order.Id, Proposal, default)));
        // Declining frees the place again.
        await service.DecideAsync(order.BuyerId, order.Id, third.Id, new DecideAddendumRequest { Accept = false }, default);
        await service.ProposeAsync(order.BuyerId, order.Id, Proposal, default);
    }

    [SqlFact]
    public async Task AddendaAreProposedFromTheOriginalOrder()
    {
        var order = await OrderAsync("Funded");
        await using var db = Database();
        var service = Service(db);
        var first = await service.ProposeAsync(order.BuyerId, order.Id, Proposal, default);
        var accepted = await service.DecideAsync(order.SellerId, order.Id, first.Id, new DecideAddendumRequest { Accept = true }, default);
        Assert.Equal("ADDENDUM_NOT_ALLOWED", await FailsAsync(() => service.ProposeAsync(order.BuyerId, accepted.DraftId!.Value, Proposal, default)));
    }

    [SqlFact]
    public async Task RelatedOrdersShareOneRoomThatStaysOpenWhileEitherIsActive()
    {
        var order = await OrderAsync("Funded");
        await using var db = Database();
        var (service, chat) = (Service(db), Chat(db));
        var proposed = await service.ProposeAsync(order.BuyerId, order.Id, Proposal, default);
        var childId = (await service.DecideAsync(order.SellerId, order.Id, proposed.Id, new DecideAddendumRequest { Accept = true }, default)).DraftId!.Value;

        await chat.SendAsync(order.BuyerId, order.Id, new SendChatMessageRequest { Text = "Từ đơn gốc" }, default);
        await chat.SendAsync(order.SellerId, childId, new SendChatMessageRequest { Text = "Từ đơn phát sinh" }, default);
        Assert.Equal(["Từ đơn gốc", "Từ đơn phát sinh"], (await chat.ReadAsync(order.BuyerId, childId, null, null, default)).Messages.Select(item => item.Text));
        Assert.Equal(["Từ đơn gốc", "Từ đơn phát sinh"], (await chat.ReadAsync(order.SellerId, order.Id, null, null, default)).Messages.Select(item => item.Text));

        // A child nobody put on chain does not hold a finished room open.
        await SetStateAsync(order, "Completed");
        Assert.False((await chat.ReadAsync(order.BuyerId, order.Id, null, null, default)).CanSend);
        await PutOnChainAsync(order, childId, "Funded");
        Assert.True((await chat.ReadAsync(order.BuyerId, order.Id, null, null, default)).CanSend);
        Assert.Equal("Funded", (await chat.ReadAsync(order.BuyerId, childId, null, null, default)).State);

        // A dispute on the child lets the Arbiter into the shared room, and the original order's dispute state stays its own.
        await Assert.ThrowsAsync<ApplicationError>(() => chat.ReadAsync(order.ArbiterId, order.Id, null, null, default));
        await SetStateAsync(order, "Disputed", "2");
        Assert.Equal(2, (await chat.ReadAsync(order.ArbiterId, order.Id, null, null, default)).Messages.Count);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Orders(StudentEscrowDbContext db) : IOrderService
    {
        public Task<OrderDraft> PrepareAddendumAsync(OrderDraft parent, AddendumDraftTerms terms, CancellationToken ct)
        {
            var draft = new OrderDraft { Id = Guid.NewGuid(), BuyerUserId = parent.BuyerUserId, DeploymentId = parent.DeploymentId, Buyer = parent.Buyer, Seller = parent.Seller,
                Arbiter = parent.Arbiter, AmountWei = terms.AmountWei, Description = terms.Description, AcceptanceCriteria = terms.AcceptanceCriteria,
                DeliveryDeadline = terms.DeliveryDeadline, ReviewWindow = parent.ReviewWindow, ClientReference = Hash(), TermsHash = Hash(), CreatedAt = DateTimeOffset.UtcNow, ParentDraftId = parent.Id };
            db.Add(draft);
            return Task.FromResult(draft);
        }
        public Task<OrderDraft> PrepareJobAsync(Guid buyerUserId, Guid sellerUserId, JobDraftTerms terms, CancellationToken ct) => throw new NotSupportedException();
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
}
