namespace StudentEscrow.Application.Kyc;

// Plan 12.5, 12d: thresholds chosen from the team's own photos. Genuine = a person's CCCD against their own face photos;
// impostor = a CCCD against everyone else's photos. Real = live face photos; fake = photos of a screen or a print.
// Safety first: an impostor must never reach the approve threshold, and a genuine score must never fall in the refuse
// zone. What is left in between waits for an Admin.
public sealed record ScoreSpread(int Count, double? Min, double? Max, double? Mean)
{
    public static ScoreSpread Of(IReadOnlyCollection<double> scores) => scores.Count == 0 ? new(0, null, null, null)
        : new(scores.Count, Math.Round(scores.Min(), 3), Math.Round(scores.Max(), 3), Math.Round(scores.Average(), 3));
}

public sealed record CalibrationSuggestion(FaceThresholds Thresholds, ScoreSpread Genuine, ScoreSpread Impostor, ScoreSpread Real,
    ScoreSpread Fake, IReadOnlyList<string> Notes);

public static class FaceCalibration
{
    // Margins kept between the measured scores and the thresholds, since a webcam frame scores a little differently from
    // a phone photo. Floors stop a tiny sample from suggesting thresholds that would approve almost anyone.
    // GrayBand keeps a strip below the approve threshold where attempts wait for an Admin rather than being refused.
    public const double PassMargin = 0.10, RefuseMargin = 0.05, GrayBand = 0.05, MinMatchPass = 0.30, MinLivePass = 0.50, MinRefuse = 0.05;

    public static CalibrationSuggestion Suggest(IReadOnlyCollection<double> genuine, IReadOnlyCollection<double> impostor,
        IReadOnlyCollection<double> real, IReadOnlyCollection<double> fake, FaceThresholds current)
    {
        var notes = new List<string>();
        var next = current.Copy();
        (next.MatchPassAt, next.MatchRejectBelow) = Pair(genuine, impostor, current.MatchPassAt, current.MatchRejectBelow, MinMatchPass,
            "điểm khớp", "cặp khác người", "ảnh cùng người", notes);
        (next.LivePassAt, next.LiveRejectBelow) = Pair(real, fake, current.LivePassAt, current.LiveRejectBelow, MinLivePass,
            "điểm người thật", "ảnh giả", "ảnh người thật", notes);
        return new CalibrationSuggestion(next, ScoreSpread.Of(genuine), ScoreSpread.Of(impostor), ScoreSpread.Of(real), ScoreSpread.Of(fake), notes);
    }

    // `good` should pass, `bad` should never pass. Pass sits above every bad score; refuse sits below every good score.
    private static (double Pass, double Refuse) Pair(IReadOnlyCollection<double> good, IReadOnlyCollection<double> bad, double pass,
        double refuse, double floor, string what, string badName, string goodName, List<string> notes)
    {
        if (bad.Count > 0) pass = Math.Max(bad.Max() + PassMargin, floor);
        else notes.Add($"Chưa có {badName}: giữ ngưỡng duyệt {what} hiện tại.");
        if (good.Count > 0) refuse = Math.Min(good.Min() - RefuseMargin, pass - GrayBand);
        else notes.Add($"Chưa có {goodName}: giữ ngưỡng từ chối {what} hiện tại.");
        refuse = Math.Round(Math.Clamp(refuse, Math.Min(MinRefuse, pass), pass), 3);
        pass = Math.Round(Math.Min(pass, 0.99), 3);
        refuse = Math.Min(refuse, pass);

        if (good.Count > 0 && bad.Count > 0 && good.Min() <= bad.Max())
            notes.Add($"Một số {goodName} có {what} không cao hơn {badName}: mô hình chưa tách được hai nhóm, các ca đó sẽ chờ Admin.");
        var waiting = good.Count(score => score < pass);
        if (waiting > 0) notes.Add($"{waiting}/{good.Count} {goodName} có {what} dưới ngưỡng duyệt {pass:0.000}: sẽ chờ Admin thay vì được duyệt ngay.");
        var unsure = bad.Count(score => score >= refuse);
        if (unsure > 0) notes.Add($"{unsure}/{bad.Count} {badName} có {what} từ {refuse:0.000} trở lên: sẽ chờ Admin thay vì bị từ chối ngay.");
        return (pass, refuse);
    }
}
