using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Kyc;
using StudentEscrow.Domain.Kyc;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Kyc;

// Plan 12.5, 12d. The thresholds in force (the Admin's latest, else appsettings), their history, and the calibration
// tool that scores the team's own photos in memory to suggest new ones.
public sealed class KycCalibrationService(StudentEscrowDbContext db, KycSettings settings, IFaceAnalyzer faces, TimeProvider clock,
    ILogger<KycCalibrationService> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<FaceThresholds> CurrentAsync(CancellationToken ct) => (await LatestAsync(ct))?.Thresholds ?? settings.Face.Copy();

    public async Task<ThresholdState> StateAsync(CancellationToken ct)
    {
        var rows = await (from change in db.KycThresholdChanges.AsNoTracking().OrderByDescending(entity => entity.At).ThenByDescending(entity => entity.Id).Take(20)
                          join admin in db.Users.AsNoTracking() on change.AdminUserId equals admin.Id
                          select new { change, admin.Email }).ToListAsync(ct);
        var history = rows.Select(row => Parse(row.change) is { } thresholds ? new ThresholdChangeEntry(thresholds, row.Email, row.change.Note, row.change.At) : null)
            .OfType<ThresholdChangeEntry>().ToList();
        var latest = await LatestAsync(ct);
        return new ThresholdState(latest?.Thresholds ?? settings.Face.Copy(), settings.Face.Copy(), latest is not null, faces.Ready, history);
    }

    public async Task<ThresholdState> SaveAsync(Guid adminId, ThresholdUpdateRequest request, CancellationToken ct)
    {
        var thresholds = request.Thresholds ?? throw new ApplicationError("THRESHOLDS_REQUIRED", "Thiếu bộ ngưỡng.", 400);
        if (thresholds.Problem() is { } problem) throw new ApplicationError("THRESHOLDS_INVALID", problem, 400);
        var note = request.Note?.Trim();
        if (note?.Length > CalibrationLimits.NoteMax) throw new ApplicationError("NOTE_TOO_LONG", $"Ghi chú tối đa {CalibrationLimits.NoteMax} ký tự.", 400);
        db.KycThresholdChanges.Add(new KycThresholdChange
        {
            Thresholds = JsonSerializer.Serialize(thresholds, Json), AdminUserId = adminId, Note = string.IsNullOrEmpty(note) ? null : note, At = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(ct);
        return await StateAsync(ct);
    }

    public async Task<IReadOnlyList<KycScoreRow>> ScoresAsync(CancellationToken ct) =>
        await (from submission in db.KycSubmissions.AsNoTracking()
               where submission.FaceSubmittedAt != null && (submission.SpoofScore != null || submission.MatchScore != null)
               orderby submission.FaceSubmittedAt descending
               join user in db.Users.AsNoTracking() on submission.UserId equals user.Id
               select new KycScoreRow(submission.Id, user.Email, submission.Method, submission.Status, submission.ReasonCode,
                   submission.LivenessPassed, submission.SpoofScore, submission.MatchScore, submission.Flags, submission.FaceSubmittedAt!.Value))
            .Take(200).ToListAsync(ct);

    public async Task<CalibrationResult> CalibrateAsync(IReadOnlyList<CalibrationPerson> people, IReadOnlyList<CalibrationPhoto> fakes, CancellationToken ct)
    {
        if (!faces.Ready) throw new ApplicationError("MODELS_MISSING", "Máy chủ chưa cài mô hình khuôn mặt (chạy scripts/fetch-kyc-models.ps1).", 503);
        if (people.Count == 0 && fakes.Count == 0) throw new ApplicationError("CALIBRATION_EMPTY", "Thêm ít nhất một người hoặc một ảnh giả.", 400);
        if (people.Count > CalibrationLimits.MaxPeople || fakes.Count > CalibrationLimits.MaxFakes
            || people.Any(person => person.Photos.Count > CalibrationLimits.MaxPhotosEach))
            throw new ApplicationError("CALIBRATION_TOO_LARGE",
                $"Tối đa {CalibrationLimits.MaxPeople} người, mỗi người {CalibrationLimits.MaxPhotosEach} ảnh, và {CalibrationLimits.MaxFakes} ảnh giả.", 400);
        var current = await CurrentAsync(ct);
        // CPU-bound (about 0.4 s an image); off the request thread.
        return await Task.Run(() => Calibrate(people, fakes, current), ct);
    }

    private CalibrationResult Calibrate(IReadOnlyList<CalibrationPerson> people, IReadOnlyList<CalibrationPhoto> fakes, FaceThresholds current)
    {
        var cards = people.Select(person => person.Card is null ? null : Read(person.Card, FaceNeeds.Embedding, $"CCCD của {person.Label}")?.Embedding).ToList();
        var photos = people.Select(person => person.Photos.Select(photo => (photo.Name, Reading: Read(photo.Bytes, FaceNeeds.Live | FaceNeeds.Embedding, photo.Name))).ToList()).ToList();
        var genuine = new List<double>();
        var impostor = new List<double>();
        var real = new List<double>();
        var results = new List<CalibrationPersonResult>();
        for (var p = 0; p < people.Count; p++)
        {
            var rows = new List<CalibrationPhotoResult>();
            foreach (var (name, reading) in photos[p])
            {
                if (reading is null || reading.Faces == 0 || reading.Embedding is null) { rows.Add(new(name, reading?.Faces ?? 0, null, null, null, null)); continue; }
                if (reading.Live is { } live) real.Add(live);
                double? own = cards[p] is { } card ? FaceRules.Cosine(card, reading.Embedding) : null;
                if (own is { } value) genuine.Add(value);
                double? best = null;
                string? bestOf = null;
                for (var q = 0; q < people.Count; q++)
                {
                    if (q == p || cards[q] is not { } other) continue;
                    var score = FaceRules.Cosine(other, reading.Embedding);
                    impostor.Add(score);
                    if (best is null || score > best) (best, bestOf) = (score, people[q].Label);
                }
                rows.Add(new(name, reading.Faces, Round(reading.Live), Round(own), Round(best), bestOf));
            }
            results.Add(new CalibrationPersonResult(people[p].Label, cards[p] is not null, rows));
        }
        var fakeRows = fakes.Select(photo => (photo.Name, Reading: Read(photo.Bytes, FaceNeeds.Live, photo.Name)))
            .Select(item => new CalibrationFakeResult(item.Name, item.Reading?.Faces ?? 0, Round(item.Reading?.Live))).ToList();
        var fakeLive = fakeRows.Where(row => row.Live is not null).Select(row => row.Live!.Value).ToList();
        return new CalibrationResult(results, fakeRows, FaceCalibration.Suggest(genuine, impostor, real, fakeLive, current), current);
    }

    // Null when the file is not an image the models can read.
    private FaceReading? Read(byte[] bytes, FaceNeeds needs, string label)
    {
        try { return faces.Read(bytes, needs); }
        catch (InvalidDataException) { logger.LogInformation("Calibration image {Label} is not readable", label); return null; }
    }

    private static double? Round(double? value) => value is { } v ? Math.Round(v, 3) : null;

    private async Task<(FaceThresholds Thresholds, KycThresholdChange Row)?> LatestAsync(CancellationToken ct)
    {
        var row = await db.KycThresholdChanges.AsNoTracking().OrderByDescending(entity => entity.At).ThenByDescending(entity => entity.Id).FirstOrDefaultAsync(ct);
        if (row is null) return null;
        if (Parse(row) is { } thresholds && thresholds.Problem() is null) return (thresholds, row);
        logger.LogWarning("Stored KYC thresholds {Id} are unusable; using appsettings", row.Id);
        return null;
    }

    private static FaceThresholds? Parse(KycThresholdChange row)
    {
        try { return JsonSerializer.Deserialize<FaceThresholds>(row.Thresholds, Json); }
        catch (JsonException) { return null; }
    }
}
