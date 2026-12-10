using System.ComponentModel.DataAnnotations;
using StudentEscrow.Domain.Orders;

namespace StudentEscrow.Application.Orders;

public sealed class CreateDraftRequest
{
    [Required, EmailAddress, StringLength(254)] public string SellerEmail { get; init; } = "";
    // Must come from the platform's Arbiter list.
    [Required, StringLength(42, MinimumLength = 42)] public string Arbiter { get; init; } = "";
    [Required, StringLength(32)] public string AcceptedTermsVersion { get; init; } = "";
    [StringLength(32)] public string? Category { get; init; }
    // ProductTypes: source (.zip) or document (.pdf, .docx, .pptx). Omitted means source.
    [StringLength(16)] public string? ProductType { get; init; }
    [Required, StringLength(4000)] public string Description { get; init; } = "";
    [Required, StringLength(4000)] public string AcceptanceCriteria { get; init; } = "";
    [Required, RegularExpression("^[1-9][0-9]{0,37}$")] public string AmountWei { get; init; } = "";
    public long DeliveryDeadline { get; init; }
    [Range(1, 31536000)] public long ReviewWindow { get; init; }
    // Software terms (termsJson version 4, plan 12.3 F). Omitted means: ownership passes to the Buyer, 2 change requests, no support period.
    [StringLength(16)] public string? License { get; init; }
    [StringLength(2000)] public string? Deliverables { get; init; }
    public int? SupportDays { get; init; }
    public int? RevisionRounds { get; init; }
    // Hold back 10% as a separate warranty order (12.3 D). The amount above is the total.
    public bool Warranty { get; init; }
    // Milestones 2 and 3 (12.3 E). The fields above are milestone 1.
    public List<MilestoneRequest>? Milestones { get; init; }
}

public sealed class OrderActionRequest
{
    [Required, StringLength(16)] public string Action { get; init; } = "";
    public int? SellerShareBps { get; init; }
    [StringLength(32)] public string? AcceptedTermsVersion { get; init; }
}

public sealed class PartyLookupRequest
{
    [Required, EmailAddress, StringLength(254)] public string Email { get; init; } = "";
}

public sealed record PartyLookupResponse(string FullName, string MaskedEmail, string Address);
public sealed record ArbiterResponse(string FullName, string Address);
public sealed record OrderParty(string FullName, string MaskedEmail);
public sealed record OrderParties(OrderParty? Buyer, OrderParty? Seller, OrderParty? Arbiter);
public sealed record StandardTermsResponse(string Version, string Title, string Text, string Hash);

public sealed class AdminArbiterRequest
{
    [Required, StringLength(42, MinimumLength = 42)] public string Address { get; init; } = "";
    public bool Approved { get; init; }
}

public sealed record ChainActionResponse(string TransactionHash);

public sealed class AdminVerificationRequest
{
    [Required, StringLength(42, MinimumLength = 42)] public string Address { get; init; } = "";
    public bool Verified { get; init; }
}

public sealed class AdminRoleRequest
{
    [Required, StringLength(42, MinimumLength = 42)] public string Address { get; init; } = "";
    public bool Grant { get; init; }
}

public sealed class AdminCreditRequest
{
    [Required, StringLength(42, MinimumLength = 42)] public string Address { get; init; } = "";
    [Range(1, StudentEscrow.Application.Wallets.ExchangeRate.MaxCreditVnd)] public long AmountVnd { get; init; }
    // Chosen by the client once per credit, so a repeated request cannot pay twice.
    public Guid Reference { get; init; }
    [StringLength(200)] public string? Note { get; init; }
}

public sealed record AdminAccountResponse(Guid UserId, string Email, string FullName, string Address, bool Custodial,
    string BalanceWei, string BalanceVnd, string ChainBalanceWei, string KycStatus, bool VerifiedOnChain, bool ApprovedArbiter);
public sealed record AdminChainOrderResponse(string OrderId, string State, string AmountWei);
public sealed record AdminAccountsResponse(IReadOnlyList<AdminAccountResponse> Accounts, string LedgerTotalWei, string LedgerTotalVnd,
    string TreasuryWei, string ContractWei);

public sealed record FileSummary(Guid Id, string Kind, string FileName, long Length, string Sha256, DateTimeOffset CreatedAt);
public sealed record OrderView(OrderDraft Draft, ChainOrder? Chain, bool TermsMatch,
    string SyncStatus, long LastIndexedBlock, DateTimeOffset? CheckedAt, IReadOnlyList<FileSummary> Files,
    bool DeliveryFileMatchesChain, OrderParties Parties);

// What an accepted marketplace offer turns into (plan 4.2). The deadline is absolute; the service picks the Arbiter.
public sealed record JobDraftTerms(string AmountWei, string Description, string AcceptanceCriteria, string ProductType, string Category,
    long DeliveryDeadline, long ReviewWindow);

public interface IOrderService
{
    // The order behind an accepted offer. Added to the context unsaved, so the caller stores it with the offer.
    Task<OrderDraft> PrepareJobAsync(Guid buyerUserId, Guid sellerUserId, JobDraftTerms terms, CancellationToken ct);
    // The order behind an accepted proposal for extra work. Added to the context unsaved, so the caller stores it with the proposal.
    Task<OrderDraft> PrepareAddendumAsync(OrderDraft parent, AddendumDraftTerms terms, CancellationToken ct);
    Task<OrderView> CreateAsync(Guid userId, CreateDraftRequest request, CancellationToken ct);
    Task<OrderDraft> PrepareWithdrawalAsync(Guid userId, string accountantEmail, string amountWei, string description,
        string acceptanceCriteria, long deliveryDeadline, long reviewWindow, CancellationToken ct);
    Task<PartyLookupResponse> FindPartyAsync(Guid userId, string email, CancellationToken ct);
    Task<IReadOnlyList<ArbiterResponse>> ArbitersAsync(CancellationToken ct);
    Task<IReadOnlyList<OrderView>> ListAsync(Guid userId, int skip, CancellationToken ct);
    Task<OrderView> GetAsync(Guid userId, Guid id, CancellationToken ct);
    Task<IReadOnlyList<ChainEvent>> HistoryAsync(Guid userId, Guid id, int skip, CancellationToken ct);
    Task<FileSummary> UploadAsync(Guid userId, Guid id, string kind, string name, Stream content, CancellationToken ct);
    Task<OrderFile> DownloadAsync(Guid userId, Guid id, Guid fileId, CancellationToken ct);
}
