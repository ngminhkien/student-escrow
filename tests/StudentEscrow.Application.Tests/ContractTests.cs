using System.Numerics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Domain.Users;
using StudentEscrow.Domain.Wallets;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Persistence;
using Xunit;

namespace StudentEscrow.Application.Tests;

public sealed class ContractRulesTests
{
    private const long Now = 1_800_000_000;
    private static string Vnd(long vnd) => ExchangeRate.Format(ExchangeRate.VndToWei(vnd));

    private static CreateDraftRequest Request(bool warranty = false, string amountWei = "", List<MilestoneRequest>? milestones = null, int? rounds = null) => new()
    {
        SellerEmail = "s@example.test", Arbiter = "0x" + new string('1', 40), AcceptedTermsVersion = StandardTerms.Current.Version, Description = "Web",
        AcceptanceCriteria = "Chạy", AmountWei = amountWei == "" ? Vnd(100_000) : amountWei, DeliveryDeadline = Now + 100, ReviewWindow = 300,
        Warranty = warranty, Milestones = milestones, RevisionRounds = rounds
    };

    private static MilestoneRequest Milestone(long deadline) => new() { Description = "Mốc", AcceptanceCriteria = "Đạt", AmountWei = Vnd(50_000), DeliveryDeadline = deadline };

    private static string Refused(CreateDraftRequest request) => Assert.Throws<ApplicationError>(() => ContractRules.Validate(request, Now)).Code;

    [Fact]
    public void TheWarrantyHoldsBackTenPercentOfATotalInWholeThousands()
    {
        Assert.Equal(BigInteger.Parse(Vnd(10_000)), ContractRules.WarrantyShare(Vnd(100_000)));
        Assert.Equal("INVALID_TERMS", Refused(Request(warranty: true, amountWei: Vnd(100_500))));
        ContractRules.Validate(Request(warranty: true), Now);
    }

    [Fact]
    public void MilestonesComeInOrderUpToThreeAndNotWithAWarranty()
    {
        ContractRules.Validate(Request(milestones: [Milestone(Now + 200), Milestone(Now + 300)]), Now);
        Assert.Equal("INVALID_TERMS", Refused(Request(milestones: [Milestone(Now + 50)])));
        Assert.Equal("INVALID_TERMS", Refused(Request(milestones: [Milestone(Now + 200), Milestone(Now + 300), Milestone(Now + 400)])));
        Assert.Equal("INVALID_TERMS", Refused(Request(warranty: true, milestones: [Milestone(Now + 200)])));
        Assert.Equal("INVALID_TERMS", Refused(Request(rounds: 6)));
    }

    [Fact]
    public void ADemoOrderTimedInSecondsGetsAWarrantyInMinutes()
    {
        Assert.Equal(14 * 60, ContractRules.WarrantyReview(300));
        Assert.Equal(14 * 86_400, ContractRules.WarrantyReview(3 * 86_400));
    }

    [Fact]
    public void VersionFourSealsTheSoftwareTermsAndTheGroup()
    {
        var draft = new OrderDraft { DeploymentId = Guid.NewGuid(), Buyer = Fixtures.Buyer, Seller = Fixtures.Seller, Arbiter = Fixtures.Arbiter, Description = "Web",
            AmountWei = "1000", ReviewWindow = 300, StandardTermsVersion = StandardTerms.Current.Version, Kind = OrderKinds.Milestone, Sequence = 2,
            License = Licenses.License, Deliverables = "Mã nguồn, README", SupportDays = 30, RevisionRounds = 2 };
        OrderRules.Seal(draft, 31337, Fixtures.Contract, "0xparent");
        var terms = JsonDocument.Parse(draft.TermsJson).RootElement;
        Assert.Equal(4, terms.GetProperty("version").GetInt32());
        Assert.Equal(("Milestone", 2, "0xparent", "license", 30, 2), (terms.GetProperty("kind").GetString(), terms.GetProperty("sequence").GetInt32(),
            terms.GetProperty("parentReference").GetString(), terms.GetProperty("license").GetString(), terms.GetProperty("supportDays").GetInt32(),
            terms.GetProperty("revisionRounds").GetInt32()));
        var before = draft.TermsHash;
        draft.RevisionRounds = 3;
        OrderRules.Seal(draft, 31337, Fixtures.Contract, "0xparent");
        Assert.NotEqual(before, draft.TermsHash);
        Assert.Equal("INVALID_LICENSE", Assert.Throws<ApplicationError>(() => Licenses.Normalize("free")).Code);
    }

