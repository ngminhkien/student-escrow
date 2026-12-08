using System.ComponentModel.DataAnnotations;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Kyc;
using StudentEscrow.Domain.Wallets;

namespace StudentEscrow.Application.Kyc;

public sealed class KycService(IKycRepository kyc, IWalletRepository wallets, KycSettings settings,
    TimeProvider clock) : IKycService
{
    public async Task<KycResponse> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var wallet = await wallets.FindByUserAsync(userId, cancellationToken);
        return Response(wallet, await kyc.FindAsync(userId, cancellationToken), settings.EnableMockVerification);
    }

    public async Task<KycResponse> SubmitAsync(Guid userId, KycRequest request, CancellationToken cancellationToken)
    {
        if (!settings.EnableMockVerification)
        {
            throw new ApplicationError("MOCK_KYC_DISABLED", "Mock KYC is disabled.", 503);
        }

        if (!Validator.TryValidateObject(request, new ValidationContext(request), [], true)
            || string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length < 2
            || request.DocumentReference is not ("DEMO-DOCUMENT-PASS" or "DEMO-DOCUMENT-FAIL")
            || request.SelfieReference is not ("DEMO-SELFIE-PASS" or "DEMO-SELFIE-FAIL"))
        {
            throw new ApplicationError("VALIDATION_ERROR", "Use demo student numbers and the documented fixture references only.", 400);
        }

        var wallet = await wallets.FindByUserAsync(userId, cancellationToken)
            ?? throw new ApplicationError("WALLET_REQUIRED", "Link a wallet before submitting mock KYC.", 409);
        var previous = await kyc.FindAsync(userId, cancellationToken);
        if (previous?.Status == KycStatus.Verified)
        {
            throw new ApplicationError("KYC_ALREADY_VERIFIED", "Verified mock KYC cannot be replaced by the user.", 409);
        }
        if (previous is { Method: not KycMethod.Mock, Status: KycStatus.Draft or KycStatus.Pending })
        {
            // Its encrypted images belong to that attempt; the mock must not orphan them.
            throw new ApplicationError("KYC_IN_PROGRESS", "An eKYC attempt is in progress.", 409);
        }

        var submission = new KycSubmission(Guid.NewGuid(), userId, wallet.Id, request.FullName.Trim(),
            request.StudentNumber, request.DocumentReference, request.SelfieReference, clock.GetUtcNow());
        submission.ApplyMockDecision(request.DocumentReference == "DEMO-DOCUMENT-PASS",
            request.SelfieReference == "DEMO-SELFIE-PASS", clock.GetUtcNow());
        await kyc.SaveAsync(submission, previous, cancellationToken);
        return Response(wallet, submission, true);
    }

    public static KycResponse Response(WalletLink? wallet, KycSubmission? submission, bool mockEnabled) => new(
        submission?.Status ?? "NOT_SUBMITTED", submission?.Method == KycMethod.Mock, wallet is not null, wallet?.Address,
        submission?.StudentNumber is { Length: >= 3 } number ? "DEMO-***" + number[^3..] : null,
        submission?.ReasonCode, submission?.SubmittedAt, submission?.ReviewedAt,
        Method: submission?.Method, FullName: submission?.FullName, DateOfBirth: submission?.DateOfBirth,
        CccdLast4: submission?.CccdLast4, QrRead: submission?.QrRead ?? false, Flags: submission?.Flags,
        ReasonLabel: submission?.ReasonCode is null ? null : EkycRules.ReasonLabel(submission.ReasonCode),
        // The Admin's reason is shown to the user only for a rejection, so they know what to fix.
        ReviewNote: submission?.Status == KycStatus.Rejected ? submission.ReviewNote : null, MockEnabled: mockEnabled);
}
