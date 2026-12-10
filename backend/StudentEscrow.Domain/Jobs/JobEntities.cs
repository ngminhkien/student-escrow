namespace StudentEscrow.Domain.Jobs;

// A Buyer's request on the marketplace (plan 4.2). It has no Seller yet, so it cannot be an OrderDraft:
// the draft, with its sealed terms, is created only when the Buyer picks an offer.
public static class JobStatus
{
    public const string Open = "Open";
    // An offer was picked and DraftId points at the order made from it.
    public const string Assigned = "Assigned";
    // Closed by the Buyer.
    public const string Closed = "Closed";
    // Nobody was picked before ExpiresAt.
    public const string Expired = "Expired";
    // Hidden by the Admin for breaking the rules (plan 6, GĐ 13).
    public const string Hidden = "Hidden";
}

public static class OfferStatus
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Withdrawn = "Withdrawn";
    // Another offer was picked, or the request closed or expired.
    public const string Closed = "Closed";
}

public sealed class JobPost
{
    public Guid Id { get; set; }
    public Guid BuyerUserId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string AcceptanceCriteria { get; set; } = "";
    // Application.Orders.ProductTypes; sealed into the order's terms when an offer is picked.
    public string ProductType { get; set; } = "";
    public string Category { get; set; } = "";
    // For reference only: an offer above it is flagged, not refused.
    public long? BudgetVnd { get; set; }
    // Delivery time the Buyer hopes for and the review window, both counted in DurationUnit.
    public int Duration { get; set; }
    public int ReviewDuration { get; set; }
    // "days", or "minutes" where Jobs:AllowMinutes is on (Development, for trying the flow).
    public string DurationUnit { get; set; } = "days";
    public string Status { get; set; } = JobStatus.Open;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? DraftId { get; set; }
}

// One per Seller and request. The Seller may change it while it is Pending and the request is Open.
public sealed class JobOffer
{
    public Guid Id { get; set; }
    public Guid JobPostId { get; set; }
    public Guid SellerUserId { get; set; }
    public long PriceVnd { get; set; }
    // Delivery time in the request's DurationUnit.
    public int Duration { get; set; }
    public string Message { get; set; } = "";
    public string Status { get; set; } = OfferStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? DraftId { get; set; }
}
