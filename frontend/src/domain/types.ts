export type Session = { accessToken: string; expiresAt: string; user: { id: string; fullName: string; email: string } };
export type LinkedWallet = { linked: boolean; address: string | null; chainId: number | null; custodial?: boolean };
export type LedgerEntry = { id: string; type: string; amountWei: string; amountVnd: string; balanceAfterWei: string; orderId: string | null; transactionHash: string | null; note: string | null; createdAt: string };
export type WalletAccount = { custodial: boolean; address: string | null; balanceWei: string; balanceVnd: string; lockedWei: string; lockedVnd: string; vndPerEth: number; entries: LedgerEntry[] };
export type DepositStatus = "Pending" | "Succeeded" | "Failed" | "Cancelled" | "Expired";
export type Deposit = { id: string; amountVnd: number; amountWei: string; status: DepositStatus; gateway: string; gatewayTransactionId: string | null; createdAt: string; expiresAt: string; completedAt: string | null; payoutAddress?: string | null; payoutStatus?: DepositPayoutStatus | null; payoutTransactionHash?: string | null; payment?: BankPayment | null };
// How to pay a bank deposit through SePay. Present only while the request is open.
export type BankPayment = { bankName: string; accountNumber: string; accountName: string; code: string; qrUrl: string };
export type BankTransactionStatus = "Matched" | "Unmatched" | "Ignored" | "Resolved";
export type BankTransaction = { id: string; sepayId: number; transferType: string; amount: number; code: string | null; content: string | null; transactionDate: string | null; receivedAt: string; status: BankTransactionStatus; reason: string | null; depositRequestId: string | null; resolvedAt: string | null; note: string | null };
export type WithdrawalStatus = "Pending" | "Paid" | "Rejected" | "Cancelled";
export type Withdrawal = { id: string; amountVnd: number; amountWei: string; status: WithdrawalStatus; bankName: string; accountNumber: string; accountName: string; createdAt: string; processedAt: string | null; bankReference: string | null; reason: string | null; email?: string | null; fullName?: string | null;
  // MetaMask withdrawals only: the escrow order selling the ETH to the Accountant, and its chain state and deadlines (Unix seconds).
  draftId?: string | null; chainState?: OrderState | null; deliveryDeadline?: number | null; reviewDeadline?: number | null };
export type AccountingRole = { accountant: boolean; admin: boolean };
// Whole VND. See backend ReconciliationResponse for what each figure means.
export type Reconciliation = { bankIn: number; bankInToWallets: number; bankUnresolved: number; withdrawalsPaid: number; withdrawalsPending: number; ledgerBalances: number; lockedInOrders: number; bankHeld: number; owed: number; gap: number; nonBankCredits: number; leftThroughOrders: number; unexplained: number; withdrawalsToWallets: number; accountantHolds: number };
export type AdminChainOrder = { orderId: string; state: string; amountWei: string };
export type DepositPayoutStatus = "Queued" | "Sending" | "Sent";
export type AdminAccount = { userId: string; email: string; fullName: string; address: string; custodial: boolean; balanceWei: string; balanceVnd: string; chainBalanceWei: string; kycStatus: string; verifiedOnChain: boolean; approvedArbiter: boolean };
export type AdminAccounts = { accounts: AdminAccount[]; ledgerTotalWei: string; ledgerTotalVnd: string; treasuryWei: string; contractWei: string };
export type OrderAction = "create" | "accept" | "cancel" | "deposit" | "deliver" | "confirm" | "dispute" | "refund" | "claim" | "timeout" | "resolve";
export type KycStatus = "NOT_SUBMITTED" | "DRAFT" | "PENDING" | "VERIFIED" | "REJECTED";
export type Kyc = { status: string; isMock: boolean; reasonCode: string | null; maskedStudentNumber: string | null;
  method?: string | null; fullName?: string | null; dateOfBirth?: string | null; cccdLast4?: string | null; qrRead?: boolean;
  flags?: string | null; reasonLabel?: string | null; reviewNote?: string | null; submittedAt?: string | null; reviewedAt?: string | null };
