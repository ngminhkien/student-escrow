using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Kyc;
using StudentEscrow.Domain.Kyc;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Kyc;

// Plan 12.5. Step 1 reads the CCCD (QR, or typed and then always reviewed); step 2 takes the face, by webcam challenges
// (option A) or an uploaded selfie (option B, never approved automatically). The face models (12c) then approve a clean
// webcam attempt, refuse a clear failure, or leave it for an Admin with their scores. Images are deleted once decided.
public sealed class EkycService(StudentEscrowDbContext db, KycVault vault, KycImageReader reader, IKycService kyc, TimeProvider clock,
    IFaceAnalyzer faces, KycCalibrationService thresholds, ILogger<EkycService> logger)
{
    public async Task<KycResponse> SubmitDocumentAsync(Guid userId, Stream? front, Stream? back, ManualCccdRequest? manual, CancellationToken ct)
    {
        if (front is null || back is null) throw new ApplicationError("IMAGE_REQUIRED", "Tải lên ảnh cả hai mặt CCCD.", 400);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(entity => entity.Id == userId, ct)
            ?? throw new ApplicationError("UNAUTHORIZED", "Phiên đăng nhập không hợp lệ.", 401);
        var current = await KycRepository.Current(db, userId).FirstOrDefaultAsync(ct);
        Refuse(current);

        var frontImage = await reader.ReadAsync(front, "mặt trước", true, ct);
        var backImage = await reader.ReadAsync(back, "mặt sau", true, ct);
        var now = clock.GetUtcNow();
        var today = EkycRules.Today(now);
        var parsed = EkycRules.ParseQr(frontImage.QrText) ?? EkycRules.ParseQr(backImage.QrText);
        var manualEntry = parsed is null;
        if (manualEntry && string.IsNullOrWhiteSpace(manual?.Number))
            throw new ApplicationError("QR_UNREADABLE", "Không đọc được mã QR trên CCCD. Chụp lại rõ mã QR, hoặc nhập thông tin để Admin duyệt.", 422);
        var data = manualEntry ? EkycRules.Manual(manual, today) : EkycRules.Check(parsed!, today);

        var id = Guid.NewGuid();
        var hmac = vault.Hmac(data.Number);
        var flags = new List<string>();
        if (manualEntry) flags.Add("manual-entry");
        if (frontImage.EdgesCut || backImage.EdgesCut) flags.Add("edges");
        if (!EkycRules.SameName(data.FullName, user.FullName)) flags.Add("name-mismatch");
        var submission = KycSubmission.FromDocument(id, userId, data.FullName, data.DateOfBirth, data.Number[^4..], hmac, !manualEntry,
            flags.Count == 0 ? null : string.Join(',', flags), now);

        if (!EkycRules.IsAdult(data.DateOfBirth, today))
        {
            // Decided on the spot: nothing to review and no image is kept.
            submission.Decide(false, "UNDERAGE", null, null, now);
            submission.MarkImagesDeleted(now);
            await ReplaceAsync(current, submission, ct, new KycReviewLog { SubmissionId = id, Decision = KycStatus.Rejected, ReasonCode = "UNDERAGE", At = now });
            return await kyc.GetAsync(userId, ct);
        }
        if (await CardInUseAsync(hmac, userId, ct))
            throw new ApplicationError("CCCD_IN_USE", "CCCD này đã được dùng cho một tài khoản khác.", 409);

        await vault.SaveAsync(id, "front", frontImage.Jpeg, ct);
        await vault.SaveAsync(id, "back", backImage.Jpeg, ct);
        try { await ReplaceAsync(current, submission, ct); }
        catch { vault.Delete(id); throw; }
        return await kyc.GetAsync(userId, ct);
    }

    public async Task<KycResponse> SubmitSelfieAsync(Guid userId, Stream? selfie, CancellationToken ct)
    {
        if (selfie is null) throw new ApplicationError("IMAGE_REQUIRED", "Tải lên ảnh chân dung.", 400);
        var submission = await DraftAsync(userId, ct);
        var image = await reader.ReadAsync(selfie, "chân dung", false, ct);
        await vault.SaveAsync(submission.Id, "selfie", image.Jpeg, ct);
        submission.SubmitFace(KycMethod.Upload, clock.GetUtcNow());
        // Option B: scores only, to help the Admin; never decided by the models.
        var t = await thresholds.CurrentAsync(ct);
        var verdict = await CheckFacesAsync(submission, card => FaceRules.Upload(card, faces.Read(image.Jpeg, FaceNeeds.Live | FaceNeeds.Embedding), t), ct);
        if (verdict is not null) Record(submission, verdict, t);
        return await SaveFaceAsync(userId, ct);
    }

    // Option A, step 1: the challenges to perform, in an order the server chose and signed for this draft.
    public async Task<LivenessChallenge> StartLivenessAsync(Guid userId, CancellationToken ct)
    {
        var submission = await DraftAsync(userId, ct);
        var now = clock.GetUtcNow();
        var actions = LivenessRules.Shuffle();
        return new LivenessChallenge(LivenessRules.Encode(new LivenessTicket(submission.Id, userId, actions, now), vault.LivenessKey),
            actions, now + LivenessRules.Lifetime);
    }

    // Option A, step 2: the frames taken while the browser watched the challenges. The server judges them again with its
    // own models, since the browser's verdict can be forged.
    public async Task<KycResponse> SubmitWebcamAsync(Guid userId, string? token, IReadOnlyList<Stream> frames, CancellationToken ct)
    {
        var submission = await DraftAsync(userId, ct);
        var ticket = LivenessRules.Decode(token, vault.LivenessKey);
        if (ticket is null || ticket.UserId != userId || ticket.SubmissionId != submission.Id)
            throw new ApplicationError("LIVENESS_INVALID", "Phiên kiểm tra webcam không hợp lệ. Bắt đầu lại.", 400);
        var now = clock.GetUtcNow();
        if (now > ticket.IssuedAt + LivenessRules.Lifetime)
            throw new ApplicationError("LIVENESS_EXPIRED", "Phiên kiểm tra webcam đã hết hạn. Bắt đầu lại.", 409);
        if (now < ticket.IssuedAt + LivenessRules.MinDuration)
            throw new ApplicationError("LIVENESS_TOO_FAST", "Các thử thách hoàn thành nhanh bất thường. Bắt đầu lại.", 400);
        if (frames.Count != LivenessRules.FrameCount)
            throw new ApplicationError("FRAMES_INVALID", $"Cần đúng {LivenessRules.FrameCount} khung hình từ webcam.", 400);

        var images = new List<byte[]>(frames.Count);
        var blurry = false;
        for (var i = 0; i < frames.Count; i++)
        {
            var (image, soft) = await reader.ReadFrameAsync(frames[i], $"khung hình {i + 1}", LivenessRules.IsFrontal(i), ct);
            images.Add(image.Jpeg);
            blurry |= soft;
        }
        if (blurry) submission.AddFlag("blurry-frames");
        var documentFlags = (submission.Flags ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var t = await thresholds.CurrentAsync(ct);
        var verdict = await CheckFacesAsync(submission, card =>
            FaceRules.Webcam(card, images.Select((image, i) => faces.Read(image, FrameNeeds(i, ticket.Actions))).ToList(), ticket.Actions, documentFlags, t), ct);

        if (verdict is { Status: KycStatus.Rejected, ReasonCode: FaceRules.LivenessFailed })
        {
            // The challenges were not seen in the frames: most often a capture problem, so the draft stays and the user
            // tries the webcam again without uploading the card again. No frame is kept.
            logger.LogInformation("eKYC webcam frames for {Submission} did not show the challenges: {Report}", submission.Id, verdict.Report);
            throw new ApplicationError("LIVENESS_NOT_PASSED",
                "Máy chủ không thấy đủ các thử thách trong khung hình (quay trái, quay phải, chớp mắt, nhìn thẳng). Làm lại bước webcam.", 422);
        }
        submission.SubmitFace(KycMethod.Webcam, now, string.Join(',', ticket.Actions));
        if (verdict is not null) Record(submission, verdict, t);
        if (submission.Status == KycStatus.Pending)
            for (var i = 0; i < images.Count; i++) await vault.SaveAsync(submission.Id, $"frame-{i + 1}", images[i], ct);
        else Decided(submission, now);
        var response = await SaveFaceAsync(userId, ct);
        if (submission.Status != KycStatus.Pending) vault.Delete(submission.Id);
        return response;
    }

    // Straight-on frames are compared with the card and checked for spoofing; the blink frame needs the eyes and must
    // still be the same person; a turned frame needs only where the face points.
    private static FaceNeeds FrameNeeds(int index, IReadOnlyList<string> actions)
    {
        if (LivenessRules.IsFrontal(index)) return FaceNeeds.Live | FaceNeeds.Eyes | FaceNeeds.Embedding;
        return actions[index - 1] == LivenessRules.Blink ? FaceNeeds.Eyes | FaceNeeds.Embedding : FaceNeeds.None;
    }

    // Null when the models are not installed or failed: the attempt then waits for an Admin, flagged.
    private async Task<FaceVerdict?> CheckFacesAsync(KycSubmission submission, Func<FaceReading?, FaceVerdict> check, CancellationToken ct)
    {
        if (!faces.Ready) { submission.AddFlag("models-missing"); return null; }
        try
        {
            var front = await vault.ReadAsync(submission.Id, "front", ct);
            // CPU-bound for a second or two; off the request thread so other requests keep moving.
            return await Task.Run(() => check(front is null ? null : faces.Read(front, FaceNeeds.Embedding)), ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "eKYC face check failed for {Submission}", submission.Id);
            submission.AddFlag("face-check-error");
            return null;
        }
    }

    private void Record(KycSubmission submission, FaceVerdict verdict, FaceThresholds t)
    {
        submission.RecordFaceCheck(verdict.LivenessPassed, verdict.Live, verdict.Match, t.MatchPassAt, FaceRules.ModelVersion, verdict.Report);
        foreach (var flag in verdict.Flags) submission.AddFlag(flag);
        if (verdict.Status != KycStatus.Pending) submission.Decide(verdict.Status == KycStatus.Verified, verdict.ReasonCode, null, null, clock.GetUtcNow());
    }

    // Decided by the models: logged with no Admin, and its images go once the decision is stored.
    private void Decided(KycSubmission submission, DateTimeOffset now)
    {
        submission.MarkImagesDeleted(now);
        db.KycReviewLogs.Add(new KycReviewLog { SubmissionId = submission.Id, Decision = submission.Status, ReasonCode = submission.ReasonCode ?? "AUTO_VERIFIED", At = now });
    }

    private async Task<KycSubmission> DraftAsync(Guid userId, CancellationToken ct)
    {
        var submission = await KycRepository.Current(db, userId).FirstOrDefaultAsync(ct);
        return submission?.Status == KycStatus.Draft ? submission
            : throw new ApplicationError("KYC_DOCUMENT_REQUIRED", "Tải ảnh CCCD trước khi gửi ảnh khuôn mặt.", 409);
    }

    private async Task<KycResponse> SaveFaceAsync(Guid userId, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Another account sent the same card for review first.
            throw new ApplicationError("CCCD_IN_USE", "CCCD này đã được dùng cho một tài khoản khác.", 409);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ApplicationError("KYC_CONCURRENT_UPDATE", "Hồ sơ vừa thay đổi. Tải lại trang.", 409);
        }
        return await kyc.GetAsync(userId, ct);
    }

    public async Task<IReadOnlyList<KycAdminRow>> QueueAsync(string? status, CancellationToken ct)
    {
        var wanted = status is KycStatus.Pending or KycStatus.Verified or KycStatus.Rejected ? status : KycStatus.Pending;
        var query = db.KycSubmissions.AsNoTracking().Where(entity => entity.Status == wanted && entity.Method != KycMethod.Mock);
        query = wanted == KycStatus.Pending ? query.OrderBy(entity => entity.FaceSubmittedAt) : query.OrderByDescending(entity => entity.ReviewedAt);
        var rows = await (from submission in query.Take(200)
                          join user in db.Users.AsNoTracking() on submission.UserId equals user.Id
                          select new { submission, user.Email, user.FullName }).ToListAsync(ct);
        var today = EkycRules.Today(clock.GetUtcNow());
        return rows.Select(row => Row(row.submission, row.Email, row.FullName, today)).ToList();
    }

    public async Task<KycAdminDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var row = await (from submission in db.KycSubmissions.AsNoTracking().Where(entity => entity.Id == id)
                         join user in db.Users.AsNoTracking() on submission.UserId equals user.Id
                         select new { submission, user.Email, user.FullName }).SingleOrDefaultAsync(ct)
            ?? throw new ApplicationError("KYC_NOT_FOUND", "Không tìm thấy hồ sơ.", 404);
        var wallet = await db.WalletLinks.AsNoTracking().Where(link => link.UserId == row.submission.UserId).Select(link => link.Address).FirstOrDefaultAsync(ct);
        var log = await (from entry in db.KycReviewLogs.AsNoTracking().Where(entity => entity.SubmissionId == id)
                         join admin in db.Users.AsNoTracking() on entry.AdminUserId equals admin.Id into admins
                         from admin in admins.DefaultIfEmpty()
                         orderby entry.At
                         select new KycReviewEntry(entry.Decision, entry.ReasonCode, entry.Note, admin == null ? null : admin.Email, entry.At)).ToListAsync(ct);
        return new KycAdminDetail(Row(row.submission, row.Email, row.FullName, EkycRules.Today(clock.GetUtcNow())), wallet,
            row.submission.ReviewNote, vault.List(id), row.submission.ImagesDeletedAt, log, row.submission.FaceReport, row.submission.ModelVersion);
    }

    public async Task<byte[]> ImageAsync(Guid id, string name, CancellationToken ct)
    {
        if (!await db.KycSubmissions.AsNoTracking().AnyAsync(entity => entity.Id == id, ct))
            throw new ApplicationError("KYC_NOT_FOUND", "Không tìm thấy hồ sơ.", 404);
        return await vault.ReadAsync(id, name, ct) ?? throw new ApplicationError("KYC_IMAGE_GONE", "Ảnh không còn: đã xoá sau khi có quyết định.", 404);
    }

    public async Task<KycAdminDetail> DecideAsync(Guid adminId, Guid id, KycDecisionRequest request, CancellationToken ct)
    {
        var note = EkycRules.ValidNote(request.Note, !request.Approve);
        var submission = await db.KycSubmissions.SingleOrDefaultAsync(entity => entity.Id == id, ct)
            ?? throw new ApplicationError("KYC_NOT_FOUND", "Không tìm thấy hồ sơ.", 404);
        if (submission.Status != KycStatus.Pending)
            throw new ApplicationError("KYC_NOT_PENDING", "Hồ sơ này không ở trạng thái chờ duyệt.", 409);
        if (submission.UserId == adminId)
            throw new ApplicationError("KYC_SELF_REVIEW", "Không tự duyệt hồ sơ của chính mình.", 403);
        var now = clock.GetUtcNow();
        var reason = request.Approve ? null : "ADMIN_REJECTED";
        submission.Decide(request.Approve, reason, adminId, note, now);
        submission.MarkImagesDeleted(now);
        db.KycReviewLogs.Add(new KycReviewLog { SubmissionId = id, AdminUserId = adminId, Decision = submission.Status, ReasonCode = reason, Note = note, At = now });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new ApplicationError("KYC_CONCURRENT_UPDATE", "Hồ sơ vừa được người khác xử lý. Tải lại.", 409);
        }
        // After the decision is stored: a crash in between leaves images to delete, never a decision without its record.
        vault.Delete(id);
        return await DetailAsync(id, ct);
    }

    // Drafts nobody finished: the images go after a day (plan 12.5 keeps images only while needed).
    public async Task<int> PurgeDraftsAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow() - EkycRules.DraftLifetime;
        var stale = await db.KycSubmissions.Where(entity => entity.Status == KycStatus.Draft && entity.SubmittedAt < cutoff).ToListAsync(ct);
        foreach (var draft in stale) vault.Delete(draft.Id);
        db.KycSubmissions.RemoveRange(stale);
        await db.SaveChangesAsync(ct);
        return stale.Count;
    }

    private static void Refuse(KycSubmission? current)
    {
        if (current?.Status == KycStatus.Verified)
            throw new ApplicationError("KYC_ALREADY_VERIFIED", "Tài khoản đã được xác minh.", 409);
        if (current?.Status == KycStatus.Pending)
            throw new ApplicationError("KYC_PENDING", "Hồ sơ đang chờ Admin duyệt.", 409);
    }

    private Task<bool> CardInUseAsync(byte[] hmac, Guid userId, CancellationToken ct) =>
        db.KycSubmissions.AsNoTracking().AnyAsync(entity => entity.UserId != userId && entity.CccdHmac == hmac
            && (entity.Status == KycStatus.Pending || entity.Status == KycStatus.Verified), ct);

    // A new CCCD upload replaces an unfinished draft together with its images.
    private async Task ReplaceAsync(KycSubmission? current, KycSubmission next, CancellationToken ct, KycReviewLog? log = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (current?.Status == KycStatus.Draft)
            {
                db.KycSubmissions.Remove(current);
                await db.SaveChangesAsync(ct);
            }
            db.KycSubmissions.Add(next);
            if (log is not null) db.KycReviewLogs.Add(log);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new ApplicationError("KYC_CONCURRENT_UPDATE", "Hồ sơ vừa thay đổi. Tải lại trang.", 409);
        }
        if (current?.Status == KycStatus.Draft) vault.Delete(current.Id);
    }

    private static KycAdminRow Row(KycSubmission s, string email, string accountName, DateOnly today) => new(s.Id, email, accountName, s.FullName,
        s.DateOfBirth, s.DateOfBirth is { } birth ? EkycRules.Age(birth, today) : null, s.CccdLast4, s.QrRead, s.Method, s.Challenge, s.Flags, s.Status,
        s.ReasonCode, s.LivenessPassed, s.SpoofScore, s.MatchScore, s.MatchThreshold, s.FaceSubmittedAt ?? s.SubmittedAt, s.ReviewedAt);
}
