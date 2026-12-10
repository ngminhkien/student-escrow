using System.Text.Json;
using StudentEscrow.Domain.Kyc;

namespace StudentEscrow.Application.Kyc;

// What the face models saw in one image (plan 12.5, 12c). Faces counts confident detections; the other fields describe
// the largest face. Yaw is where the nose sits between the eyes in the unmirrored image: 0.5 is straight on, above 0.5
// means the person turned to their own left. Eye is the eye opening (height / width, both eyes averaged). Live is the
// anti-spoofing probability that the face is a real person in front of the camera. Embedding is L2-normalised.
public sealed record FaceReading(int Faces, double? Yaw = null, double? Eye = null, double? Live = null, float[]? Embedding = null);

public sealed class FaceThresholds
{
    // Cosine similarity between the CCCD portrait and the webcam face. Card photos are small and old, so a genuine
    // match scores lower than two live photos would. Starting values for 12d to calibrate with the team's own cards.
    public double MatchPassAt { get; set; } = 0.45;
    public double MatchRejectBelow { get; set; } = 0.20;
    // Anti-spoofing probability (0..1, higher = real person).
    public double LivePassAt { get; set; } = 0.70;
    public double LiveRejectBelow { get; set; } = 0.30;
    // Two frames of the same session must show the same person: catches swapping faces or photos midway.
    public double SameSessionAt { get; set; } = 0.35;
    // Yaw measured on the eyes and nose. Looser than the browser's guide so a user it accepted is not refused here.
    public double FrontalWithin { get; set; } = 0.15;
    public double TurnAt { get; set; } = 0.12;
    // A blink frame's eye opening must fall below this share of the opening seen while looking straight.
    public double BlinkRatio { get; set; } = 0.70;

    // Null when usable; otherwise what is wrong, for startup checks and the Admin's calibration page.
    public string? Problem()
    {
        if (MatchRejectBelow is < -1 or > 1 || MatchPassAt is < -1 or > 1) return "Điểm khớp phải trong khoảng -1 đến 1.";
        if (MatchPassAt < MatchRejectBelow) return "Ngưỡng duyệt điểm khớp không được thấp hơn ngưỡng từ chối.";
        if (LiveRejectBelow is < 0 or > 1 || LivePassAt is < 0 or > 1) return "Điểm người thật phải trong khoảng 0 đến 1.";
        if (LivePassAt < LiveRejectBelow) return "Ngưỡng duyệt điểm người thật không được thấp hơn ngưỡng từ chối.";
        if (SameSessionAt is < -1 or > 1) return "Ngưỡng cùng người trong phiên phải trong khoảng -1 đến 1.";
        if (FrontalWithin is <= 0 or >= 0.5 || TurnAt is <= 0 or >= 0.5) return "Ngưỡng hướng mặt phải lớn hơn 0 và nhỏ hơn 0,5.";
        if (BlinkRatio is <= 0 or >= 1) return "Tỷ lệ chớp mắt phải lớn hơn 0 và nhỏ hơn 1.";
        return null;
    }

    public FaceThresholds Copy() => (FaceThresholds)MemberwiseClone();
}

public sealed record FaceVerdict(string Status, string? ReasonCode, bool? LivenessPassed, double? Live, double? Match,
    IReadOnlyList<string> Flags, string Report);

public static class FaceRules
{
    public const string ModelVersion = "scrfd-10g+arcface-w600k-r50+2d106+minifasnet-v2-v1se";
    public const string LivenessFailed = "LIVENESS_FAILED", SpoofSuspected = "SPOOF_SUSPECTED",
        FaceMismatch = "FACE_MISMATCH", FaceChanged = "FACE_CHANGED";