    [Fact]
    public void AnAmendmentHashCoversItsTextAndThePreviousHash()
    {
        var item = new ContractAmendment { DraftId = Guid.NewGuid(), Number = 1, PreviousHash = "0xa", Title = "Đổi framework", Content = "Dùng Vue",
            ProposerRole = "Buyer", DecidedAt = DateTimeOffset.FromUnixTimeSeconds(Now) };
        var hash = ContractRules.AmendmentHash(item, "0xa");
        Assert.Equal(hash, ContractRules.AmendmentHash(item, "0xa"));
        item.Content = "Dùng React";
        Assert.NotEqual(hash, ContractRules.AmendmentHash(item, "0xa"));
        item.Content = "Dùng Vue";
        item.PreviousHash = "0xb";
        Assert.NotEqual(hash, ContractRules.AmendmentHash(item, "0xa"));
    }

    [Fact]
    public void VersionFourTermsCoverTheNewPartsAndOlderVersionsStillResolve()
    {
        Assert.Equal("2026-12-v4", StandardTerms.Current.Version);
        foreach (var part in new[] { "Phụ lục điều chỉnh", "Bản xem trước", "Bảo hành", "Chia mốc", "quyền sử dụng" })
            Assert.Contains(part, StandardTerms.Current.Text);
        Assert.NotNull(StandardTerms.Find("2026-11-v3"));
    }
}

[Collection("Sql")]
public sealed class ContractSqlTests
{
    private static StudentEscrowDbContext Database() => new(new DbContextOptionsBuilder<StudentEscrowDbContext>()
        .UseSqlServer(Environment.GetEnvironmentVariable("STUDENT_ESCROW_SQL_TEST_CONNECTION")).Options);
    private static string Address() => "0x" + Guid.NewGuid().ToString("N") + "00000000";
    private static string Hash() => "0x" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    private static async Task<string> FailsAsync(Func<Task> action) => (await Assert.ThrowsAsync<ApplicationError>(action)).Code;

    private sealed record World(Guid Deployment, string Contract, string Buyer, string Seller, string Arbiter, Guid BuyerId, Guid SellerId, Guid ArbiterId,
        Guid OutsiderId, string SellerEmail);

    private static async Task<World> WorldAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var (buyer, seller, arbiter) = (Address(), Address(), Address());
        var (buyerId, sellerId, arbiterId, outsiderId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var sellerEmail = $"{Guid.NewGuid():N}@example.test";
        var deployment = new ChainDeployment { Id = Guid.NewGuid(), ChainId = 31337, ContractAddress = Address(), DeploymentBlock = 1,
            DeploymentBlockHash = Hash(), TransactionHash = Hash(), LastBlock = 9, LastBlockHash = Hash(), Status = "Ready", CheckedAt = now };
        await using var db = Database();
        foreach (var (id, address, email) in new[] { (buyerId, buyer, $"{Guid.NewGuid():N}@example.test"), (sellerId, seller, sellerEmail),
                     (arbiterId, arbiter, $"{Guid.NewGuid():N}@example.test"), (outsiderId, Address(), $"{Guid.NewGuid():N}@example.test") })
        {
            db.Add(new User(id, email, "Contract Test", "hash", now));
            db.Add(new WalletLink(Guid.NewGuid(), id, address, 31337, now));
        }
        db.Add(deployment);
        db.Add(new ChainArbiter { DeploymentId = deployment.Id, Address = arbiter, Approved = true });
        await db.SaveChangesAsync();
        return new(deployment.Id, deployment.ContractAddress, buyer, seller, arbiter, buyerId, sellerId, arbiterId, outsiderId, sellerEmail);
    }

