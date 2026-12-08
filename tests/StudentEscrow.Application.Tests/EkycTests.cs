using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Kyc;
using StudentEscrow.Domain.Kyc;
using StudentEscrow.Domain.Users;
using StudentEscrow.Infrastructure.Kyc;
using StudentEscrow.Infrastructure.Persistence;
using Xunit;
using ZXing;
using ZXing.QrCode;

namespace StudentEscrow.Application.Tests;

// Made-up numbers only: no real CCCD data in tests.
internal static class CccdImages
{
    public const string AdultNumber = "001099000001";

    public static string Qr(string number = AdultNumber, string name = "Nguyễn Văn Thử", string birth = "15032000") =>
        $"{number}|123456789|{name}|{birth}|Nam|Số 1 Đường Thử, Hà Nội|01012022";

    // A light card with dark text-like strokes and the QR in its top-right corner, on a darker table.
    public static byte[] Card(string? qr, int seed = 1, byte background = 120)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(1800, 1200, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(background, background, background));
            using var card = new SKPaint { Color = new SKColor(225, 228, 220) };
            canvas.DrawRoundRect(new SKRect(100, 100, 1700, 1100), 40, 40, card);
            var random = new Random(seed);
            using var ink = new SKPaint { Color = new SKColor(30, 30, 40), StrokeWidth = 3 };
            for (var line = 0; line < 14; line++)
                for (var x = 160; x < 1100; x += random.Next(14, 30))
                    canvas.DrawRect(new SKRect(x, 200 + line * 60, x + random.Next(4, 12), 200 + line * 60 + random.Next(18, 34)), ink);
            if (qr is not null)
            {
                var writer = new ZXing.SkiaSharp.BarcodeWriter
                {
                    Format = BarcodeFormat.QR_CODE,
                    Options = new QrCodeEncodingOptions { Width = 360, Height = 360, Margin = 2, CharacterSet = "UTF-8" }
                };
                using var code = writer.Write(qr);
                using var picture = SKImage.FromBitmap(code);
                canvas.DrawImage(picture, 1260, 160, new SKSamplingOptions(SKFilterMode.Nearest));
            }
        }
        return KycImageReader.Jpeg(bitmap, 92);
    }

    public static byte[] Flat(byte gray, int width = 1600, int height = 1200)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(new SKColor(gray, gray, gray));
        return KycImageReader.Jpeg(bitmap);
    }

    // A face-sized blob with detail, enough to pass the photo checks; face checks come with the models.
    public static byte[] Selfie() => Card(null, seed: 7);
}

