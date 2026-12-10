namespace StudentEscrow.Domain.Kyc;

public static class KycStatus
{
    // CCCD read, face not yet sent. Replaced by the next document upload; never reviewed.
    public const string Draft = "DRAFT";
    public const string Pending = "PENDING";
    public const string Verified = "VERIFIED";
    public const string Rejected = "REJECTED";
    // States that hold a CCCD: a second account cannot use the same card while one of these exists.
    public static readonly string[] Holding = [Pending, Verified];
}

public static class KycMethod
{
    public const string Mock = "Mock";
    // Plan 12.5 option A: webcam with challenges. B: uploaded selfie, never approved automatically.
    public const string Webcam = "Webcam";
    public const string Upload = "Upload";
}

// One row per attempt. A user has at most one row that is not REJECTED; rejected attempts stay as history.
// Images never live here: they are encrypted files under .runtime/kyc, deleted when the attempt is decided.
public sealed class KycSubmission
{
    private KycSubmission() { }

    // Development mock, kept for seed data and tests.
    public KycSubmission(Guid id, Guid userId, Guid walletLinkId, string fullName, string studentNumber,
        string documentReference, string selfieReference, DateTimeOffset submittedAt)
    {
        Id = id;
        UserId = userId;
        WalletLinkId = walletLinkId;
        FullName = fullName;
        StudentNumber = studentNumber;
        DocumentReference = documentReference;
        SelfieReference = selfieReference;
        SubmittedAt = submittedAt;
        Method = KycMethod.Mock;
        Status = KycStatus.Pending;
    }

    public static KycSubmission FromDocument(Guid id, Guid userId, string fullName, DateOnly dateOfBirth, string cccdLast4,
        byte[] cccdHmac, bool qrRead, string? flags, DateTimeOffset at) => new()
    {
        Id = id, UserId = userId, FullName = fullName, DateOfBirth = dateOfBirth, CccdLast4 = cccdLast4, CccdHmac = cccdHmac,
        QrRead = qrRead, Flags = flags, Status = KycStatus.Draft, SubmittedAt = at
    };

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid? WalletLinkId { get; private set; }
    public string FullName { get; private set; } = string.Empty;
    public string? StudentNumber { get; private set; }
    public string? DocumentReference { get; private set; }
    public string? SelfieReference { get; private set; }
    public string Status { get; private set; } = KycStatus.Draft;
    public string? Method { get; private set; }
    public string? ReasonCode { get; private set; }
    public DateOnly? DateOfBirth { get; private set; }
    public string? CccdLast4 { get; private set; }
    public byte[]? CccdHmac { get; private set; }
    public bool QrRead { get; private set; }
    // Comma-separated checks that did not pass cleanly and send the attempt to an Admin, e.g. "manual-entry,edges".
    public string? Flags { get; private set; }
    // Option A: the challenges in the order asked, e.g. "blink,left,right"; frame-2..4 follow this order.
    public string? Challenge { get; private set; }
    public bool? LivenessPassed { get; private set; }
    // Anti-spoofing probability that the face is real (higher = real), despite the column's name.
    public double? SpoofScore { get; private set; }
    public double? MatchScore { get; private set; }
    public double? MatchThreshold { get; private set; }
    public string? ModelVersion { get; private set; }
    // What the face models measured (JSON, no image or face vector), for the Admin and for calibrating thresholds.
    public string? FaceReport { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
    public DateTimeOffset? FaceSubmittedAt { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public string? ReviewNote { get; private set; }
    public DateTimeOffset? ImagesDeletedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void ApplyMockDecision(bool documentPassed, bool selfiePassed, DateTimeOffset reviewedAt)
    {
        if (Status != KycStatus.Pending)
        {
            throw new InvalidOperationException("Only pending submissions can be reviewed.");
        }

        Status = documentPassed && selfiePassed ? KycStatus.Verified : KycStatus.Rejected;
        ReasonCode = !documentPassed ? "MOCK_DOCUMENT_FAILED" : !selfiePassed ? "MOCK_SELFIE_FAILED" : null;
        ReviewedAt = reviewedAt;
    }

    public void SubmitFace(string method, DateTimeOffset at, string? challenge = null)
    {
        if (Status != KycStatus.Draft) throw new InvalidOperationException("Only a draft takes a face.");
        Method = method;
        Challenge = challenge;
        FaceSubmittedAt = at;
        Status = KycStatus.Pending;
    }

    // Scores from the face models (plan 12.5, 12c). Recorded whatever the outcome, so refused attempts stay explainable.
    public void RecordFaceCheck(bool? livenessPassed, double? spoofScore, double? matchScore, double matchThreshold, string modelVersion, string report)
    {
        LivenessPassed = livenessPassed;
        SpoofScore = spoofScore;
        MatchScore = matchScore;
        MatchThreshold = matchThreshold;
        ModelVersion = modelVersion;
        FaceReport = report;
    }

    public void AddFlag(string flag) =>
        Flags = string.IsNullOrEmpty(Flags) ? flag : Flags.Split(',').Contains(flag) ? Flags : $"{Flags},{flag}";

    // System decisions (under 18) have no reviewer; Admin decisions carry who and why.
    public void Decide(bool approve, string? reasonCode, Guid? reviewer, string? note, DateTimeOffset at)
    {
        if (Status is not (KycStatus.Pending or KycStatus.Draft)) throw new InvalidOperationException("This attempt is already decided.");
        Status = approve ? KycStatus.Verified : KycStatus.Rejected;
        ReasonCode = reasonCode;
        ReviewedByUserId = reviewer;
        ReviewNote = note;
        ReviewedAt = at;
    }

    public void MarkImagesDeleted(DateTimeOffset at) => ImagesDeletedAt ??= at;
}

public sealed class KycReviewLog
{
    public long Id { get; set; }
    public Guid SubmissionId { get; set; }
    public Guid? AdminUserId { get; set; }
    public string Decision { get; set; } = string.Empty;
    public string? ReasonCode { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset At { get; set; }
}

// Face thresholds set by an Admin from the calibration page (plan 12.5, 12d). The latest row applies; older rows stay as
// history. With no row, appsettings Kyc:Face applies. Kept by demo-run, like KYC results.
public sealed class KycThresholdChange
{
    public long Id { get; set; }
    public string Thresholds { get; set; } = string.Empty;
    public Guid AdminUserId { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset At { get; set; }
}