export type ManualCccd = { number: string; fullName: string; dateOfBirth: string };
export type LivenessChallenge = { token: string; actions: ("left" | "right" | "blink")[]; expiresAt: string };
export type KycAdminRow = { id: string; email: string; accountName: string; fullName: string; dateOfBirth: string | null; age: number | null;
  cccdLast4: string | null; qrRead: boolean; method: string | null; challenge: string | null; flags: string | null; status: string; reasonCode: string | null;
  livenessPassed: boolean | null; spoofScore: number | null; matchScore: number | null; matchThreshold: number | null; submittedAt: string; reviewedAt: string | null };
export type KycReviewEntry = { decision: string; reasonCode: string | null; note: string | null; adminEmail: string | null; at: string };
export type KycAdminDetail = { submission: KycAdminRow; walletAddress: string | null; reviewNote: string | null; images: string[]; imagesDeletedAt: string | null; log: KycReviewEntry[];
  faceReport?: string | null; modelVersion?: string | null };
export type NetworkStatus = {
  status: string; deploymentId?: string; chainId?: string; contractAddress?: string;
  deploymentBlock?: number; deploymentBlockHash?: string; lastIndexedBlock?: number; checkedAt?: string;
};
export type Draft = {
  parentDraftId?: string | null;
  id: string; deploymentId: string; buyer: string; seller: string; arbiter: string;
  description: string; acceptanceCriteria: string; amountWei: string; deliveryDeadline: number;
  reviewWindow: number; clientReference: string; termsJson: string; termsHash: string; createdAt: string;
  standardTermsVersion: string; buyerAcceptedTermsAt?: string | null;
  // A MetaMask withdrawal: ETH sold to the Accountant. Only its Arbiter sees it among orders.
  isWithdrawal?: boolean;
  // domain/product.ts. Null on drafts sealed before the choice existed (source code) and on withdrawals.
  productType?: "source" | "document" | null;
  // GĐ 11, sealed from termsJson version 4. Null on older orders and on withdrawals.
  kind?: OrderKind | null; sequence?: number | null;
  license?: "transfer" | "license" | null; deliverables?: string | null; supportDays?: number | null; revisionRounds?: number | null;
};
export type OrderKind = "Addendum" | "Milestone" | "Warranty";
export type StandardTerms = { version: string; title: string; text: string; hash: string };
export type PartyLookup = { fullName: string; maskedEmail: string; address: string };
export type Arbiter = { fullName: string; address: string };
export type OrderParty = { fullName: string; maskedEmail: string };
export type OrderState = "Created" | "Accepted" | "Cancelled" | "Funded" | "Delivered" | "Completed" | "Disputed" | "Resolved" | "Refunded";
export type ChainOrder = {
  orderId: string; state: OrderState; deliveryHash: string | null; reviewDeadline: number | null;
  buyerRefundWei: string; sellerNetWei: string; platformFeeWei: string;
};
export type OrderFile = { id: string; kind: string; fileName: string; length: number; sha256: string; createdAt: string };
export type OrderView = {
  draft: Draft; chain: ChainOrder | null; termsMatch: boolean; syncStatus: string;
  lastIndexedBlock: number; checkedAt: string; files: OrderFile[]; deliveryFileMatchesChain: boolean;
  parties?: { buyer: OrderParty | null; seller: OrderParty | null; arbiter: OrderParty | null };
};
export type ChainEvent = { name: string; blockNumber: number; transactionHash: string; logIndex: number; payload: string };
export type ChatFile = { id: string; fileName: string; length: number };
export type ChatMessage = { seq: number; senderRole: string; mine: boolean; text: string; file: ChatFile | null; chainBlock: number; createdAt: string; kind?: string | null; requestedFrom?: string | null; dueAt?: string | null };
export type DisputeReason = "not_delivered" | "wrong_requirements" | "broken_or_missing" | "other";
export type DisputeCase = { openedByRole: string; reason: DisputeReason; reasonLabel: string; detail: string; createdAt: string; rulingSellerShareBps: number | null; rulingText: string | null; ruledAt: string | null; rulingMatchesChain?: boolean | null };
export type DisputeDossier = { state: string; description: string; acceptanceCriteria: string; category: string | null; productType: string | null; amountWei: string; deliveryDeadline: number; reviewWindow: number; reviewDeadline: number | null; deliveryHash: string | null; standardTermsVersion: string; termsHash: string; jobTitle: string | null; dispute: DisputeCase | null;
  files: { id: string; kind: string; fileName: string; length: number; sha256: string; uploadedByRole: string; createdAt: string; matchesDeliveryHash: boolean | null }[];
  downloads: { fileName: string; kind: string; role: string; downloadedAt: string }[];
  events: { name: string; blockNumber: number; transactionHash: string; blockTimestamp: number | null }[];
  addenda: { proposerRole: string; amountWei: string; description: string; acceptanceCriteria: string; deliveryDays: number; status: string; createdAt: string }[];
  messageCount: number; evidenceRequestCount: number };