    private static async Task<OrderDraft> DraftAsync(World world, int? rounds = 2, string? kind = null, Guid? parent = null)
    {
        var draft = new OrderDraft { Id = Guid.NewGuid(), BuyerUserId = world.BuyerId, DeploymentId = world.Deployment, Buyer = world.Buyer, Seller = world.Seller,
            Arbiter = world.Arbiter, AmountWei = "1000", Description = "Web", AcceptanceCriteria = "Chạy", ClientReference = Hash(), DeliveryDeadline = 4102444800,
            ReviewWindow = 3600, CreatedAt = DateTimeOffset.UtcNow, StandardTermsVersion = StandardTerms.Current.Version, RevisionRounds = rounds, Kind = kind, ParentDraftId = parent };
        OrderRules.Seal(draft, 31337, world.Contract);
        await using var db = Database();
        db.Add(draft);
        await db.SaveChangesAsync();
        return draft;
    }

    private static async Task ChainAsync(OrderDraft draft, string state)
    {
        await using var db = Database();
        var row = await db.Set<ChainOrder>().SingleOrDefaultAsync(item => item.DeploymentId == draft.DeploymentId && item.ClientReference == draft.ClientReference);
        if (row is null)
            db.Add(new ChainOrder { DeploymentId = draft.DeploymentId, OrderId = Guid.NewGuid().ToString("N")[..12], ClientReference = draft.ClientReference, Buyer = draft.Buyer,
                Seller = draft.Seller, Arbiter = draft.Arbiter, AmountWei = draft.AmountWei, TermsHash = draft.TermsHash, DeliveryDeadline = draft.DeliveryDeadline,
                ReviewWindow = draft.ReviewWindow, State = state });
        else row.State = state;
        await db.SaveChangesAsync();
    }

    private static async Task<Guid> FileAsync(OrderDraft draft, Guid uploader, string kind, string name)
    {
        var file = new OrderFile { Id = Guid.NewGuid(), DraftId = draft.Id, UploadedBy = uploader, Kind = kind, FileName = name, Sha256 = Hash(), Length = 3,
            Content = [1, 2, 3], CreatedAt = DateTimeOffset.UtcNow };
        await using var db = Database();
        db.Add(file);
        await db.SaveChangesAsync();
        return file.Id;
    }