public sealed class EkycRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 7);

    [Fact]
    public void TheCccdQrGivesNumberNameAndBirthDate()
    {
        var data = EkycRules.ParseQr(CccdImages.Qr());
        Assert.Equal(new CccdData(CccdImages.AdultNumber, "Nguyễn Văn Thử", new DateOnly(2000, 3, 15)), data);
        Assert.NotNull(EkycRules.ParseQr($"{CccdImages.AdultNumber}||Trần Thị B|01012001|Nữ|Huế|02022023"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://example.test")]
    [InlineData("00109900000|1|Tên|15032000|Nam|X|01012022")]
    [InlineData("0010990000AB|1|Tên|15032000|Nam|X|01012022")]
    [InlineData("001099000001|1|Tên|31022000|Nam|X|01012022")]
    [InlineData("001099000001|1|Tên|15032000")]
    public void AnythingElseIsNotACccd(string text) => Assert.Null(EkycRules.ParseQr(text));

    [Theory]
    [InlineData("2008-12-07", true)]
    [InlineData("2008-12-08", false)]
    [InlineData("1990-01-01", true)]
    [InlineData("2010-06-01", false)]
    public void EighteenIsCountedFromTheBirthday(string birth, bool adult) =>
        Assert.Equal(adult, EkycRules.IsAdult(DateOnly.Parse(birth), Today));

    [Fact]
    public void TheDateIsVietnameseTime() =>
        Assert.Equal(new DateOnly(2026, 12, 8), EkycRules.Today(new DateTimeOffset(2026, 12, 7, 17, 30, 0, TimeSpan.Zero)));

    [Theory]
    [InlineData("Nguyễn Văn Thử", "nguyen van thu", true)]
    [InlineData("ĐẶNG  THỊ   HOA", "Đặng Thị Hoa", true)]
    [InlineData("Nguyễn Văn Thử", "Nguyễn Văn Thư", true)]
    [InlineData("Nguyễn Văn Thử", "Nguyễn Văn Thắng", false)]
    public void NamesCompareWithoutCaseAccentsOrSpacing(string a, string b, bool same) => Assert.Equal(same, EkycRules.SameName(a, b));

    [Fact]
    public void TypedDetailsAreCheckedLikeTheQr()
    {
        Assert.Equal("CCCD_NUMBER_INVALID", Assert.Throws<ApplicationError>(() => EkycRules.Manual(new ManualCccdRequest { Number = "123", FullName = "Tên Thử", DateOfBirth = "2000-01-01" }, Today)).Code);
        Assert.Equal("CCCD_NAME_INVALID", Assert.Throws<ApplicationError>(() => EkycRules.Manual(new ManualCccdRequest { Number = CccdImages.AdultNumber, FullName = " ", DateOfBirth = "2000-01-01" }, Today)).Code);
        Assert.Equal("CCCD_BIRTH_INVALID", Assert.Throws<ApplicationError>(() => EkycRules.Manual(new ManualCccdRequest { Number = CccdImages.AdultNumber, FullName = "Tên Thử", DateOfBirth = "2030-01-01" }, Today)).Code);
        Assert.Equal(new DateOnly(2000, 1, 1), EkycRules.Manual(new ManualCccdRequest { Number = CccdImages.AdultNumber, FullName = " Tên  Thử ", DateOfBirth = "2000-01-01" }, Today).DateOfBirth);
    }

    [Fact]
    public void ARejectionNeedsAReasonAndApprovalDoesNot()
    {
        Assert.Equal("KYC_NOTE_REQUIRED", Assert.Throws<ApplicationError>(() => EkycRules.ValidNote(" ", true)).Code);
        Assert.Equal("KYC_NOTE_INVALID", Assert.Throws<ApplicationError>(() => EkycRules.ValidNote("abc", false)).Code);
        Assert.Null(EkycRules.ValidNote(null, false));
    }
}

public sealed class KycVaultTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kyc-test-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private KycVault Vault(byte fill = 1) => new(Enumerable.Repeat(fill, 32).ToArray(), Enumerable.Repeat((byte)2, 32).ToArray(), root);

    [Fact]
    public async Task ImagesAreEncryptedBoundToTheirAttemptAndGoneAfterDelete()
    {
        var vault = Vault();
        var (id, other) = (Guid.NewGuid(), Guid.NewGuid());
        var image = CccdImages.Flat(128, 900, 600);
        await vault.SaveAsync(id, "front", image, default);
        var stored = await File.ReadAllBytesAsync(Path.Combine(root, id.ToString("N"), "front.bin"));
        Assert.DoesNotContain(Convert.ToBase64String(image[..64]), Convert.ToBase64String(stored));
        Assert.Equal(image, await vault.ReadAsync(id, "front", default));
        Assert.Equal(["front"], vault.List(id));

        // A file moved to another attempt or read with another key does not decrypt.
        Directory.CreateDirectory(Path.Combine(root, other.ToString("N")));
        File.Copy(Path.Combine(root, id.ToString("N"), "front.bin"), Path.Combine(root, other.ToString("N"), "front.bin"));
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => vault.ReadAsync(other, "front", default));
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => Vault(9).ReadAsync(id, "front", default));

        vault.Delete(id);
        Assert.False(Directory.Exists(Path.Combine(root, id.ToString("N"))));
        Assert.Null(await vault.ReadAsync(id, "front", default));
        Assert.Null(await vault.ReadAsync(id, "../front", default));
    }

    [Fact]
    public void TheCardNumberIsKeptOnlyAsAKeyedHash()
    {
        var vault = Vault();
        Assert.Equal(vault.Hmac(CccdImages.AdultNumber), vault.Hmac(CccdImages.AdultNumber));
        Assert.NotEqual(vault.Hmac(CccdImages.AdultNumber), vault.Hmac("001099000002"));
        Assert.Equal(32, vault.Hmac(CccdImages.AdultNumber).Length);
    }
}

