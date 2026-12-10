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

    // Like a real phone photo: 4000x3000, the card turned 90° on a grained table, the QR about 220 px, slightly soft and
    // printed over the card's guilloche pattern. ZXing alone misses it, in the whole image and in each quarter; the reader
    // has to find where it is and enlarge it.
    public static byte[] PhonePhoto(string qr)
    {
        var smooth = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        using var bitmap = new SKBitmap(new SKImageInfo(4000, 3000, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(196, 150, 110));
            var random = new Random(3);
            using var grain = new SKPaint { Color = new SKColor(150, 105, 70), StrokeWidth = 2 };
            for (var i = 0; i < 1500; i++)
            {
                float x = random.Next(4000), y = random.Next(3000);
                canvas.DrawLine(x, y, x + random.Next(10, 60), y + random.Next(-2, 3), grain);
            }
            canvas.Translate(2800, 500);
            canvas.RotateDegrees(90);
            using var card = new SKPaint { Color = new SKColor(185, 220, 228) };
            canvas.DrawRoundRect(new SKRect(0, 0, 2000, 1250), 40, 40, card);
            using var guilloche = new SKPaint { Color = new SKColor(120, 175, 190), StrokeWidth = 3, IsStroke = true, IsAntialias = true };
            for (var radius = 40; radius < 900; radius += 14) canvas.DrawCircle(1500, 350, radius, guilloche);
            using var ink = new SKPaint { Color = new SKColor(30, 30, 40) };
            for (var line = 0; line < 9; line++)
                for (var x = 700; x < 1900; x += random.Next(14, 30))
                    canvas.DrawRect(new SKRect(x, 420 + line * 80, x + random.Next(4, 12), 420 + line * 80 + random.Next(20, 40)), ink);
            var writer = new ZXing.SkiaSharp.BarcodeWriter
            {
                Format = BarcodeFormat.QR_CODE,
                Options = new QrCodeEncodingOptions { Width = 400, Height = 400, Margin = 0, CharacterSet = "UTF-8" }
            };
            using var code = writer.Write(qr);
            // Dark modules in ink; light modules let the card and its pattern show through.
            using var modules = new SKBitmap(code.Info);
            for (var y = 0; y < code.Height; y++)
                for (var x = 0; x < code.Width; x++)
                    modules.SetPixel(x, y, code.GetPixel(x, y).Red < 128 ? new SKColor(45, 45, 55) : SKColors.Transparent);
            using var picture = SKImage.FromBitmap(modules);
            using var soft = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(1.5f, 1.5f) };
            canvas.DrawImage(picture, new SKRect(1650, 60, 1650 + 220, 60 + 220), smooth, soft);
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

    [Fact]
    public void ALivenessTicketRoundTripsAndAnyChangeBreaksIt()
    {
        var key = Enumerable.Repeat((byte)9, 32).ToArray();
        var ticket = new LivenessTicket(Guid.NewGuid(), Guid.NewGuid(), ["blink", "left", "right"], DateTimeOffset.FromUnixTimeMilliseconds(1_765_000_000_000));
        var token = LivenessRules.Encode(ticket, key);
        var back = LivenessRules.Decode(token, key)!;
        Assert.Equal((ticket.SubmissionId, ticket.UserId, ticket.IssuedAt), (back.SubmissionId, back.UserId, back.IssuedAt));
        Assert.Equal(ticket.Actions, back.Actions);

        Assert.Null(LivenessRules.Decode(token, Enumerable.Repeat((byte)8, 32).ToArray()));
        var payload = token.Split('.')[0];
        var easier = LivenessRules.Encode(ticket with { Actions = ["left", "left", "left"] }, Enumerable.Repeat((byte)8, 32).ToArray());
        Assert.Null(LivenessRules.Decode($"{easier.Split('.')[0]}.{token.Split('.')[1]}", key));
        Assert.Null(LivenessRules.Decode(payload, key));
        Assert.Null(LivenessRules.Decode("not.base64!", key));
        Assert.Null(LivenessRules.Decode(null, key));
    }

    [Fact]
    public void TheChallengesAreEachActionOnceInSomeOrder()
    {
        var orders = Enumerable.Range(0, 60).Select(_ => LivenessRules.Shuffle()).ToList();
        Assert.All(orders, order => Assert.Equal(LivenessRules.AllActions.Order(), order.Order()));
        Assert.True(orders.Select(order => string.Join(',', order)).Distinct().Count() > 1);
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
    public void ASmallTurnedQrInAPhonePhotoIsFoundAtTheSizesTheBrowserSends()
    {
        // A full-length address, as on real cards, makes a denser QR with smaller modules.
        var qr = $"{CccdImages.AdultNumber}|123456789|Nguyễn Văn Thử|15032000|Nam|Số 1 Đường Thử, Phường Một, Quận Hai, Hà Nội|01012022";
        Assert.NotNull(EkycRules.ParseQr(qr));
        using var photo = KycImageReader.Decode(CccdImages.PhonePhoto(qr))!;
        var plain = new ZXing.SkiaSharp.BarcodeReader { AutoRotate = true, Options = new ZXing.Common.DecodingOptions { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true } };
        Assert.Null(plain.Decode(photo));
        Assert.Equal(qr, KycImageReader.ReadQr(photo));
        // The browser sends cards at up to 3000 px.
        using var sent = KycImageReader.Fit(photo, 3000)!;
        using var again = KycImageReader.Decode(KycImageReader.Jpeg(sent, 92))!;
        Assert.Equal(qr, KycImageReader.ReadQr(again));
    }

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

    private Task<(KycImage Image, bool Blurry)> Frame(byte[] bytes, bool frontal) => reader.ReadFrameAsync(new MemoryStream(bytes), "khung hình", frontal, default);

    [Fact]
    public async Task WebcamFramesAreCheckedForLightOnlyWhenLookingStraightAndBlurOnlyFlags()
    {
        var (sharp, sharpBlurry) = await Frame(CccdImages.Card(null, 3), true);
        Assert.False(sharpBlurry);
        Assert.NotNull(KycImageReader.Decode(sharp.Jpeg));
        Assert.Equal("FRAME_TOO_DARK", (await Assert.ThrowsAsync<ApplicationError>(() => Frame(CccdImages.Flat(20, 1280, 720), true))).Code);
        Assert.Equal("FRAME_TOO_BRIGHT", (await Assert.ThrowsAsync<ApplicationError>(() => Frame(CccdImages.Flat(250, 1280, 720), true))).Code);
        // A turned head can be dim or smeared; the frames that matter for 12c are the straight ones.
        Assert.True((await Frame(CccdImages.Flat(20, 1280, 720), false)).Blurry);
        Assert.Equal("FRAME_TOO_SMALL", (await Assert.ThrowsAsync<ApplicationError>(() => Frame(CccdImages.Flat(128, 600, 400), false))).Code);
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

    private EkycService Service(StudentEscrowDbContext db, TimeProvider? clock = null, IFaceAnalyzer? faces = null) => new(db, vault, new KycImageReader(settings),
        new KycService(new KycRepository(db), new WalletRepository(db), settings, clock ?? TimeProvider.System), clock ?? TimeProvider.System,
        faces ?? new ScriptedFaces(null), Thresholds(db, faces), Microsoft.Extensions.Logging.Abstractions.NullLogger<EkycService>.Instance);

    private KycCalibrationService Thresholds(StudentEscrowDbContext db, IFaceAnalyzer? faces = null) => new(db, settings, faces ?? new ScriptedFaces(null),
        TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<KycCalibrationService>.Instance);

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

    private async Task<KycResponse> SelfieAsync(Guid user, IFaceAnalyzer? faces = null)
    {
        await using var db = Database();
        return await Service(db, faces: faces).SubmitSelfieAsync(user, new MemoryStream(CccdImages.Selfie()), default);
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

    private static List<Stream> Frames(int count = LivenessRules.FrameCount) =>
        Enumerable.Range(0, count).Select(i => (Stream)new MemoryStream(CccdImages.Card(null, 10 + i))).ToList();

    private async Task<KycResponse> WebcamAsync(Guid user, string? token, TimeSpan after, List<Stream>? frames = null, IFaceAnalyzer? faces = null)
    {
        await using var db = Database();
        return await Service(db, new ShiftedClock(after), faces).SubmitWebcamAsync(user, token, frames ?? Frames(), default);
    }

    private async Task<LivenessChallenge> LivenessAsync(Guid user)
    {
        await using var db = Database();
        return await Service(db).StartLivenessAsync(user, default);
    }

    [Fact]
    public async Task WebcamChallengesSendFiveLabelledFramesToTheAdminQueue()
    {
        var user = await UserAsync();
        Assert.Equal("KYC_DOCUMENT_REQUIRED", (await Assert.ThrowsAsync<ApplicationError>(() => LivenessAsync(user))).Code);
        await DocumentAsync(user, CccdImages.Qr(Number()));
        var challenge = await LivenessAsync(user);
        Assert.Equal(LivenessRules.AllActions.Order(), challenge.Actions.Order());

        var pending = await WebcamAsync(user, challenge.Token, TimeSpan.FromSeconds(10));
        Assert.Equal((KycStatus.Pending, KycMethod.Webcam), (pending.Status, pending.Method));
        var row = await CurrentAsync(user);
        Assert.Equal(string.Join(',', challenge.Actions), row.Challenge);
        Assert.Equal(["back", "frame-1", "frame-2", "frame-3", "frame-4", "frame-5", "front"], vault.List(row.Id));
        await using var db = Database();
        var queued = Assert.Single(await Service(db).QueueAsync(KycStatus.Pending, default), item => item.Id == row.Id);
        Assert.Equal((KycMethod.Webcam, row.Challenge), (queued.Method, queued.Challenge));
        // The ticket is spent: the draft it named is no longer a draft.
        Assert.Equal("KYC_DOCUMENT_REQUIRED", (await Assert.ThrowsAsync<ApplicationError>(() => WebcamAsync(user, challenge.Token, TimeSpan.FromSeconds(20)))).Code);
    }

    [Fact]
    public async Task AWebcamTicketOnlyWorksForItsDraftInsideItsTimeWithAllFrames()
    {
        var (user, other) = (await UserAsync(), await UserAsync());
        await DocumentAsync(user, CccdImages.Qr(Number()));
        await DocumentAsync(other, CccdImages.Qr(Number()));
        var token = (await LivenessAsync(user)).Token;

        async Task<string> Code(Guid who, string? ticket, TimeSpan after, List<Stream>? frames = null) =>
            (await Assert.ThrowsAsync<ApplicationError>(() => WebcamAsync(who, ticket, after, frames))).Code;
        Assert.Equal("LIVENESS_INVALID", await Code(other, token, TimeSpan.FromSeconds(10)));
        Assert.Equal("LIVENESS_INVALID", await Code(user, "forged.ticket", TimeSpan.FromSeconds(10)));
        Assert.Equal("LIVENESS_TOO_FAST", await Code(user, token, TimeSpan.Zero));
        Assert.Equal("LIVENESS_EXPIRED", await Code(user, token, TimeSpan.FromMinutes(4)));
        Assert.Equal("FRAMES_INVALID", await Code(user, token, TimeSpan.FromSeconds(10), Frames(3)));

        // A new CCCD upload makes a new draft, so a ticket for the old one stops working.
        await DocumentAsync(user, CccdImages.Qr(Number()));
        Assert.Equal("LIVENESS_INVALID", await Code(user, token, TimeSpan.FromSeconds(10)));
        Assert.Equal(KycStatus.Draft, (await CurrentAsync(user)).Status);
    }

    [Fact]
    public async Task BlurryWebcamFramesAreFlaggedNotRefused()
    {
        var user = await UserAsync();
        await DocumentAsync(user, CccdImages.Qr(Number()));
        var token = (await LivenessAsync(user)).Token;
        var frames = Frames();
        frames[2] = new MemoryStream(CccdImages.Flat(128, 1280, 720));
        Assert.Equal(KycStatus.Pending, (await WebcamAsync(user, token, TimeSpan.FromSeconds(10), frames)).Status);
        // The models are not installed in this test, which is flagged too.
        Assert.Equal("blurry-frames,models-missing", (await CurrentAsync(user)).Flags);
    }

    // Card first, then one reading per frame in order (or the selfie): the order EkycService reads them.
    private static ScriptedFaces Script(params FaceReading[] readings) => new(readings);

    private async Task<(Guid User, LivenessChallenge Challenge)> ReadyForWebcamAsync()
    {
        var user = await UserAsync();
        await DocumentAsync(user, CccdImages.Qr(Number()));
        return (user, await LivenessAsync(user));
    }

    [Fact]
    public async Task ACleanWebcamPassIsApprovedWithoutAnAdminAndKeepsNoImage()
    {
        var (user, challenge) = await ReadyForWebcamAsync();
        var result = await WebcamAsync(user, challenge.Token, TimeSpan.FromSeconds(10), faces: Script(FaceSamples.Webcam(challenge.Actions, match: 0.62, live: 0.97)));
        Assert.Equal(KycStatus.Verified, result.Status);
        var row = await CurrentAsync(user);
        Assert.Equal((true, 0.97, FaceRules.ModelVersion), (row.LivenessPassed, Math.Round(row.SpoofScore!.Value, 2), row.ModelVersion));
        Assert.Equal(0.62, row.MatchScore!.Value, 3);
        Assert.Null(row.ReviewedByUserId);
        Assert.NotNull(row.FaceReport);
        Assert.NotNull(row.ImagesDeletedAt);
        Assert.Empty(vault.List(row.Id));
        await using var db = Database();
        var log = Assert.Single(await db.KycReviewLogs.Where(entry => entry.SubmissionId == row.Id).ToListAsync());
        Assert.Equal((KycStatus.Verified, "AUTO_VERIFIED", (Guid?)null), (log.Decision, log.ReasonCode, log.AdminUserId));
    }

    [Fact]
    public async Task APhotoInFrontOfTheWebcamIsRefusedAndTheUserMayStartAgain()
    {
        var (user, challenge) = await ReadyForWebcamAsync();
        var result = await WebcamAsync(user, challenge.Token, TimeSpan.FromSeconds(10), faces: Script(FaceSamples.Webcam(challenge.Actions, match: 0.62, live: 0.05)));
        Assert.Equal((KycStatus.Rejected, FaceRules.SpoofSuspected), (result.Status, result.ReasonCode));
        Assert.Equal("Khuôn mặt trước webcam có dấu hiệu là ảnh in hoặc màn hình", result.ReasonLabel);
        Assert.Empty(vault.List((await CurrentAsync(user)).Id));
        Assert.Equal(KycStatus.Draft, (await DocumentAsync(user, CccdImages.Qr(Number()))).Status);
    }

    [Fact]
    public async Task ChallengesTheServerCannotSeeKeepTheDraftForAnotherTry()
    {
        var (user, challenge) = await ReadyForWebcamAsync();
        var draft = await CurrentAsync(user);
        var readings = FaceSamples.Webcam(challenge.Actions, match: 0.62, live: 0.97);
        readings[1 + challenge.Actions.ToList().IndexOf(LivenessRules.Left) + 1] = new FaceReading(1, 0.5, 0.35);
        var error = await Assert.ThrowsAsync<ApplicationError>(() => WebcamAsync(user, challenge.Token, TimeSpan.FromSeconds(10), faces: Script(readings)));
        Assert.Equal("LIVENESS_NOT_PASSED", error.Code);
        Assert.Equal((draft.Id, KycStatus.Draft), ((await CurrentAsync(user)).Id, (await CurrentAsync(user)).Status));
        Assert.Equal(["back", "front"], vault.List(draft.Id));
        var again = await LivenessAsync(user);
        Assert.Equal(KycStatus.Verified, (await WebcamAsync(user, again.Token, TimeSpan.FromSeconds(10), faces: Script(FaceSamples.Webcam(again.Actions, match: 0.62, live: 0.97)))).Status);
    }

    [Fact]
    public async Task AnUncertainMatchWaitsForTheAdminWithItsScoresAndFrames()
    {
        var (user, challenge) = await ReadyForWebcamAsync();
        var result = await WebcamAsync(user, challenge.Token, TimeSpan.FromSeconds(10), faces: Script(FaceSamples.Webcam(challenge.Actions, match: 0.33, live: 0.97)));
        Assert.Equal(KycStatus.Pending, result.Status);
        var row = await CurrentAsync(user);
        Assert.Equal("match-low", row.Flags);
        Assert.Equal(7, vault.List(row.Id).Count);
        await using var db = Database();
        var detail = await Service(db).DetailAsync(row.Id, default);
        Assert.Contains("\"match\":0.33", detail.FaceReport);
    }

    [Fact]
    public async Task AnUploadedSelfieGetsScoresButIsNeverApprovedByTheModels()
    {
        var user = await UserAsync();
        await DocumentAsync(user, CccdImages.Qr(Number()));
        var card = FaceSamples.Card();
        var result = await SelfieAsync(user, Script(card, new FaceReading(1, 0.5, 0.35, 0.99, FaceSamples.Similar(card.Embedding!, 0.9))));
        Assert.Equal(KycStatus.Pending, result.Status);
        var row = await CurrentAsync(user);
        Assert.Equal((null, 0.99), (row.LivenessPassed, row.SpoofScore));
        Assert.Equal(0.9, row.MatchScore!.Value, 3);
        Assert.Null(row.Flags);
    }

    [Fact]
    public async Task AModelFailureLeavesTheAttemptToTheAdmin()
    {
        var (user, challenge) = await ReadyForWebcamAsync();
        Assert.Equal(KycStatus.Pending, (await WebcamAsync(user, challenge.Token, TimeSpan.FromSeconds(10), faces: Script())).Status);
        Assert.Equal("face-check-error", (await CurrentAsync(user)).Flags);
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

    [Fact]
    public async Task AdminThresholdsApplyToTheNextAttemptAndKeepAHistory()
    {
        var admin = await UserAsync("Admin Thử");
        await using (var db = Database())
        {
            var store = Thresholds(db);
            var bad = new FaceThresholds { MatchPassAt = 0.1, MatchRejectBelow = 0.3 };
            Assert.Equal("THRESHOLDS_INVALID", (await Assert.ThrowsAsync<ApplicationError>(() => store.SaveAsync(admin, new ThresholdUpdateRequest { Thresholds = bad }, default))).Code);
            // A strict approve threshold: the clean pass below now waits for an Admin.
            var state = await store.SaveAsync(admin, new ThresholdUpdateRequest { Thresholds = new FaceThresholds { MatchPassAt = 0.9 }, Note = "Thử ngưỡng chặt" }, default);
            Assert.True(state.FromAdmin);
            Assert.Equal(0.9, state.Current.MatchPassAt);
            Assert.Equal(new KycSettings().Face.MatchPassAt, state.Defaults.MatchPassAt);
            Assert.Equal("Thử ngưỡng chặt", state.History[0].Note);
        }
        try
        {
            var (user, challenge) = await ReadyForWebcamAsync();
            var result = await WebcamAsync(user, challenge.Token, TimeSpan.FromSeconds(10), faces: Script(FaceSamples.Webcam(challenge.Actions, match: 0.62, live: 0.97)));
            Assert.Equal(KycStatus.Pending, result.Status);
            var row = await CurrentAsync(user);
            Assert.Equal((0.9, "match-low"), (row.MatchThreshold, row.Flags));
            await using var db = Database();
            Assert.Contains(await Thresholds(db).ScoresAsync(default), score => score.Id == row.Id && score.Match is > 0.6);
        }
        finally
        {
            // The SQL database is shared: put the defaults back for the other tests.
            await using var db = Database();
            await Thresholds(db).SaveAsync(admin, new ThresholdUpdateRequest { Thresholds = new KycSettings().Face, Note = "Trả về mặc định sau test" }, default);
        }
    }

    [Fact]
    public async Task CalibrationScoresPhotosInMemoryAndSuggestsThresholds()
    {
        await using var db = Database();
        // Read order: every card, then each person's photos, then the fakes.
        var a = FaceSamples.Unit(0);
        var b = FaceSamples.Unit(2);
        var faces = Script(new FaceReading(1, Embedding: a), new FaceReading(1, Embedding: b),
            new FaceReading(1, 0.5, null, 0.95, FaceSamples.Similar(a, 0.7)), new FaceReading(1, 0.5, null, 0.9, FaceSamples.Similar(a, 0.6)),
            new FaceReading(1, 0.5, null, 0.85, FaceSamples.Similar(b, 0.65)),
            new FaceReading(1, 0.5, null, 0.08));
        var photo = new byte[] { 1 };
        var result = await Thresholds(db, faces).CalibrateAsync(
            [new CalibrationPerson("An", photo, [new("an-1.jpg", photo), new("an-2.jpg", photo)]), new CalibrationPerson("Bình", photo, [new("binh-1.jpg", photo)])],
            [new CalibrationPhoto("man-hinh.jpg", photo)], default);
        Assert.Equal(0.7, result.People[0].Photos[0].Genuine!.Value, 3);
        Assert.Equal("Bình", result.People[0].Photos[0].BestImpostorOf);
        Assert.Equal((3, 0.6), (result.Suggestion.Genuine.Count, result.Suggestion.Genuine.Min!.Value));
        Assert.Equal(0.08, Assert.Single(result.Fakes).Live);
        Assert.Equal(FaceCalibration.MinMatchPass, result.Suggestion.Thresholds.MatchPassAt);
        Assert.Equal(0.25, result.Suggestion.Thresholds.MatchRejectBelow, 3);
        Assert.Equal(FaceCalibration.MinLivePass, result.Suggestion.Thresholds.LivePassAt);
        Assert.Equal("MODELS_MISSING", (await Assert.ThrowsAsync<ApplicationError>(() =>
            Thresholds(db).CalibrateAsync([new CalibrationPerson("An", photo, [])], [], default))).Code);
    }

    private sealed class ShiftedClock(TimeSpan shift) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + shift;
    }
}

// Hands out prepared readings in call order; Ready is false when given none (models not installed), and it throws when
// it runs out (a model failure).
internal sealed class ScriptedFaces(FaceReading[]? readings) : IFaceAnalyzer
{
    private int next;
    public bool Ready => readings is not null;
    public FaceReading Read(byte[] image, FaceNeeds needs) =>
        next < readings!.Length ? readings[next++] : throw new InvalidOperationException("Model failed.");
}

internal static class FaceSamples
{
    public static float[] Unit(int axis) { var v = new float[8]; v[axis] = 1; return v; }

    // A unit vector whose cosine with `reference` (a unit vector on axis 0) is `cosine`.
    public static float[] Similar(float[] reference, double cosine)
    {
        var v = new float[reference.Length];
        for (var i = 0; i < v.Length; i++) v[i] = (float)(reference[i] * cosine);
        v[1] += (float)Math.Sqrt(1 - cosine * cosine);
        return v;
    }

    public static FaceReading Card() => new(1, 0.5, null, null, Unit(0));

    // Card, then five frames that show every challenge done as asked.
    public static FaceReading[] Webcam(IReadOnlyList<string> actions, double match, double live)
    {
        var card = Card();
        var face = Similar(card.Embedding!, match);
        var frames = new List<FaceReading> { card, new(1, 0.5, 0.35, live, face) };
        foreach (var action in actions)
            frames.Add(action switch
            {
                LivenessRules.Left => new FaceReading(1, 0.8),
                LivenessRules.Right => new FaceReading(1, 0.2),
                _ => new FaceReading(1, 0.5, 0.1, null, face)
            });
        frames.Add(new FaceReading(1, 0.52, 0.36, live, face));
        return frames.ToArray();
    }
}

public sealed class FaceRulesTests
{
    private static readonly FaceThresholds T = new();
    private static readonly string[] Actions = [LivenessRules.Blink, LivenessRules.Left, LivenessRules.Right];

    private static FaceVerdict Webcam(FaceReading[] readings, params string[] documentFlags) =>
        FaceRules.Webcam(readings[0], readings[1..], Actions, documentFlags, T);

    [Fact]
    public void OnlyACleanPassIsApproved()
    {
        var verdict = Webcam(FaceSamples.Webcam(Actions, 0.6, 0.95));
        Assert.Equal((KycStatus.Verified, (string?)null, (bool?)true), (verdict.Status, verdict.ReasonCode, verdict.LivenessPassed));
        Assert.Empty(verdict.Flags);
        // A typed CCCD or a name that differs still needs a person, however good the scores.
        Assert.Equal(KycStatus.Pending, Webcam(FaceSamples.Webcam(Actions, 0.6, 0.95), "manual-entry").Status);
    }

    [Theory]
    [InlineData(0.6, 0.1, FaceRules.SpoofSuspected)]
    [InlineData(0.1, 0.95, FaceRules.FaceMismatch)]
    public void ClearFailuresAreRefused(double match, double live, string reason)
    {
        var verdict = Webcam(FaceSamples.Webcam(Actions, match, live));
        Assert.Equal((KycStatus.Rejected, reason), (verdict.Status, verdict.ReasonCode));
    }

    [Theory]
    [InlineData(0.3, 0.95, "match-low")]
    [InlineData(0.6, 0.5, "live-low")]
    public void InBetweenScoresWaitForTheAdmin(double match, double live, string flag)
    {
        var verdict = Webcam(FaceSamples.Webcam(Actions, match, live));
        Assert.Equal(KycStatus.Pending, verdict.Status);
        Assert.Equal([flag], verdict.Flags);
    }

    [Fact]
    public void EachChallengeMustShowInItsFrame()
    {
        var readings = FaceSamples.Webcam(Actions, 0.6, 0.95);
        // Frames: [card, front, blink, left, right, front]. Turning the wrong way is not a left turn.
        readings[3] = new FaceReading(1, 0.2);
        var verdict = Webcam(readings);
        Assert.Equal((KycStatus.Rejected, FaceRules.LivenessFailed, (bool?)false), (verdict.Status, verdict.ReasonCode, verdict.LivenessPassed));
        Assert.Contains("frame-3:left-not-seen", verdict.Report);

        readings = FaceSamples.Webcam(Actions, 0.6, 0.95);
        readings[2] = readings[2] with { Eye = 0.3 };
        Assert.Contains("frame-2:blink-not-seen", Webcam(readings).Report);

        readings = FaceSamples.Webcam(Actions, 0.6, 0.95);
        readings[5] = readings[5] with { Faces = 2 };
        Assert.Contains("frame-5:several-faces", Webcam(readings).Report);

        readings = FaceSamples.Webcam(Actions, 0.6, 0.95);
        readings[1] = readings[1] with { Yaw = 0.75 };
        Assert.Contains("frame-1:not-frontal", Webcam(readings).Report);
    }

    [Fact]
    public void ADifferentPersonMidwayIsRefused()
    {
        var readings = FaceSamples.Webcam(Actions, 0.6, 0.95);
        readings[5] = readings[5] with { Embedding = FaceSamples.Unit(5) };
        var verdict = Webcam(readings);
        Assert.Equal((KycStatus.Rejected, FaceRules.FaceChanged), (verdict.Status, verdict.ReasonCode));
    }

    [Fact]
    public void NoFaceOnTheCardWaitsForTheAdmin()
    {
        var readings = FaceSamples.Webcam(Actions, 0.6, 0.95);
        var verdict = FaceRules.Webcam(new FaceReading(0), readings[1..], Actions, [], T);
        Assert.Equal(KycStatus.Pending, verdict.Status);
        Assert.Null(verdict.Match);
        Assert.Contains("card-face-missing", verdict.Flags);
    }

    [Fact]
    public void ASelfieIsNeverDecided()
    {
        var card = FaceSamples.Card();
        var high = FaceRules.Upload(card, new FaceReading(1, 0.5, 0.35, 0.99, card.Embedding), T);
        Assert.Equal((KycStatus.Pending, (bool?)null), (high.Status, high.LivenessPassed));
        var low = FaceRules.Upload(card, new FaceReading(1, 0.5, 0.35, 0.01, FaceSamples.Unit(3)), T);
        Assert.Equal(KycStatus.Pending, low.Status);
        Assert.Equal(["live-low", "match-low"], low.Flags);
    }
}

public sealed class FaceCalibrationTests
{
    private static readonly FaceThresholds Defaults = new();

    [Fact]
    public void ImpostorsNeverReachApprovalAndGenuineScoresNeverFallIntoRefusal()
    {
        var suggestion = FaceCalibration.Suggest([0.48, 0.55, 0.62], [0.02, 0.18, 0.31], [0.92, 0.97], [0.05, 0.22], Defaults);
        var t = suggestion.Thresholds;
        Assert.Equal(0.41, t.MatchPassAt, 3);
        Assert.Equal(0.36, t.MatchRejectBelow, 3);
        Assert.Equal(FaceCalibration.MinLivePass, t.LivePassAt);
        Assert.Equal(0.45, t.LiveRejectBelow, 3);
        Assert.Null(t.Problem());
        Assert.Equal((3, 0.48, 0.62), (suggestion.Genuine.Count, suggestion.Genuine.Min!.Value, suggestion.Genuine.Max!.Value));
    }

    [Fact]
    public void OverlappingGroupsAreReportedAndLeftToTheAdmin()
    {
        var suggestion = FaceCalibration.Suggest([0.25, 0.6], [0.3], [], [], Defaults);
        var t = suggestion.Thresholds;
        Assert.Equal(0.4, t.MatchPassAt, 3);
        Assert.Equal(0.2, t.MatchRejectBelow, 3);
        Assert.Contains(suggestion.Notes, note => note.Contains("chưa tách được"));
        Assert.Contains(suggestion.Notes, note => note.StartsWith("1/2 ảnh cùng người"));
        // No live photos at all: the live thresholds stay as they are.
        Assert.Equal((Defaults.LivePassAt, Defaults.LiveRejectBelow), (t.LivePassAt, t.LiveRejectBelow));
    }

    [Fact]
    public void ASuggestionIsAlwaysAValidSet()
    {
        foreach (var (good, bad) in new (double[], double[])[] { ([0.01], [0.95]), ([], [0.99]), ([0.9], []), ([-0.2], [-0.3]) })
            Assert.Null(FaceCalibration.Suggest(good, bad, good.Select(Math.Abs).ToArray(), bad.Select(Math.Abs).ToArray(), Defaults).Thresholds.Problem());
    }
}