    [SqlFact]
    public async Task AcceptedAmendmentsFormAHashChainThatTheContractPageShowsToTheArbiterToo()
    {
        var world = await WorldAsync();
        var draft = await DraftAsync(world);
        await using var db = Database();
        var service = new ContractService(db, TimeProvider.System);
        var request = new ProposeAmendmentRequest { Title = "Đổi framework", Content = "Dùng React thay Vue" };

        Assert.Equal("INVALID_ORDER_STATE", await FailsAsync(() => service.ProposeAmendmentAsync(world.BuyerId, draft.Id, request, default)));
        await ChainAsync(draft, "Funded");
        Assert.Equal("FORBIDDEN", await FailsAsync(() => service.ProposeAmendmentAsync(world.ArbiterId, draft.Id, request, default)));
        Assert.Equal("ORDER_NOT_FOUND", await FailsAsync(() => service.ProposeAmendmentAsync(world.OutsiderId, draft.Id, request, default)));

        var first = await service.ProposeAmendmentAsync(world.BuyerId, draft.Id, request, default);
        Assert.Equal("AMENDMENT_PENDING", await FailsAsync(() => service.ProposeAmendmentAsync(world.SellerId, draft.Id, request, default)));
        Assert.Equal("FORBIDDEN", await FailsAsync(() => service.DecideAmendmentAsync(world.BuyerId, draft.Id, first.Id, new() { Accept = true }, default)));
        var accepted = await service.DecideAmendmentAsync(world.SellerId, draft.Id, first.Id, new() { Accept = true }, default);
        Assert.Equal((ContractRules.Accepted, 1, draft.TermsHash), (accepted.Status, accepted.Number!.Value, accepted.PreviousHash));
        Assert.Equal("AMENDMENT_CLOSED", await FailsAsync(() => service.DecideAmendmentAsync(world.SellerId, draft.Id, first.Id, new() { Accept = true }, default)));

        var rejected = await service.ProposeAmendmentAsync(world.SellerId, draft.Id, new() { Title = "Bỏ trang FAQ", Content = "Không làm trang FAQ" }, default);
        await service.DecideAmendmentAsync(world.BuyerId, draft.Id, rejected.Id, new() { Accept = false }, default);
        var second = await service.ProposeAmendmentAsync(world.SellerId, draft.Id, new() { Title = "Thêm dark mode", Content = "Có nút chuyển giao diện tối" }, default);
        var secondAccepted = await service.DecideAmendmentAsync(world.BuyerId, draft.Id, second.Id, new() { Accept = true }, default);
        Assert.Equal((2, accepted.Hash), (secondAccepted.Number!.Value, secondAccepted.PreviousHash));

        var contract = await service.ContractAsync(world.ArbiterId, draft.Id, default);
        var order = Assert.Single(contract.Orders);
        Assert.Equal([accepted.Hash, secondAccepted.Hash], order.Amendments.Select(item => item.Hash));
        Assert.Equal(secondAccepted.Hash, order.CurrentHash);
        Assert.Equal("Funded", order.State);
        Assert.Equal(3, (await new ChatService(db, new ManifestProvider(new() { Enabled = false }), new() { Enabled = false }, TimeProvider.System)
            .ReadAsync(world.BuyerId, draft.Id, null, null, default)).Amendments!.Count);

        await ChainAsync(draft, "Delivered");
        Assert.Equal("INVALID_ORDER_STATE", await FailsAsync(() => service.ProposeAmendmentAsync(world.BuyerId, draft.Id, request, default)));
    }

    [SqlFact]
    public async Task PreviewsAllowTheAgreedNumberOfChangeRequests()
    {
        var world = await WorldAsync();
        var draft = await DraftAsync(world, rounds: 1);
        await ChainAsync(draft, "Funded");
        await using var db = Database();
        var service = new ContractService(db, TimeProvider.System);
        var firstFile = await FileAsync(draft, world.SellerId, "preview", "v1.png");

        Assert.Equal("FORBIDDEN", await FailsAsync(() => service.SubmitPreviewAsync(world.BuyerId, draft.Id, new() { FileId = firstFile }, default)));
        var first = await service.SubmitPreviewAsync(world.SellerId, draft.Id, new() { FileId = firstFile, Note = "Trang chủ" }, default);
        Assert.Equal((1, "v1.png", ContractRules.Pending), (first.Round, first.FileName, first.Status));
        Assert.Equal("PREVIEW_PENDING", await FailsAsync(() => service.SubmitPreviewAsync(world.SellerId, draft.Id, new() { FileId = firstFile }, default)));
        Assert.Equal("INVALID_PREVIEW", await FailsAsync(() => service.DecidePreviewAsync(world.BuyerId, draft.Id, first.Id, new() { Approve = false }, default)));
        var changes = await service.DecidePreviewAsync(world.BuyerId, draft.Id, first.Id, new() { Approve = false, Note = "Đổi màu nút" }, default);
        Assert.Equal(ContractRules.ChangesRequested, changes.Status);

        Assert.Equal("INVALID_PREVIEW", await FailsAsync(() => service.SubmitPreviewAsync(world.SellerId, draft.Id, new() { FileId = firstFile }, default)));
        var second = await service.SubmitPreviewAsync(world.SellerId, draft.Id, new() { FileId = await FileAsync(draft, world.SellerId, "preview", "v2.png") }, default);
        Assert.False(second.CanRequestChanges);
        Assert.Equal("PREVIEW_ROUNDS_USED", await FailsAsync(() => service.DecidePreviewAsync(world.BuyerId, draft.Id, second.Id, new() { Approve = false, Note = "Nữa" }, default)));
        Assert.Equal(ContractRules.Approved, (await service.DecidePreviewAsync(world.BuyerId, draft.Id, second.Id, new() { Approve = true }, default)).Status);
        var third = await FileAsync(draft, world.SellerId, "preview", "v3.png");
        Assert.Equal("PREVIEW_APPROVED", await FailsAsync(() => service.SubmitPreviewAsync(world.SellerId, draft.Id, new() { FileId = third }, default)));

        var old = await DraftAsync(world, rounds: null);
        await ChainAsync(old, "Funded");
        Assert.Equal("PREVIEW_NOT_ALLOWED", await FailsAsync(() => service.SubmitPreviewAsync(world.SellerId, old.Id, new() { FileId = firstFile }, default)));
    }

