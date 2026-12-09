using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using StudentEscrow.Application.Common;

namespace StudentEscrow.Application.Kyc;

// What the CCCD QR holds, or what the user typed when it could not be read.
public sealed record CccdData(string Number, string FullName, DateOnly DateOfBirth);

// Typed by the user only when the QR cannot be read; the attempt then always goes to an Admin.
public sealed class ManualCccdRequest
{
    public string? Number { get; init; }
    public string? FullName { get; init; }
    public string? DateOfBirth { get; init; }
}

public sealed record KycAdminRow(Guid Id, string Email, string AccountName, string FullName, DateOnly? DateOfBirth, int? Age,
    string? CccdLast4, bool QrRead, string? Method, string? Challenge, string? Flags, string Status, string? ReasonCode, bool? LivenessPassed,
    double? SpoofScore, double? MatchScore, double? MatchThreshold, DateTimeOffset SubmittedAt, DateTimeOffset? ReviewedAt);

public sealed record KycReviewEntry(string Decision, string? ReasonCode, string? Note, string? AdminEmail, DateTimeOffset At);

public sealed record KycAdminDetail(KycAdminRow Submission, string? WalletAddress, string? ReviewNote, IReadOnlyList<string> Images,
    DateTimeOffset? ImagesDeletedAt, IReadOnlyList<KycReviewEntry> Log, string? FaceReport = null, string? ModelVersion = null);

public sealed class KycDecisionRequest
{
    public bool Approve { get; init; }
    public string? Note { get; init; }
}

public static class EkycRules
{
    public const int AdultAge = 18;
    public const int NoteMin = 5, NoteMax = 500;
    public static readonly TimeSpan DraftLifetime = TimeSpan.FromHours(24);
    private static readonly TimeZoneInfo Vietnam = FindVietnam();

    // Chip CCCD and the 2024 Căn cước card: "number|old CMND|full name|ddMMyyyy birth|gender|address|ddMMyyyy issue".
    // The old CMND field is often empty. Anything else is not a CCCD and is refused rather than guessed at.
    public static CccdData? ParseQr(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Trim().Split('|');
        if (parts.Length < 6) return null;
        var number = parts[0].Trim();
        var name = CleanName(parts[2]);
        if (!IsNumber(number) || name is null) return null;
        return DateOnly.TryParseExact(parts[3].Trim(), "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var birth)
            ? new CccdData(number, name, birth) : null;
    }

    public static CccdData Manual(ManualCccdRequest? request, DateOnly today)
    {
        var number = request?.Number?.Trim() ?? "";
        var name = CleanName(request?.FullName);
        if (!IsNumber(number))
            throw new ApplicationError("CCCD_NUMBER_INVALID", "Số CCCD gồm đúng 12 chữ số.", 400);
        if (name is null)
            throw new ApplicationError("CCCD_NAME_INVALID", "Nhập họ tên như trên CCCD.", 400);
        if (!DateOnly.TryParseExact(request?.DateOfBirth?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var birth))
            throw new ApplicationError("CCCD_BIRTH_INVALID", "Ngày sinh không hợp lệ.", 400);
        return Check(new CccdData(number, name, birth), today);
    }

    public static CccdData Check(CccdData data, DateOnly today) =>
        data.DateOfBirth > today || data.DateOfBirth.Year < 1900
            ? throw new ApplicationError("CCCD_BIRTH_INVALID", "Ngày sinh không hợp lệ.", 400) : data;

    public static bool IsNumber(string? value) => value is { Length: 12 } && value.All(char.IsAsciiDigit);

    public static int Age(DateOnly birth, DateOnly today)
    {
        var age = today.Year - birth.Year;
        return birth.AddYears(age) > today ? age - 1 : age;
    }

    public static bool IsAdult(DateOnly birth, DateOnly today) => Age(birth, today) >= AdultAge;

    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Vietnam).DateTime);

    // Case, accents and spacing differ between what people type and what the card prints; the letters must not.
    public static bool SameName(string a, string b) => Fold(a) == Fold(b);

    public static string Fold(string value)
    {
        var builder = new StringBuilder();
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var letter = c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c);
            if (char.IsLetter(letter)) builder.Append(letter);
            else if (char.IsWhiteSpace(letter) && builder.Length > 0 && builder[^1] != ' ') builder.Append(' ');
        }
        return builder.ToString().Trim();
    }

    public static string? ValidNote(string? note, bool required)
    {
        var text = note?.Trim();
        if (string.IsNullOrEmpty(text))
            return required ? throw new ApplicationError("KYC_NOTE_REQUIRED", $"Ghi lý do từ chối ({NoteMin}–{NoteMax} ký tự).", 400) : null;
        return text.Length is < NoteMin or > NoteMax
            ? throw new ApplicationError("KYC_NOTE_INVALID", $"Lý do dài {NoteMin}–{NoteMax} ký tự.", 400) : text;
    }

    public static string ReasonLabel(string? code) => code switch
    {
        "UNDERAGE" => "Chưa đủ 18 tuổi",
        "ADMIN_REJECTED" => "Admin từ chối",
        FaceRules.SpoofSuspected => "Khuôn mặt trước webcam có dấu hiệu là ảnh in hoặc màn hình",
        FaceRules.FaceMismatch => "Khuôn mặt không khớp ảnh trên CCCD",
        FaceRules.FaceChanged => "Khuôn mặt thay đổi giữa các khung hình",
        FaceRules.LivenessFailed => "Không thấy đủ các thử thách webcam",
        "MOCK_DOCUMENT_FAILED" => "Giấy tờ mẫu không đạt",
        "MOCK_SELFIE_FAILED" => "Ảnh mẫu không đạt",
        null => "",
        _ => code
    };

    private static string? CleanName(string? value)
    {
        var name = string.Join(' ', (value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return name.Length is >= 2 and <= 100 && name.Any(char.IsLetter) ? name : null;
    }

    private static TimeZoneInfo FindVietnam()
    {
        foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) return zone;
        return TimeZoneInfo.CreateCustomTimeZone("ICT", TimeSpan.FromHours(7), "ICT", "ICT");
    }
}

