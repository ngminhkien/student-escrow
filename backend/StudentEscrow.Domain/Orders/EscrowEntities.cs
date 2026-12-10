namespace StudentEscrow.Domain.Orders;

// Off-chain terms are immutable. Chain projections can always be rebuilt from the journal.
public sealed class OrderDraft
{
    public Guid Id { get; set; }
    public Guid BuyerUserId { get; set; }
    public Guid DeploymentId { get; set; }
    public string Buyer { get; set; } = "";
    public string Seller { get; set; } = "";
    public string Arbiter { get; set; } = "";
    public string Description { get; set; } = "";
    public string AcceptanceCriteria { get; set; } = "";
    public string AmountWei { get; set; } = "";
    public long DeliveryDeadline { get; set; }
    public long ReviewWindow { get; set; }
    public string ClientReference { get; set; } = "";
    public string TermsJson { get; set; } = "";
    public string TermsHash { get; set; } = "";
    public string StandardTermsVersion { get; set; } = "";
    public string? Category { get; set; }
    // What the Seller delivers (Application.Orders.ProductTypes). Null on withdrawals, which deliver no file.
    public string? ProductType { get; set; }
    // A MetaMask user selling ETH to the Accountant to be paid in VND. Kept out of the order list, analytics and risk scores.
    public bool IsWithdrawal { get; set; }
    // Set on extra work agreed on a funded order. The two orders share a chat room but not their money.
    public Guid? ParentDraftId { get; set; }
    // What this order is within its group (Application.Orders.OrderKinds): null for an ordinary order, else Addendum, Milestone or Warranty.
    public string? Kind { get; set; }
    // The milestone number, from 1. Null on orders that are not split.
    public int? Sequence { get; set; }
    // Software terms sealed from termsJson version 4. Null on older orders and on withdrawals.
    public string? License { get; set; }
    public string? Deliverables { get; set; }
    public int? SupportDays { get; set; }
    public int? RevisionRounds { get; set; }
    // The Buyer's recorded consent. The Seller's is the OrderAccepted event on chain.
    public DateTimeOffset? BuyerAcceptedTermsAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// What a party was shown, and the inputs behind it. Advisory record only; no order logic reads it.
public sealed class RiskAssessment
{
    public Guid Id { get; set; }
    public Guid DraftId { get; set; }
    public int? Score { get; set; }
    public string Level { get; set; } = "";
    public string ScoringSource { get; set; } = "";
    public string? ModelVersion { get; set; }
    public string FeatureVersion { get; set; } = "";
    public string? DataSource { get; set; }
    public string FeaturesJson { get; set; } = "";
    public DateTimeOffset EvaluatedAt { get; set; }
}

public sealed class OrderFile
{
    public Guid Id { get; set; }
    public Guid DraftId { get; set; }
    public Guid UploadedBy { get; set; }
    public string Kind { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Length { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public byte[] Content { get; set; } = [];
}

public sealed class ChainDeployment
{
    public Guid Id { get; set; }
    public long ChainId { get; set; }
    public string ContractAddress { get; set; } = "";
    public long DeploymentBlock { get; set; }
    public string DeploymentBlockHash { get; set; } = "";
    public string TransactionHash { get; set; } = "";
    public long LastBlock { get; set; }
    public string LastBlockHash { get; set; } = "";
    public string Status { get; set; } = "Syncing";
    public DateTimeOffset? CheckedAt { get; set; }
}

public sealed class ChainBlock
{
    public Guid DeploymentId { get; set; }
    public long Number { get; set; }
    public string Hash { get; set; } = "";
    // Unix seconds from the block header. 0 on blocks synced before this column existed.
    public long Timestamp { get; set; }
}

public sealed class ChainEvent
{
    public Guid DeploymentId { get; set; }
    public string TransactionHash { get; set; } = "";
    public int LogIndex { get; set; }
    public long BlockNumber { get; set; }
    public string BlockHash { get; set; } = "";
    public string Name { get; set; } = "";
    public string? OrderId { get; set; }
    public string Payload { get; set; } = "";
}

// Projection of the contract's approvedArbiters mapping, which cannot be enumerated on chain.
public sealed class ChainArbiter
{
    public Guid DeploymentId { get; set; }
    public string Address { get; set; } = "";
    public bool Approved { get; set; }
}

public sealed class ChainOrder
{
    public Guid DeploymentId { get; set; }
    public string OrderId { get; set; } = "";
    public string ClientReference { get; set; } = "";
    public string Buyer { get; set; } = "";
    public string Seller { get; set; } = "";
    public string Arbiter { get; set; } = "";
    public string AmountWei { get; set; } = "";
    public string TermsHash { get; set; } = "";
    public long DeliveryDeadline { get; set; }
    public long ReviewWindow { get; set; }
    public long? ReviewDeadline { get; set; }
    public string? DeliveryHash { get; set; }
    public string State { get; set; } = "Created";
    public string BuyerRefundWei { get; set; } = "0";
    public string SellerNetWei { get; set; } = "0";
    public string PlatformFeeWei { get; set; } = "0";
}