    [SqlFact]
    public async Task TheWarrantyStartsWithTheMainProductOnceTheMainOrderIsCompleted()
    {
        var world = await WorldAsync();
        var main = await DraftAsync(world);
        var warranty = await DraftAsync(world, kind: OrderKinds.Warranty, parent: main.Id);
        await FileAsync(main, world.SellerId, "product", "web.zip");
        await ChainAsync(main, "Delivered");
        await using var db = Database();
        var service = new ContractService(db, TimeProvider.System);

        Assert.Equal("INVALID_ORDER_STATE", await FailsAsync(() => service.StartWarrantyAsync(world.SellerId, warranty.Id, default)));
        await ChainAsync(warranty, "Funded");
        Assert.Equal("MAIN_ORDER_OPEN", await FailsAsync(() => service.StartWarrantyAsync(world.SellerId, warranty.Id, default)));
        Assert.Equal("NOT_A_WARRANTY", await FailsAsync(() => service.StartWarrantyAsync(world.SellerId, main.Id, default)));
        await ChainAsync(main, "Completed");
        Assert.Equal("FORBIDDEN", await FailsAsync(() => service.StartWarrantyAsync(world.BuyerId, warranty.Id, default)));
        var copy = await service.StartWarrantyAsync(world.SellerId, warranty.Id, default);
        await using var check = Database();
        var original = await check.Set<OrderFile>().AsNoTracking().SingleAsync(item => item.DraftId == main.Id && item.Kind == "product");
        Assert.Equal((original.Sha256, "web.zip", "product"), (copy.Sha256, copy.FileName, copy.Kind));
        Assert.Equal("WARRANTY_STARTED", await FailsAsync(() => service.StartWarrantyAsync(world.SellerId, warranty.Id, default)));
    }

    private sealed class Addresses : IWalletSignatureVerifier
    {
        public string NormalizeAddress(string address) => address.ToLowerInvariant();
        public string ChecksumAddress(string address) => address;
        public bool Verify(string message, string signature, string expectedAddress) => false;
    }

    private static async Task<OrderService> OrdersAsync(StudentEscrowDbContext db, World world)
    {
        var manifest = Path.Combine(Path.GetTempPath(), $"escrow-manifest-{Guid.NewGuid():N}.json");
        var deployment = await db.Set<ChainDeployment>().AsNoTracking().SingleAsync(item => item.Id == world.Deployment);
        await File.WriteAllTextAsync(manifest, JsonSerializer.Serialize(new { deploymentId = deployment.Id, chainId = "31337", contractAddress = deployment.ContractAddress,
            deploymentBlock = deployment.DeploymentBlock, deploymentBlockHash = deployment.DeploymentBlockHash, transactionHash = deployment.TransactionHash }));
        var settings = new BlockchainSettings { Enabled = true, ManifestPath = manifest };
        return new OrderService(db, new Addresses(), new ManifestProvider(settings), settings, TimeProvider.System);
    }