// Plan 12.5 option A. The server picks the order of the challenges and signs it, so the browser cannot choose an easier
// script or reuse an old recording: the ticket names the draft it was issued for and expires.
public sealed record LivenessChallenge(string Token, IReadOnlyList<string> Actions, DateTimeOffset ExpiresAt);

public sealed record LivenessTicket(Guid SubmissionId, Guid UserId, IReadOnlyList<string> Actions, DateTimeOffset IssuedAt);

public static class LivenessRules
{
    public const string Left = "left", Right = "right", Blink = "blink";
    public static readonly IReadOnlyList<string> AllActions = [Left, Right, Blink];
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(3);
    // Three challenges with a hold on each cannot be done faster than this by a person.
    public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(3);
    // frame-1: looking straight before; frame-2..4: one per challenge, in the ticket's order; frame-5: looking straight after.
    public const int FrameCount = 5;

    public static bool IsFrontal(int index) => index == 0 || index == FrameCount - 1;

    public static string[] Shuffle() => AllActions.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToArray();

    public static string Encode(LivenessTicket ticket, byte[] key)
    {
        var payload = Encoding.UTF8.GetBytes($"v1|{ticket.SubmissionId:N}|{ticket.UserId:N}|{string.Join(',', ticket.Actions)}|{ticket.IssuedAt.ToUnixTimeMilliseconds()}");
        return $"{Base64Url(payload)}.{Base64Url(HMACSHA256.HashData(key, payload))}";
    }

    // Null for anything not signed with this key or not in the expected shape.
    public static LivenessTicket? Decode(string? token, byte[] key)
    {
        var parts = token?.Split('.');
        if (parts is not { Length: 2 }) return null;
        byte[] payload, signature;
        try { (payload, signature) = (FromBase64Url(parts[0]), FromBase64Url(parts[1])); }
        catch (FormatException) { return null; }
        if (!CryptographicOperations.FixedTimeEquals(signature, HMACSHA256.HashData(key, payload))) return null;
        var fields = Encoding.UTF8.GetString(payload).Split('|');
        if (fields.Length != 5 || fields[0] != "v1" || !Guid.TryParseExact(fields[1], "N", out var submission)
            || !Guid.TryParseExact(fields[2], "N", out var user) || !long.TryParse(fields[4], out var issued)) return null;
        var actions = fields[3].Split(',');
        if (actions.Length != AllActions.Count || actions.Distinct().Count() != actions.Length || !actions.All(AllActions.Contains)) return null;
        return new LivenessTicket(submission, user, actions, DateTimeOffset.FromUnixTimeMilliseconds(issued));
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded + new string('=', (4 - padded.Length % 4) % 4));
    }
}
