namespace StudentEscrow.Domain.Orders;

// One party's proposal for extra work on a funded order. Accepting it drafts a separate order with its own money and deadline.
public sealed class OrderAddendum
{
    public Guid Id { get; set; }
    public Guid RootDraftId { get; set; }
    public Guid ProposerUserId { get; set; }
    public string ProposerRole { get; set; } = "";
    public string AmountWei { get; set; } = "";
    public string Description { get; set; } = "";
    public string AcceptanceCriteria { get; set; } = "";
    public int DeliveryDays { get; set; }
    public string Status { get; set; } = "";
    // Set once accepted: the order this proposal became.
    public Guid? DraftId { get; set; }
    // Places the card among chat messages, for the same reason as ChatMessage.ChainBlock.
    public long ChainBlock { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}
