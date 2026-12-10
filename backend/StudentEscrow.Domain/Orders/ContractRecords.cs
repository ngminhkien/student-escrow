namespace StudentEscrow.Domain.Orders;

// A change to scope, criteria or technology that both parties agreed to in chat. Money and deadlines stay as on chain.
// Once accepted the record is never edited: its hash covers the order's terms hash and the previous amendment's hash.
public sealed class ContractAmendment
{
    public Guid Id { get; set; }
    public Guid DraftId { get; set; }
    // The chat room the card shows in: the original order of the group.
    public Guid RoomDraftId { get; set; }
    public Guid ProposerUserId { get; set; }
    public string ProposerRole { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string Status { get; set; } = "";
    // Set on acceptance: the position among this order's accepted amendments, and the hash chain.
    public int? Number { get; set; }
    public string? PreviousHash { get; set; }
    public string? Hash { get; set; }
    public long ChainBlock { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}

// A preview the Seller posts before delivering on chain, and the Buyer's answer. The number of change requests is set by the terms.
public sealed class PreviewRound
{
    public Guid Id { get; set; }
    public Guid DraftId { get; set; }
    public Guid RoomDraftId { get; set; }
    public int Round { get; set; }
    public Guid FileId { get; set; }
    public string Note { get; set; } = "";
    public string Status { get; set; } = "";
    public string? BuyerNote { get; set; }
    public long ChainBlock { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}