    private static CreateDraftRequest Create(World world, string amountWei, long deadline, bool warranty = false, List<MilestoneRequest>? milestones = null) => new()
    {
        SellerEmail = world.SellerEmail, Arbiter = world.Arbiter, AcceptedTermsVersion = StandardTerms.Current.Version, Description = "Landing page\nChi tiết",
        AcceptanceCriteria = "Responsive", AmountWei = amountWei, DeliveryDeadline = deadline, ReviewWindow = 300, Warranty = warranty, Milestones = milestones,
        License = "license", Deliverables = "Mã nguồn", SupportDays = 30, RevisionRounds = 3
    };

    [SqlFact]
    public async Task CreatingWithAWarrantySplitsTheTotalIntoTwoLinkedOrders()
    {
        var world = await WorldAsync();
        await using var db = Database();
        var orders = await OrdersAsync(db, world);
        var deadline = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 86_400;
        var total = ExchangeRate.Format(ExchangeRate.VndToWei(100_000));

        var main = await orders.CreateAsync(world.BuyerId, Create(world, total, deadline, warranty: true), default);
        await using var check = Database();
        var warranty = await check.Set<OrderDraft>().AsNoTracking().SingleAsync(item => item.ParentDraftId == main.Draft.Id);
        Assert.Equal(ExchangeRate.Format(ExchangeRate.VndToWei(90_000)), main.Draft.AmountWei);
        Assert.Equal(ExchangeRate.Format(ExchangeRate.VndToWei(10_000)), warranty.AmountWei);
        Assert.Equal((OrderKinds.Warranty, 14L * 60), (warranty.Kind, warranty.ReviewWindow));
        Assert.Equal(deadline + 300 + 86_400, warranty.DeliveryDeadline);
        Assert.Equal(("license", 3, 30), (warranty.License, warranty.RevisionRounds!.Value, warranty.SupportDays!.Value));
        Assert.StartsWith("Bảo hành 14 phút cho đơn: Landing page", warranty.Description);
        Assert.Contains($"\"parentReference\":\"{main.Draft.ClientReference}\"", warranty.TermsJson);
        Assert.Null(main.Draft.Kind);
    }

    [SqlFact]
    public async Task CreatingWithMilestonesMakesOneOrderPerMilestone()
    {
        var world = await WorldAsync();
        await using var db = Database();
        var orders = await OrdersAsync(db, world);
        var deadline = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 86_400;
        var part = ExchangeRate.Format(ExchangeRate.VndToWei(50_000));
        var later = new List<MilestoneRequest>
        {
            new() { Description = "Mốc 2", AcceptanceCriteria = "Đạt 2", AmountWei = part, DeliveryDeadline = deadline + 100 },
            new() { Description = "Mốc 3", AcceptanceCriteria = "Đạt 3", AmountWei = part, DeliveryDeadline = deadline + 200 }
        };

        var first = await orders.CreateAsync(world.BuyerId, Create(world, part, deadline, milestones: later), default);
        await using var check = Database();
        var rest = await check.Set<OrderDraft>().AsNoTracking().Where(item => item.ParentDraftId == first.Draft.Id).OrderBy(item => item.Sequence).ToListAsync();
        Assert.Equal((OrderKinds.Milestone, 1), (first.Draft.Kind, first.Draft.Sequence!.Value));
        Assert.Equal([(2, "Mốc 2", deadline + 100), (3, "Mốc 3", deadline + 200)], rest.Select(item => (item.Sequence!.Value, item.Description, item.DeliveryDeadline)));
        Assert.All(rest, item => Assert.Equal(OrderKinds.Milestone, item.Kind));
    }
}
