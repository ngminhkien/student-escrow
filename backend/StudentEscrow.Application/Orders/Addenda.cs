using System.ComponentModel.DataAnnotations;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Jobs;
using StudentEscrow.Domain.Orders;

namespace StudentEscrow.Application.Orders;

public sealed class ProposeAddendumRequest
{
    public long PriceVnd { get; init; }
    public int DeliveryDays { get; init; }
    [Required, StringLength(4000)] public string Description { get; init; } = "";
    [Required, StringLength(4000)] public string AcceptanceCriteria { get; init; } = "";
}

public sealed class DecideAddendumRequest
{
    public bool Accept { get; init; }
}

public sealed record AddendumView(Guid Id, string ProposerRole, bool Mine, bool CanDecide, string AmountWei, string Description, string AcceptanceCriteria,
    int DeliveryDays, string Status, Guid? DraftId, long ChainBlock, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

// Terms of the order an accepted proposal becomes. Parties, Arbiter, product type and review time follow the original order.
public sealed record AddendumDraftTerms(string AmountWei, string Description, string AcceptanceCriteria, long DeliveryDeadline);

public static class AddendumRules
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Rejected = "Rejected";
    public const string Expired = "Expired";
    public const int MaxPerOrder = 3;
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public static void Validate(ProposeAddendumRequest request)
    {
        JobRules.Price(request.PriceVnd, "Giá đơn phát sinh");
        JobRules.Duration(request.DeliveryDays, JobUnits.Days, review: false);
        if (string.IsNullOrWhiteSpace(request.Description) || string.IsNullOrWhiteSpace(request.AcceptanceCriteria))
            throw new ApplicationError("INVALID_ADDENDUM", "Nhập mô tả và tiêu chí nghiệm thu của phần phát sinh.", 400);
    }

    // Expiry is worked out on read, so no timer has to mark old proposals.
    public static string Status(OrderAddendum item, DateTimeOffset now) =>
        item.Status == Pending && item.ExpiresAt <= now ? Expired : item.Status;

    public static bool CanDecide(OrderAddendum item, Guid userId, string role, DateTimeOffset now) =>
        Status(item, now) == Pending && item.ProposerUserId != userId && role is ChatRules.Buyer or ChatRules.Seller;

    public static AddendumView ToView(OrderAddendum item, Guid userId, string role, DateTimeOffset now) =>
        new(item.Id, item.ProposerRole, item.ProposerUserId == userId, CanDecide(item, userId, role, now), item.AmountWei, item.Description,
            item.AcceptanceCriteria, item.DeliveryDays, Status(item, now), item.DraftId, item.ChainBlock, item.CreatedAt, item.ExpiresAt);
}
