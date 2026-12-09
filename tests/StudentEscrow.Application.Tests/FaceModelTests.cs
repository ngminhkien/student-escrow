using SkiaSharp;
using StudentEscrow.Application.Kyc;
using StudentEscrow.Infrastructure.Kyc;
using Xunit;

namespace StudentEscrow.Application.Tests;

// Runs the real ONNX models (plan 12.5, 12c). Needs scripts/fetch-kyc-models.ps1 to have filled .runtime/models; without
// the files the tests return early, like the SQL tests without their connection string. The photo checks also need
// STUDENT_ESCROW_FACE_SAMPLES: a folder holding the sample photos of github.com/yakhyo/uniface (assets/source), named
// as below. No photo of a person is kept in this repo.
public sealed class FaceModelTests
{
    private static readonly string Models = Path.Combine(FindRepo(), ".runtime", "models");
    private static readonly string? Samples = Environment.GetEnvironmentVariable("STUDENT_ESCROW_FACE_SAMPLES");
    private static readonly Lazy<FaceAnalyzer> Shared = new(() => new FaceAnalyzer(Models));
    private const FaceNeeds All = FaceNeeds.Eyes | FaceNeeds.Live | FaceNeeds.Embedding;

    private static bool HaveModels => Shared.Value.Ready;
    private static bool HaveSamples => HaveModels && Samples is not null && File.Exists(Path.Combine(Samples, "pose_left.jpg"));

    private static FaceReading Read(string name) => Shared.Value.Read(File.ReadAllBytes(Path.Combine(Samples!, name + ".jpg")), All);

    [Fact]
    public void AnImageWithoutAFaceHasNoFace()
    {
        if (!HaveModels) return;
        using var bitmap = new SKBitmap(800, 600);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(new SKColor(120, 130, 140));
        var reading = Shared.Value.Read(KycImageReader.Jpeg(bitmap), All);
        Assert.Equal(0, reading.Faces);
        Assert.Null(reading.Embedding);
    }

    [Fact]
    public void TheSamePersonMatchesAndOthersDoNot()
    {
        if (!HaveSamples) return;
        var t = new FaceThresholds();
        var reference = Read("verify_now_2010").Embedding!;
        Assert.True(FaceRules.Cosine(reference, Read("verify_now_2014").Embedding!) >= t.MatchPassAt);
        Assert.True(FaceRules.Cosine(reference, Read("verify_now_2024").Embedding!) >= t.MatchPassAt);
        Assert.True(FaceRules.Cosine(Read("verify_einstein_1921").Embedding!, Read("verify_einstein_1947").Embedding!) >= t.MatchPassAt);
        Assert.True(FaceRules.Cosine(reference, Read("verify_curie").Embedding!) < t.MatchRejectBelow);
        Assert.True(FaceRules.Cosine(reference, Read("verify_einstein_1921").Embedding!) < t.MatchRejectBelow);
    }

    [Fact]
    public void PrintedAndScreenFacesScoreLowAndALiveOneHigh()
    {
        if (!HaveSamples) return;
        var t = new FaceThresholds();
        Assert.True(Read("spoof_live").Live >= t.LivePassAt);
        Assert.True(Read("spoof_print").Live < t.LiveRejectBelow);
        Assert.True(Read("spoof_screen").Live < t.LiveRejectBelow);
    }

    [Fact]
    public void TurnsAndClosedEyesAreSeen()
    {
        if (!HaveSamples) return;
        var t = new FaceThresholds();
        // pose_left: the man has turned to his own left, so his nose points to the right of the image.
        Assert.True(Read("pose_left").Yaw >= 0.5 + t.TurnAt);
        Assert.True(Read("pose_right").Yaw <= 0.5 - t.TurnAt);
        Assert.True(Math.Abs(Read("verify_now_2014").Yaw!.Value - 0.5) <= t.FrontalWithin);
        var open = Read("verify_now_2014").Eye!.Value;
        Assert.True(Read("state_closed").Eye <= open * t.BlinkRatio);
        Assert.True(Read("state_glasses").Eye > open * t.BlinkRatio);
    }

    [Fact]
    public void SeveralPeopleAreCounted()
    {
        if (!HaveSamples) return;
        Assert.True(Read("detect_group").Faces > 1);
        Assert.Equal(1, Read("pose_center").Faces);
    }

    private static string FindRepo()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "StudentEscrow.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? AppContext.BaseDirectory;
    }
}
