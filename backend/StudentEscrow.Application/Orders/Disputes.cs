using StudentEscrow.Application.Common;

namespace StudentEscrow.Application.Orders;

public sealed class OpenDisputeRequest
{
    public string Reason { get; init; } = "";
    public string? Detail { get; init; }
}

public sealed class EvidenceRequest
{
    // Buyer, Seller or Both.
    public string RequestedFrom { get; init; } = "";
    public string? Text { get; init; }
    public int DueHours { get; init; }
}

public sealed class RulingRequest
{
    public int SellerShareBps { get; init; }
    public string? Text { get; init; }
}

// RulingMatchesChain: null until the order is resolved, then whether the share paid on chain is the share written here.
public sealed record DisputeView(string OpenedByRole, string Reason, string ReasonLabel, string Detail, DateTimeOffset CreatedAt,
    int? RulingSellerShareBps, string? RulingText, DateTimeOffset? RuledAt, bool? RulingMatchesChain = null);

public sealed record DossierFile(Guid Id, string Kind, string FileName, long Length, string Sha256, string UploadedByRole, DateTimeOffset CreatedAt, bool? MatchesDeliveryHash);
public sealed record DossierDownload(string FileName, string Kind, string Role, DateTimeOffset DownloadedAt);
public sealed record DossierEvent(string Name, long BlockNumber, string TransactionHash, long? BlockTimestamp);
public sealed record DossierAddendum(string ProposerRole, string AmountWei, string Description, string AcceptanceCriteria, int DeliveryDays, string Status, DateTimeOffset CreatedAt);
// Everything an Arbiter weighs, on one page (plan 4.9). Advisory risk is not here: it stays on its own Admin-only endpoint.
public sealed record DisputeDossier(string State, string Description, string AcceptanceCriteria, string? Category, string? ProductType, string AmountWei,
    long DeliveryDeadline, long ReviewWindow, long? ReviewDeadline, string? DeliveryHash, string StandardTermsVersion, string TermsHash, string? JobTitle,
    DisputeView? Dispute, IReadOnlyList<DossierFile> Files, IReadOnlyList<DossierDownload> Downloads, IReadOnlyList<DossierEvent> Events,
    IReadOnlyList<DossierAddendum> Addenda, int MessageCount, int EvidenceRequestCount);

// Messages only the system writes. People cannot send these kinds, so they can be trusted as records.
public static class ChatKinds
{
    public const string System = "System";
    public const string DisputeOpened = "dispute-opened";
    public const string EvidenceRequest = "evidence-request";
    public const string Ruling = "ruling";
}

public static class DisputeRules
{
    public const int MaxDetailLength = 2000;
    public const int MaxDueHours = 168;
    public const string Both = "Both";
    // Plan 4.9.
    public static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>
    {
        ["not_delivered"] = "Không giao hàng",
        ["wrong_requirements"] = "File không đúng yêu cầu",
        ["broken_or_missing"] = "File lỗi hoặc thiếu",
        ["other"] = "Khác"
    };

    // The chain allows a dispute only from these states, and only a Buyer or Seller may raise one.
    public static bool CanOpen(string role, string state) =>
        role is ChatRules.Buyer or ChatRules.Seller && state is "Funded" or "Delivered" or "Disputed";

    public static (string Reason, string Detail) Validate(OpenDisputeRequest request)
    {
        var detail = request.Detail?.Trim() ?? "";
        if (!Reasons.ContainsKey(request.Reason ?? ""))
            throw new ApplicationError("INVALID_DISPUTE_REASON", "Hãy chọn lý do tranh chấp.", 400);
        if (detail.Length < 10)
            throw new ApplicationError("DISPUTE_DETAIL_REQUIRED", "Hãy mô tả vấn đề, ít nhất 10 ký tự.", 400);
        if (detail.Length > MaxDetailLength)
            throw new ApplicationError("DISPUTE_DETAIL_TOO_LONG", $"Mô tả không vượt quá {MaxDetailLength} ký tự.", 400);
        return (request.Reason!, detail);
    }

    public static (string From, string Text, TimeSpan Due) Validate(EvidenceRequest request)
    {
        var text = request.Text?.Trim() ?? "";
        if (request.RequestedFrom is not (ChatRules.Buyer or ChatRules.Seller or Both))
            throw new ApplicationError("INVALID_EVIDENCE_TARGET", "Hãy chọn bên cần nộp bằng chứng.", 400);
        if (text.Length < 5 || text.Length > ChatRules.MaxTextLength)
            throw new ApplicationError("INVALID_EVIDENCE_TEXT", $"Nội dung yêu cầu từ 5 đến {ChatRules.MaxTextLength} ký tự.", 400);
        if (request.DueHours is < 1 or > MaxDueHours)
            throw new ApplicationError("INVALID_EVIDENCE_DUE", $"Hạn nộp từ 1 đến {MaxDueHours} giờ.", 400);
        return (request.RequestedFrom, text, TimeSpan.FromHours(request.DueHours));
    }

    public const int MinRulingLength = 20;

    public static (int Bps, string Text) Validate(RulingRequest request)
    {
        var text = request.Text?.Trim() ?? "";
        if (request.SellerShareBps is < 0 or > 10_000)
            throw new ApplicationError("INVALID_SHARE", "Tỷ lệ Seller phải từ 0 đến 100%.", 400);
        if (text.Length < MinRulingLength || text.Length > MaxDetailLength)
            throw new ApplicationError("INVALID_RULING_TEXT", $"Lý do phân xử từ {MinRulingLength} đến {MaxDetailLength} ký tự.", 400);
        return (request.SellerShareBps, text);
    }

    // The contract pays the Seller amount × bps / 10000 before the fee, so the fee plus the Seller's net gives the share back exactly.
    public static bool PaidShareIs(string amountWei, string sellerNetWei, string feeWei, int bps) =>
        System.Numerics.BigInteger.Parse(sellerNetWei) + System.Numerics.BigInteger.Parse(feeWei)
        == System.Numerics.BigInteger.Parse(amountWei) * bps / 10_000;

    public static string RoleLabel(string role) => role switch
    {
        ChatRules.Buyer => "Buyer", ChatRules.Seller => "Seller", Both => "cả Buyer và Seller", _ => role
    };

    public static string OpenedText(string role, string reason, string detail) =>
        $"{RoleLabel(role)} mở tranh chấp. Lý do: {Reasons[reason]}. Mô tả: {detail}";
}
