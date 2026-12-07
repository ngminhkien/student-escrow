namespace StudentEscrow.Domain.Orders;

// Why a party disputed an order, and the Arbiter's written ruling. One per order; the chain holds the money and the share.
// The opener is empty when the dispute was raised on chain without a reason (before reasons existed, or straight from a wallet).
public sealed class DisputeCase
{
    public Guid Id { get; set; }
    public Guid DraftId { get; set; }
    public Guid? OpenedByUserId { get; set; }
    public string OpenedByRole { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Detail { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? RuledByUserId { get; set; }
    public int? RulingSellerShareBps { get; set; }
    public string? RulingText { get; set; }
    // When the Arbiter wrote the ruling, which it does just before signing resolveDispute with the same share.
    public DateTimeOffset? RuledAt { get; set; }
}

// Who downloaded which order file and when: what an Arbiter weighs when a Buyer disputes a digital product it already has.
public sealed class FileDownloadLog
{
    public long Id { get; set; }
    public Guid FileId { get; set; }
    public Guid DraftId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "";
    public DateTimeOffset DownloadedAt { get; set; }
}