    public static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length) return 0;
        double dot = 0;
        for (var i = 0; i < a.Length; i++) dot += a[i] * b[i];
        return dot;
    }

    // Option A. Frames follow LivenessRules: 0 and 4 straight on, 1..3 one per challenge in `actions` order.
    // Clear failures are refused on the spot (the user may try again); anything uncertain or flagged waits for an Admin;
    // only a clean pass on every check is approved without one. Any document flag (typed CCCD, a name that differs from
    // the account, a card that may be cut, blurry frames) sends the attempt to an Admin even when every score is high.
    public static FaceVerdict Webcam(FaceReading? card, IReadOnlyList<FaceReading> frames, IReadOnlyList<string> actions,
        IReadOnlyCollection<string> documentFlags, FaceThresholds t)
    {
        var flags = new List<string>();
        var problems = new List<string>();
        var front = new[] { frames[0], frames[^1] };

        for (var i = 0; i < frames.Count; i++)
        {
            if (frames[i].Faces == 0) problems.Add($"frame-{i + 1}:no-face");
            else if (frames[i].Faces > 1) problems.Add($"frame-{i + 1}:several-faces");
        }
        foreach (var (frame, index) in new[] { (frames[0], 1), (frames[^1], frames.Count) })
            if (frame.Faces > 0 && (frame.Yaw is not { } yaw || Math.Abs(yaw - 0.5) > t.FrontalWithin)) problems.Add($"frame-{index}:not-frontal");

        var openEyes = front.Where(frame => frame.Eye is not null).Select(frame => frame.Eye!.Value).ToList();
        var open = openEyes.Count == 0 ? (double?)null : openEyes.Average();
        for (var i = 0; i < actions.Count; i++)
        {
            var frame = frames[i + 1];
            if (frame.Faces == 0) continue;
            var met = actions[i] switch
            {
                LivenessRules.Left => frame.Yaw >= 0.5 + t.TurnAt,
                LivenessRules.Right => frame.Yaw <= 0.5 - t.TurnAt,
                LivenessRules.Blink => open is > 0 && frame.Eye is { } eye && eye <= open.Value * t.BlinkRatio,
                _ => false
            };
            if (!met) problems.Add($"frame-{i + 2}:{actions[i]}-not-seen");
        }

        // The same person throughout: compared with the first frame, on the frames where the face is turned towards the camera.
        var first = frames[0].Embedding;
        var sameIndexes = new List<int> { frames.Count - 1 };
        var blinkAt = actions.ToList().IndexOf(LivenessRules.Blink);
        if (blinkAt >= 0) sameIndexes.Add(blinkAt + 1);
        var same = new Dictionary<int, double>();
        foreach (var index in sameIndexes)
            if (first is not null && frames[index].Embedding is { } other) same[index] = Cosine(first, other);
        var changed = same.Any(pair => pair.Value < t.SameSessionAt);

        var lives = front.Where(frame => frame.Live is not null).Select(frame => frame.Live!.Value).ToList();
        var live = lives.Count == 0 ? (double?)null : lives.Average();
        var match = Match(card, front);
        if (card is null || card.Faces == 0) flags.Add("card-face-missing");
        if (live is null) flags.Add("live-unknown");

        var passed = problems.Count == 0;
        string status = KycStatus.Pending;
        string? reason = null;
        if (changed) (status, reason) = (KycStatus.Rejected, FaceChanged);
        else if (!passed) (status, reason) = (KycStatus.Rejected, LivenessFailed);
        else if (live < t.LiveRejectBelow) (status, reason) = (KycStatus.Rejected, SpoofSuspected);
        else if (match < t.MatchRejectBelow) (status, reason) = (KycStatus.Rejected, FaceMismatch);
        else
        {
            if (live < t.LivePassAt) flags.Add("live-low");
            if (match < t.MatchPassAt) flags.Add("match-low");
            if (flags.Count == 0 && documentFlags.Count == 0 && match is not null && live is not null) status = KycStatus.Verified;
        }

        var report = Report(card, frames, problems, same.ToDictionary(pair => $"frame-{pair.Key + 1}", pair => Round(pair.Value)), live, match, t);
        return new FaceVerdict(status, reason, passed && !changed, live, match, flags, report);
    }

    // Option B: never approved and never refused by the models; the scores only help the Admin decide.
    public static FaceVerdict Upload(FaceReading? card, FaceReading selfie, FaceThresholds t)
    {
        var flags = new List<string>();
        if (card is null || card.Faces == 0) flags.Add("card-face-missing");
        if (selfie.Faces == 0) flags.Add("selfie-face-missing");
        else if (selfie.Faces > 1) flags.Add("selfie-several-faces");
        var match = Match(card, [selfie]);
        if (selfie.Live < t.LivePassAt) flags.Add("live-low");
        if (match < t.MatchPassAt) flags.Add("match-low");
        return new FaceVerdict(KycStatus.Pending, null, null, selfie.Live, match, flags, Report(card, [selfie], [], null, selfie.Live, match, t));
    }

    private static double? Match(FaceReading? card, IEnumerable<FaceReading> faces)
    {
        if (card?.Embedding is not { } reference) return null;
        var scores = faces.Where(face => face.Embedding is not null).Select(face => Cosine(reference, face.Embedding!)).ToList();
        return scores.Count == 0 ? null : scores.Max();
    }

    private static double? Round(double? value) => value is { } v ? Math.Round(v, 3) : null;

    // Kept with the attempt (no image, no embedding) so the Admin can see why, and 12d can calibrate the thresholds.
    private static string Report(FaceReading? card, IReadOnlyList<FaceReading> frames, IReadOnlyList<string> problems,
        IReadOnlyDictionary<string, double?>? same, double? live, double? match, FaceThresholds t) => JsonSerializer.Serialize(new
    {
        model = ModelVersion,
        card = card is null ? null : new { faces = card.Faces },
        frames = frames.Select(frame => new { faces = frame.Faces, yaw = Round(frame.Yaw), eye = Round(frame.Eye), live = Round(frame.Live) }),
        problems,
        same,
        live = Round(live),
        match = Round(match),
        thresholds = t
    }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}
