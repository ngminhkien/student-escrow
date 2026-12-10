using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Orders;

namespace StudentEscrow.Application.Orders;

// GĐ 11 (plan 12.3). A demo of how a software deal is written down, not a legal contract: none of it changes the escrow contract.
public static class OrderKinds
{
    // Extra work agreed on a funded order (GĐ 6).
    public const string Addendum = "Addendum";
    // One part of an order split when it was created. Each part has its own money, deadline and delivery.
    public const string Milestone = "Milestone";
    // The share held back for the warranty period. Delivered once the main order is completed.
    public const string Warranty = "Warranty";
}

public static class Licenses
{
    // The Buyer owns the delivered work.
    public const string Transfer = "transfer";
    // The Seller keeps ownership and grants the Buyer a right to use it.
    public const string License = "license";

    public static string Normalize(string? value) => (value?.Trim().ToLowerInvariant() ?? "") switch
    {
        "" or Transfer => Transfer,
        License => License,
        _ => throw new ApplicationError("INVALID_LICENSE", "Chọn chuyển quyền sở hữu hoặc cấp quyền sử dụng.", 400)
    };
}

public sealed class MilestoneRequest
{
    [Required, StringLength(4000)] public string Description { get; init; } = "";
    [Required, StringLength(4000)] public string AcceptanceCriteria { get; init; } = "";
    [Required, RegularExpression("^[1-9][0-9]{0,37}$")] public string AmountWei { get; init; } = "";
    public long DeliveryDeadline { get; init; }
}

public sealed class ProposeAmendmentRequest
{
    [Required, StringLength(200)] public string Title { get; init; } = "";
    [Required, StringLength(4000)] public string Content { get; init; } = "";
}

public sealed class DecideAmendmentRequest
{
    public bool Accept { get; init; }
}

public sealed class SubmitPreviewRequest
{
    public Guid FileId { get; init; }
    [StringLength(2000)] public string? Note { get; init; }
}

public sealed class DecidePreviewRequest
{
    public bool Approve { get; init; }
    [StringLength(2000)] public string? Note { get; init; }
}

public sealed record AmendmentView(Guid Id, Guid DraftId, string ProposerRole, bool Mine, bool CanDecide, string Title, string Content, string Status,
    int? Number, string? PreviousHash, string? Hash, long ChainBlock, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? DecidedAt);

public sealed record PreviewView(Guid Id, Guid DraftId, int Round, Guid FileId, string FileName, string Note, string Status, string? BuyerNote,
    bool CanDecide, bool CanRequestChanges, int RevisionRounds, long ChainBlock, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt);

public sealed record ContractOrderView(Guid Id, string? Kind, int? Sequence, string State, string Description, string AcceptanceCriteria, string AmountWei,
    long DeliveryDeadline, long ReviewWindow, string? ProductType, string? License, string? Deliverables, int? SupportDays, int? RevisionRounds,
    string StandardTermsVersion, string TermsHash, string CurrentHash, IReadOnlyList<AmendmentView> Amendments, IReadOnlyList<PreviewView> Previews);

public sealed record ContractView(Guid RoomId, string Role, OrderParties Parties, IReadOnlyList<ContractOrderView> Orders, DateTimeOffset GeneratedAt);

