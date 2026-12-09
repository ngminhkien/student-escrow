using System.ComponentModel.DataAnnotations;
using StudentEscrow.Domain.Kyc;

namespace StudentEscrow.Application.Kyc;

public sealed class KycRequest
{
    [Required, StringLength(100, MinimumLength = 2)]
    public string FullName { get; init; } = string.Empty;
    [Required, RegularExpression("^DEMO-[A-Z0-9-]{3,24}$")]
    public string StudentNumber { get; init; } = string.Empty;
    [Required, StringLength(32)]
    public string DocumentReference { get; init; } = string.Empty;
    [Required, StringLength(32)]
    public string SelfieReference { get; init; } = string.Empty;
}

public sealed record KycResponse(string Status, bool IsMock, bool WalletLinked, string? WalletAddress,
    string? MaskedStudentNumber, string? ReasonCode, DateTimeOffset? SubmittedAt, DateTimeOffset? ReviewedAt,
    string OnChainVerificationStatus = "NOT_IMPLEMENTED", bool CanCreateEscrow = false,
    string? Method = null, string? FullName = null, DateOnly? DateOfBirth = null, string? CccdLast4 = null,
    bool QrRead = false, string? Flags = null, string? ReasonLabel = null, string? ReviewNote = null, bool MockEnabled = false);

public sealed class KycSettings
{
    public bool EnableMockVerification { get; set; }
    // Base64 of 32 random bytes each; take precedence over the files, which Development creates on first use.
    public string ImageKey { get; set; } = string.Empty;
    public string ImageKeyFile { get; set; } = "../../.runtime/kyc-image.key";
    public string HmacKey { get; set; } = string.Empty;
    public string HmacKeyFile { get; set; } = "../../.runtime/kyc-hmac.key";
    // Encrypted images waiting for a decision. Ignored by git.
    public string StorageDirectory { get; set; } = "../../.runtime/kyc";
    public int MaxImageBytes { get; set; } = 10 * 1024 * 1024;
    // Measured on the image scaled to 1200 px on its longest side. Tune with real photos.
    public int MinLongSide { get; set; } = 900;
    public double MinSharpness { get; set; } = 40;
    public double MinBrightness { get; set; } = 50;
    public double MaxBrightness { get; set; } = 215;
    public double MaxEdgeDensity { get; set; } = 0.18;
    // Webcam frames (option A): a 720p webcam gives 1280 px. Softer than a phone photo, so blur only flags the attempt.
    public int MinFrameLongSide { get; set; } = 640;
    public double MinFrameSharpness { get; set; } = 10;
    // Face models (12c), fetched by scripts/fetch-kyc-models.ps1. Missing files: every attempt waits for an Admin.
    public string ModelDirectory { get; set; } = "../../.runtime/models";
    public FaceThresholds Face { get; set; } = new();
}

public interface IKycRepository
{
    // The attempt that is not REJECTED, else the latest rejected one.
    Task<KycSubmission?> FindAsync(Guid userId, CancellationToken cancellationToken);
    Task SaveAsync(KycSubmission submission, KycSubmission? previous, CancellationToken cancellationToken);
}

public interface IKycService
{
    Task<KycResponse> GetAsync(Guid userId, CancellationToken cancellationToken);
    Task<KycResponse> SubmitAsync(Guid userId, KycRequest request, CancellationToken cancellationToken);
}
