using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.API.Common;
using StudentEscrow.Application.Kyc;
using StudentEscrow.Infrastructure.Kyc;

namespace StudentEscrow.API.Controllers;

[Route("api/kyc")]
[EnableRateLimiting("wallet-kyc")]
public sealed class KycController(IKycService kyc, EkycService ekyc) : AuthenticatedController
{
    private const long UploadLimit = 25_000_000;

    // Reads run after every action and on a timer, so they cannot share the strict limit meant for writes.
    [EnableRateLimiting("orders")]
    [HttpGet("me")]
    public async Task<ActionResult<KycResponse>> Me(CancellationToken cancellationToken) =>
        Ok(await kyc.GetAsync(CurrentUserId, cancellationToken));

    // Development mock, used by the seed script.
    [HttpPost("submissions")]
    public async Task<ActionResult<KycResponse>> Submit(KycRequest request, CancellationToken cancellationToken) =>
        Ok(await kyc.SubmitAsync(CurrentUserId, request, cancellationToken));

    // Step 1: both sides of the CCCD. Number, name and birth date are read only when the QR cannot be.
    [HttpPost("ekyc/document")]
    [RequestSizeLimit(UploadLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimit)]
    public async Task<ActionResult<KycResponse>> Document([FromForm] EkycDocumentForm form, CancellationToken ct)
    {
        await using var front = form.Front?.OpenReadStream();
        await using var back = form.Back?.OpenReadStream();
        return Ok(await ekyc.SubmitDocumentAsync(CurrentUserId, front, back,
            new ManualCccdRequest { Number = form.Number, FullName = form.FullName, DateOfBirth = form.DateOfBirth }, ct));
    }

    // Step 2, option B: an uploaded portrait. Always reviewed by an Admin.
    [HttpPost("ekyc/selfie")]
    [RequestSizeLimit(UploadLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimit)]
    public async Task<ActionResult<KycResponse>> Selfie([FromForm] EkycSelfieForm form, CancellationToken ct)
    {
        await using var selfie = form.Selfie?.OpenReadStream();
        return Ok(await ekyc.SubmitSelfieAsync(CurrentUserId, selfie, ct));
    }

    // Step 2, option A: the challenges the browser must watch for, signed for the current draft.
    [HttpPost("ekyc/liveness")]
    public async Task<ActionResult<LivenessChallenge>> Liveness(CancellationToken ct) =>
        Ok(await ekyc.StartLivenessAsync(CurrentUserId, ct));

    // Step 2, option A: the frames taken during those challenges, in order.
    [HttpPost("ekyc/webcam")]
    [RequestSizeLimit(UploadLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimit)]
    public async Task<ActionResult<KycResponse>> Webcam([FromForm] EkycWebcamForm form, CancellationToken ct)
    {
        var streams = (form.Frames ?? []).Select(frame => frame.OpenReadStream()).ToList();
        try { return Ok(await ekyc.SubmitWebcamAsync(CurrentUserId, form.Token, streams, ct)); }
        finally { foreach (var stream in streams) await stream.DisposeAsync(); }
    }
}

public sealed class EkycDocumentForm
{
    public IFormFile? Front { get; init; }
    public IFormFile? Back { get; init; }
    public string? Number { get; init; }
    public string? FullName { get; init; }
    public string? DateOfBirth { get; init; }
}

public sealed class EkycSelfieForm
{
    public IFormFile? Selfie { get; init; }
}

public sealed class EkycWebcamForm
{
    public string? Token { get; init; }
    public List<IFormFile>? Frames { get; init; }
}
