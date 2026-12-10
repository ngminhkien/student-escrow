using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Kyc;
using StudentEscrow.Infrastructure.Kyc;
using StudentEscrow.Infrastructure.Orders;

namespace StudentEscrow.API.Controllers;

// eKYC review queue. Every call checks the Admin role on chain first.
[Route("api/admin/kyc")]
[EnableRateLimiting("orders")]
public sealed class AdminKycController(CustodialChainService custody, EkycService ekyc, KycCalibrationService calibration, KycSettings settings)
    : AuthenticatedController
{
    private const long CalibrationLimit = 100_000_000;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<KycAdminRow>>> Queue([FromQuery] string? status, CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await ekyc.QueueAsync(status, ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<KycAdminDetail>> Detail(Guid id, CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await ekyc.DetailAsync(id, ct));
    }

    [HttpGet("{id:guid}/images/{name}")]
    public async Task<IActionResult> Image(Guid id, string name, CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        var image = await ekyc.ImageAsync(id, name, ct);
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "no-store";
        return File(image, "image/jpeg");
    }

    [HttpPost("{id:guid}/decision")]
    public async Task<ActionResult<KycAdminDetail>> Decide(Guid id, KycDecisionRequest request, CancellationToken ct)
    {
        var admin = await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await ekyc.DecideAsync(admin.UserId, id, request, ct));
    }

    // Plan 12.5, 12d: the face thresholds in force and their history.
    [HttpGet("thresholds")]
    public async Task<ActionResult<ThresholdState>> Thresholds(CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await calibration.StateAsync(ct));
    }

    [HttpPut("thresholds")]
    public async Task<ActionResult<ThresholdState>> SaveThresholds(ThresholdUpdateRequest request, CancellationToken ct)
    {
        var admin = await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await calibration.SaveAsync(admin.UserId, request, ct));
    }

    // Scores of attempts already made, without images.
    [HttpGet("scores")]
    public async Task<ActionResult<IReadOnlyList<KycScoreRow>>> Scores(CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        return Ok(await calibration.ScoresAsync(ct));
    }

    // Scores the team's photos in memory and suggests thresholds; nothing is stored. Form fields: label-{i}, files
    // card-{i} (one) and photo-{i} (several) for person i, and fake (photos of a screen or a print).
    [HttpPost("calibration")]
    [RequestSizeLimit(CalibrationLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = CalibrationLimit)]
    public async Task<ActionResult<CalibrationResult>> Calibrate(CancellationToken ct)
    {
        await custody.RequireAdminAsync(CurrentUserId, ct);
        if (!Request.HasFormContentType) throw new ApplicationError("FORM_REQUIRED", "Gửi ảnh dạng multipart/form-data.", 400);
        var form = await Request.ReadFormAsync(ct);
        var people = new List<CalibrationPerson>();
        for (var i = 0; i < CalibrationLimits.MaxPeople + 1; i++)
        {
            var label = form[$"label-{i}"].ToString().Trim();
            var card = form.Files.GetFile($"card-{i}");
            var photos = form.Files.GetFiles($"photo-{i}");
            if (label.Length == 0 && card is null && photos.Count == 0) continue;
            if (label.Length is 0 or > CalibrationLimits.LabelMax)
                throw new ApplicationError("LABEL_INVALID", $"Mỗi người cần một tên ngắn (tối đa {CalibrationLimits.LabelMax} ký tự).", 400);
            var photoBytes = new List<CalibrationPhoto>();
            foreach (var photo in photos) photoBytes.Add(new CalibrationPhoto(photo.FileName, await BytesAsync(photo, ct)));
            people.Add(new CalibrationPerson(label, card is null ? null : await BytesAsync(card, ct), photoBytes));
        }
        var fakes = new List<CalibrationPhoto>();
        foreach (var fake in form.Files.GetFiles("fake")) fakes.Add(new CalibrationPhoto(fake.FileName, await BytesAsync(fake, ct)));
        return Ok(await calibration.CalibrateAsync(people, fakes, ct));
    }

    private async Task<byte[]> BytesAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length > settings.MaxImageBytes)
            throw new ApplicationError("IMAGE_TOO_LARGE", $"Ảnh {file.FileName} vượt quá {settings.MaxImageBytes / 1024 / 1024} MB.", 400);
        await using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}