export type EvidenceRequest = { requestedFrom: "Buyer" | "Seller" | "Both"; text: string; dueHours: number };
export type ChatEvent = { name: string; blockNumber: number; logIndex: number; addendum?: boolean };
export type Addendum = { id: string; proposerRole: string; mine: boolean; canDecide: boolean; amountWei: string; description: string; acceptanceCriteria: string; deliveryDays: number; status: "Pending" | "Accepted" | "Rejected" | "Expired"; draftId: string | null; chainBlock: number; createdAt: string; expiresAt: string };
export type ProposeAddendumRequest = { priceVnd: number; deliveryDays: number; description: string; acceptanceCriteria: string };
export type ChatPage = { role: string; state: string; canSend: boolean; latestSeq: number; messages: ChatMessage[]; events: ChatEvent[]; addenda?: Addendum[]; dispute?: DisputeCase | null;
  amendments?: Amendment[]; previews?: Preview[] };
export type ChatUnread = { draftId: string; count: number };
export type TxRecord = { hash: string; label: string; deploymentId: string; address: string; status: string; phase?: "pending" | "confirmed" | "failed" | "cancelled" | "unknown" };
export type RunAction = (label: string, action: () => Promise<void>, options?: { inlineError?: boolean }) => Promise<void>;
export interface LoginRequest { email: string; password: string }
export interface RegisterRequest extends LoginRequest { fullName: string; useExternalWallet?: boolean }
export interface WalletChallenge { challengeId: string; address: string; chainId: number; message: string; expiresAt: string }
export interface WalletChallengeRequest { address: string; chainId: number }
export interface WalletLinkRequest { challengeId: string; signature: string }
export interface KycSubmission { fullName: string; studentNumber: string; documentReference: string; selfieReference: string }
export interface CreateOrderRequest {
  sellerEmail: string; arbiter: string; acceptedTermsVersion: string; description: string; acceptanceCriteria: string;
  amountWei: string; deliveryDeadline: number; reviewWindow: number; category?: string; productType?: "source" | "document";
  license?: "transfer" | "license"; deliverables?: string; supportDays?: number; revisionRounds?: number; warranty?: boolean; milestones?: MilestoneRequest[];
}
export type MilestoneRequest = { description: string; acceptanceCriteria: string; amountWei: string; deliveryDeadline: number };
// GĐ 11. backend Application/Orders/SoftwareContract.cs.
export type Amendment = { id: string; draftId: string; proposerRole: string; mine: boolean; canDecide: boolean; title: string; content: string;
  status: "Pending" | "Accepted" | "Rejected" | "Expired"; number: number | null; previousHash: string | null; hash: string | null; chainBlock: number;
  createdAt: string; expiresAt: string; decidedAt: string | null };