public sealed class KycImageReaderTests
{
    private readonly KycImageReader reader = new(new KycSettings());

    [Fact]
    public void ACardPhotoPassesAndItsQrIsRead()
    {
        var result = reader.Read(CccdImages.Card(CccdImages.Qr()), "mặt trước", true);
        Assert.Equal(CccdImages.Qr(), result.QrText);
        Assert.False(result.EdgesCut);
        // Stored copy is a re-encoded JPEG no larger than 2000 px.
        using var stored = KycImageReader.Decode(result.Jpeg)!;
        Assert.True(Math.Max(stored.Width, stored.Height) <= 2000);
    }

    [Theory]
    [InlineData(20, "IMAGE_TOO_DARK")]
    [InlineData(250, "IMAGE_TOO_BRIGHT")]
    [InlineData(128, "IMAGE_BLURRY")]
    public void PoorPhotosAreRefusedWithAReasonToRetake(byte gray, string code) =>
        Assert.Equal(code, Assert.Throws<ApplicationError>(() => reader.Read(CccdImages.Flat(gray), "mặt trước", true)).Code);

    [Fact]
    public void SmallOrNonImageFilesAreRefused()
    {
        Assert.Equal("IMAGE_TOO_SMALL", Assert.Throws<ApplicationError>(() => reader.Read(CccdImages.Flat(128, 600, 400), "mặt sau", true)).Code);
        Assert.Equal("IMAGE_UNREADABLE", Assert.Throws<ApplicationError>(() => reader.Read("not an image"u8.ToArray(), "mặt sau", true)).Code);
    }
}

