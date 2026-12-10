namespace StudentEscrow.Application.Kyc;

// Admin calibration page (plan 12.5, 12d). Photos sent here are scored in memory and never stored.
public sealed record ThresholdChangeEntry(FaceThresholds Thresholds, string? AdminEmail, string? Note, DateTimeOffset At);

public sealed record ThresholdState(FaceThresholds Current, FaceThresholds Defaults, bool FromAdmin, bool ModelsReady,
    IReadOnlyList<ThresholdChangeEntry> History);

public sealed class ThresholdUpdateRequest
{
    public FaceThresholds? Thresholds { get; init; }
    public string? Note { get; init; }
}

public sealed record CalibrationPhoto(string Name, byte[] Bytes);

public sealed record CalibrationPerson(string Label, byte[]? Card, IReadOnlyList<CalibrationPhoto> Photos);

// Genuine: against the person's own card. BestImpostor: the highest score against any other person's card.
public sealed record CalibrationPhotoResult(string Name, int Faces, double? Live, double? Genuine, double? BestImpostor, string? BestImpostorOf);

public sealed record CalibrationPersonResult(string Label, bool CardFace, IReadOnlyList<CalibrationPhotoResult> Photos);

public sealed record CalibrationFakeResult(string Name, int Faces, double? Live);

public sealed record CalibrationResult(IReadOnlyList<CalibrationPersonResult> People, IReadOnlyList<CalibrationFakeResult> Fakes,
    CalibrationSuggestion Suggestion, FaceThresholds Current);

// Scores of attempts already made (no image): what real webcams and real cards give, for comparison with the thresholds.
public sealed record KycScoreRow(Guid Id, string Email, string? Method, string Status, string? ReasonCode, bool? LivenessPassed,
    double? Live, double? Match, string? Flags, DateTimeOffset At);

public static class CalibrationLimits
{
    public const int MaxPeople = 10, MaxPhotosEach = 5, MaxFakes = 10, LabelMax = 40, NoteMax = 500;
}