export type Preview = { id: string; draftId: string; round: number; fileId: string; fileName: string; note: string; status: "Pending" | "Approved" | "ChangesRequested";
  buyerNote: string | null; canDecide: boolean; canRequestChanges: boolean; revisionRounds: number; chainBlock: number; createdAt: string; decidedAt: string | null };
export type ContractOrder = { id: string; kind: OrderKind | null; sequence: number | null; state: string; description: string; acceptanceCriteria: string; amountWei: string;
  deliveryDeadline: number; reviewWindow: number; productType: string | null; license: string | null; deliverables: string | null; supportDays: number | null;
  revisionRounds: number | null; standardTermsVersion: string; termsHash: string; currentHash: string; amendments: Amendment[]; previews: Preview[] };
export type ContractView = { roomId: string; role: string; parties: { buyer: OrderParty | null; seller: OrderParty | null; arbiter: OrderParty | null };
  orders: ContractOrder[]; generatedAt: string };

// Marketplace (plan 4.2). backend Application/Jobs/JobContracts.cs.
export type JobStatus = "Open" | "Assigned" | "Closed" | "Expired" | "Hidden";
export type OfferStatus = "Pending" | "Accepted" | "Withdrawn" | "Closed";
export type DurationUnit = "days" | "minutes";
export type JobOffer = {
  id: string; jobPostId: string; jobTitle: string; jobStatus: JobStatus; sellerName: string;
  priceVnd: number; duration: number; durationUnit: DurationUnit; message: string; status: OfferStatus; overBudget: boolean;
  createdAt: string; updatedAt: string; draftId: string | null;
};
export type JobPost = {
  id: string; title: string; description: string; acceptanceCriteria: string; productType: "source" | "document"; category: string;
  budgetVnd: number | null; duration: number; reviewDuration: number; durationUnit: DurationUnit; status: JobStatus;
  createdAt: string; expiresAt: string; buyerName: string; mine: boolean; offerCount: number;
  myOffer: JobOffer | null; draftId: string | null;
  // Every offer for the Buyer, only the caller's own for a Seller.
  offers: JobOffer[];
};
export type CreateJobRequest = {
  title: string; description: string; acceptanceCriteria: string; productType: "source" | "document"; category: string;
  budgetVnd: number | null; duration: number; reviewDuration: number; durationUnit: DurationUnit;
};

// eKYC calibration (plan 12.5, 12d). Admin only.
export type FaceThresholds = { matchPassAt: number; matchRejectBelow: number; livePassAt: number; liveRejectBelow: number;
  sameSessionAt: number; frontalWithin: number; turnAt: number; blinkRatio: number };
export type ThresholdState = { current: FaceThresholds; defaults: FaceThresholds; fromAdmin: boolean; modelsReady: boolean;
  history: { thresholds: FaceThresholds; adminEmail: string | null; note: string | null; at: string }[] };
export type ScoreSpread = { count: number; min: number | null; max: number | null; mean: number | null };
export type CalibrationResult = {
  people: { label: string; cardFace: boolean; photos: { name: string; faces: number; live: number | null; genuine: number | null; bestImpostor: number | null; bestImpostorOf: string | null }[] }[];
  fakes: { name: string; faces: number; live: number | null }[];
  suggestion: { thresholds: FaceThresholds; genuine: ScoreSpread; impostor: ScoreSpread; real: ScoreSpread; fake: ScoreSpread; notes: string[] };
  current: FaceThresholds };
export type KycScoreRow = { id: string; email: string; method: string | null; status: string; reasonCode: string | null; livenessPassed: boolean | null;
  live: number | null; match: number | null; flags: string | null; at: string };
// GĐ 8: a Seller's record on the current chain, for the Buyer choosing an offer. backend Application/Jobs/SellerProfile.cs.
export type SellerProfile = { fullName: string; memberSince: string; kycVerified: boolean; orders: number; completed: number; disputed: number; refunded: number;
  cancelled: number; active: number; completionPercent: number | null; completedVolumeWei: string;
  recent: { category: string | null; productType: string | null; state: string; amountWei: string }[] };