[Collection("Sql")]
public sealed class EkycSqlTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kyc-sql-" + Guid.NewGuid().ToString("N"));
    private readonly KycVault vault;
    private readonly KycSettings settings = new();

    public EkycSqlTests() => vault = new KycVault(Enumerable.Repeat((byte)3, 32).ToArray(), Enumerable.Repeat((byte)4, 32).ToArray(), root);
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    private static StudentEscrowDbContext Database() => new(new DbContextOptionsBuilder<StudentEscrowDbContext>()
        .UseSqlServer(Environment.GetEnvironmentVariable("STUDENT_ESCROW_SQL_TEST_CONNECTION")).Options);

    private EkycService Service(StudentEscrowDbContext db, TimeProvider? clock = null) => new(db, vault, new KycImageReader(settings),
        new KycService(new KycRepository(db), new WalletRepository(db), settings, clock ?? TimeProvider.System), clock ?? TimeProvider.System);

    // Each test uses its own card numbers: the SQL database is shared and keeps rows between runs.
    private static string Number() => "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString();

    private static async Task<Guid> UserAsync(string name = "Nguyễn Văn Thử")
    {
        await using var db = Database();
        var id = Guid.NewGuid();
        db.Add(new User(id, $"{Guid.NewGuid():N}@example.test", name, "hash", DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();
        return id;
    }

    private async Task<KycResponse> DocumentAsync(Guid user, string? qr, ManualCccdRequest? manual = null)
    {
        await using var db = Database();
        return await Service(db).SubmitDocumentAsync(user, new MemoryStream(CccdImages.Card(qr)), new MemoryStream(CccdImages.Card(null, 2)), manual, default);
    }

    private async Task<KycResponse> SelfieAsync(Guid user)
    {
        await using var db = Database();
        return await Service(db).SubmitSelfieAsync(user, new MemoryStream(CccdImages.Selfie()), default);
    }

    private static async Task<KycSubmission> CurrentAsync(Guid user)
    {
        await using var db = Database();
        return await KycRepository.Current(db, user).AsNoTracking().FirstAsync();
    }

    [Fact]
    public async Task TheCardIsReadThenTheSelfieSendsItToTheAdminQueue()
    {
        var user = await UserAsync();
        var number = Number();
        var draft = await DocumentAsync(user, CccdImages.Qr(number));
        Assert.Equal((KycStatus.Draft, "Nguyễn Văn Thử", number[^4..], true, null), (draft.Status, draft.FullName, draft.CccdLast4, draft.QrRead, draft.Flags));
        var row = await CurrentAsync(user);
        Assert.Equal(["back", "front"], vault.List(row.Id));
        Assert.DoesNotContain(number, System.Text.Json.JsonSerializer.Serialize(row));

        var pending = await SelfieAsync(user);
        Assert.Equal((KycStatus.Pending, KycMethod.Upload), (pending.Status, pending.Method));
        Assert.Equal(["back", "front", "selfie"], vault.List(row.Id));
        await using var db = Database();
        Assert.Contains(await Service(db).QueueAsync(KycStatus.Pending, default), item => item.Id == row.Id && item.Age >= 18);
        var error = await Assert.ThrowsAsync<ApplicationError>(() => DocumentAsync(user, CccdImages.Qr(number)));
        Assert.Equal("KYC_PENDING", error.Code);
    }

    [Fact]
    public async Task AnUnreadableQrNeedsTypedDetailsAndIsFlaggedForTheAdmin()
    {
        var user = await UserAsync("Tên Khác Hẳn");
        Assert.Equal("QR_UNREADABLE", (await Assert.ThrowsAsync<ApplicationError>(() => DocumentAsync(user, null))).Code);
        var draft = await DocumentAsync(user, null, new ManualCccdRequest { Number = Number(), FullName = "Nguyễn Văn Thử", DateOfBirth = "2000-03-15" });
        Assert.False(draft.QrRead);
        Assert.Equal("manual-entry,name-mismatch", draft.Flags);
    }

    [Fact]
    public async Task UnderEighteenIsRejectedAtOnceAndNoImageIsKept()
    {
        var user = await UserAsync();
        var young = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-17).ToString("ddMMyyyy");
        var result = await DocumentAsync(user, CccdImages.Qr(Number(), birth: young));
        Assert.Equal((KycStatus.Rejected, "UNDERAGE"), (result.Status, result.ReasonCode));
        var row = await CurrentAsync(user);
        Assert.Empty(vault.List(row.Id));
        Assert.NotNull(row.ImagesDeletedAt);
    }

    [Fact]
    public async Task OneCardServesOneAccount()
    {
        var number = Number();
        var (first, second) = (await UserAsync(), await UserAsync());
        await DocumentAsync(first, CccdImages.Qr(number));
        // A draft does not hold the card yet; sending the face does.
        await DocumentAsync(second, CccdImages.Qr(number));
        await SelfieAsync(first);
        Assert.Equal("CCCD_IN_USE", (await Assert.ThrowsAsync<ApplicationError>(() => SelfieAsync(second))).Code);
        var third = await UserAsync();
        Assert.Equal("CCCD_IN_USE", (await Assert.ThrowsAsync<ApplicationError>(() => DocumentAsync(third, CccdImages.Qr(number)))).Code);
    }

    [Fact]
    public async Task ANewUploadReplacesTheDraftAndItsImages()
    {
        var user = await UserAsync();
        await DocumentAsync(user, CccdImages.Qr(Number()));
        var old = await CurrentAsync(user);
        await DocumentAsync(user, CccdImages.Qr(Number()));
        var next = await CurrentAsync(user);
        Assert.NotEqual(old.Id, next.Id);
        Assert.Empty(vault.List(old.Id));
        await using var db = Database();
        Assert.False(await db.KycSubmissions.AnyAsync(item => item.Id == old.Id));
        Assert.Equal("KYC_DOCUMENT_REQUIRED", (await Assert.ThrowsAsync<ApplicationError>(() =>
            Service(db).SubmitSelfieAsync(Guid.NewGuid(), new MemoryStream(CccdImages.Selfie()), default))).Code);
    }

    [Fact]
    public async Task TheAdminDecidesWithAReasonImagesAreDeletedAndTheUserMayRetryAfterARejection()
    {
        var (user, admin) = (await UserAsync(), await UserAsync("Admin Thử"));
        var number = Number();
        await DocumentAsync(user, CccdImages.Qr(number));
        await SelfieAsync(user);
        var id = (await CurrentAsync(user)).Id;
        await using (var db = Database())
        {
            var service = Service(db);
            Assert.Equal("KYC_NOTE_REQUIRED", (await Assert.ThrowsAsync<ApplicationError>(() => service.DecideAsync(admin, id, new KycDecisionRequest { Approve = false }, default))).Code);
            Assert.Equal("KYC_SELF_REVIEW", (await Assert.ThrowsAsync<ApplicationError>(() => service.DecideAsync(user, id, new KycDecisionRequest { Approve = true }, default))).Code);
            Assert.NotEmpty(await service.ImageAsync(id, "selfie", default));
            var detail = await service.DecideAsync(admin, id, new KycDecisionRequest { Approve = false, Note = "Ảnh chân dung không rõ mặt" }, default);
            Assert.Equal(KycStatus.Rejected, detail.Submission.Status);
            Assert.Empty(detail.Images);
            Assert.NotNull(detail.ImagesDeletedAt);
            Assert.Equal(KycStatus.Rejected, Assert.Single(detail.Log).Decision);
            Assert.Equal("KYC_IMAGE_GONE", (await Assert.ThrowsAsync<ApplicationError>(() => service.ImageAsync(id, "selfie", default))).Code);
            Assert.Equal("KYC_NOT_PENDING", (await Assert.ThrowsAsync<ApplicationError>(() => service.DecideAsync(admin, id, new KycDecisionRequest { Approve = true }, default))).Code);
        }
        await using (var db = Database())
        {
            var seen = await new KycService(new KycRepository(db), new WalletRepository(db), settings, TimeProvider.System).GetAsync(user, default);
            Assert.Equal(("Ảnh chân dung không rõ mặt", "Admin từ chối"), (seen.ReviewNote, seen.ReasonLabel));
        }

        // The same card can be sent again after a rejection, and this time approved.
        await DocumentAsync(user, CccdImages.Qr(number));
        await SelfieAsync(user);
        var retry = (await CurrentAsync(user)).Id;
        await using (var db = Database())
        {
            var approved = await Service(db).DecideAsync(admin, retry, new KycDecisionRequest { Approve = true }, default);
            Assert.Equal(KycStatus.Verified, approved.Submission.Status);
            Assert.Equal(2, await db.KycSubmissions.CountAsync(item => item.UserId == user));
        }
        Assert.Equal("KYC_ALREADY_VERIFIED", (await Assert.ThrowsAsync<ApplicationError>(() => DocumentAsync(user, CccdImages.Qr(number)))).Code);
    }

    [Fact]
    public async Task DraftsLeftForADayAreDeleted()
    {
        var user = await UserAsync();
        await DocumentAsync(user, CccdImages.Qr(Number()));
        var id = (await CurrentAsync(user)).Id;
        await using var db = Database();
        await Service(db, new ShiftedClock(TimeSpan.FromHours(25))).PurgeDraftsAsync(default);
        Assert.False(await db.KycSubmissions.AnyAsync(item => item.Id == id));
        Assert.Empty(vault.List(id));
    }

    private sealed class ShiftedClock(TimeSpan shift) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + shift;
    }
}