public static class ContractRules
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Rejected = "Rejected";
    public const string Expired = "Expired";
    public const string Approved = "Approved";
    public const string ChangesRequested = "ChangesRequested";

    public const int MaxMilestones = 3;
    public const int WarrantyPercent = 10;
    public const int DefaultRevisionRounds = 2;
    public const int MaxRevisionRounds = 5;
    public const int MaxSupportDays = 365;
    public const int MaxDeliverablesLength = 2000;
    public const int MaxAmendments = 10;
    public const int MaxPreviewFiles = MaxRevisionRounds + 1;
    public static readonly TimeSpan AmendmentLifetime = TimeSpan.FromHours(24);

    // An order whose review window is under a day is a demo order timed in seconds; its warranty then runs in minutes (plan 12.6).
    private const long Day = 86_400;
    public static long WarrantyReview(long mainReviewWindow) => mainReviewWindow < Day ? 14 * 60 : 14 * Day;
    // Time the Seller has, after the main order's last possible review moment, to start the warranty before the Buyer may reclaim it.
    public static long WarrantyStartWindow(long mainReviewWindow) => mainReviewWindow < Day ? Day : 7 * Day;

    public static void Validate(CreateDraftRequest request, long now)
    {
        Licenses.Normalize(request.License);
        if (request.RevisionRounds is < 0 or > MaxRevisionRounds)
            throw new ApplicationError("INVALID_TERMS", $"Số vòng sửa từ 0 đến {MaxRevisionRounds}.", 400);
        if (request.SupportDays is < 0 or > MaxSupportDays)
            throw new ApplicationError("INVALID_TERMS", $"Thời hạn hỗ trợ từ 0 đến {MaxSupportDays} ngày.", 400);
        if ((request.Deliverables?.Length ?? 0) > MaxDeliverablesLength)
            throw new ApplicationError("INVALID_TERMS", $"Danh sách bàn giao tối đa {MaxDeliverablesLength} ký tự.", 400);
        var milestones = request.Milestones ?? [];
        if (milestones.Count == 0)
        {
            if (request.Warranty) WarrantyShare(request.AmountWei);
            return;
        }
        if (request.Warranty)
            throw new ApplicationError("INVALID_TERMS", "Đơn chia mốc không dùng giữ lại bảo hành: mỗi mốc đã có thời gian nghiệm thu riêng.", 400);
        if (milestones.Count > MaxMilestones - 1)
            throw new ApplicationError("INVALID_TERMS", $"Một đơn chia tối đa {MaxMilestones} mốc.", 400);
        var previous = request.DeliveryDeadline;
        foreach (var milestone in milestones)
        {
            if (string.IsNullOrWhiteSpace(milestone.Description) || string.IsNullOrWhiteSpace(milestone.AcceptanceCriteria)
                || milestone.Description.Length > 4000 || milestone.AcceptanceCriteria.Length > 4000 || !PositiveWei(milestone.AmountWei))
                throw new ApplicationError("INVALID_TERMS", "Mỗi mốc cần nội dung, tiêu chí nghiệm thu và số tiền lớn hơn 0.", 400);
            if (milestone.DeliveryDeadline <= previous || milestone.DeliveryDeadline <= now)
                throw new ApplicationError("INVALID_TERMS", "Hạn giao của mốc sau phải muộn hơn mốc trước.", 400);
            previous = milestone.DeliveryDeadline;
        }
    }

    private static bool PositiveWei(string value) =>
        BigInteger.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0 && amount < BigInteger.Pow(10, 38)
        && amount.ToString(CultureInfo.InvariantCulture) == value;

    // The held-back share, in wei. The total must be a multiple of 1.000 ₫ so that the share is a multiple of 100 ₫, like every price.
    public static BigInteger WarrantyShare(string totalWei)
    {
        var total = BigInteger.Parse(totalWei, CultureInfo.InvariantCulture);
        var step = new BigInteger(ExchangeRate.WeiPerVnd) * 1000;
        if (total % step != 0)
            throw new ApplicationError("INVALID_TERMS", "Giữ lại bảo hành cần tổng tiền là bội số của 1.000 ₫.", 400);
        return total * WarrantyPercent / 100;
    }

    public static string AmendmentStatus(ContractAmendment item, DateTimeOffset now) =>
        item.Status == Pending && item.ExpiresAt <= now ? Expired : item.Status;

    // Fixed property order, like termsJson. Each accepted amendment points at the one before it, the first at the order's terms hash.
    public static string AmendmentHash(ContractAmendment item, string termsHash) =>
        OrderRules.Hash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            version = 1, draftId = item.DraftId, termsHash, number = item.Number, previousHash = item.PreviousHash,
            title = item.Title, content = item.Content, proposerRole = item.ProposerRole, acceptedAt = item.DecidedAt?.ToUnixTimeSeconds()
        })));

    public static AmendmentView ToView(ContractAmendment item, Guid userId, string role, DateTimeOffset now)
    {
        var status = AmendmentStatus(item, now);
        return new(item.Id, item.DraftId, item.ProposerRole, item.ProposerUserId == userId,
            status == Pending && item.ProposerUserId != userId && role is ChatRules.Buyer or ChatRules.Seller,
            item.Title, item.Content, status, item.Number, item.PreviousHash, item.Hash, item.ChainBlock, item.CreatedAt, item.ExpiresAt, item.DecidedAt);
    }

    public static PreviewView ToView(PreviewRound item, string fileName, string role, int revisionRounds, int changesRequested) =>
        new(item.Id, item.DraftId, item.Round, item.FileId, fileName, item.Note, item.Status, item.BuyerNote,
            item.Status == Pending && role == ChatRules.Buyer, item.Status == Pending && role == ChatRules.Buyer && changesRequested < revisionRounds,
            revisionRounds, item.ChainBlock, item.CreatedAt, item.DecidedAt);
}
