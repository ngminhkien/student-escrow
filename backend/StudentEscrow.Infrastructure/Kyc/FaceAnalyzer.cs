using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;
using StudentEscrow.Application.Kyc;

namespace StudentEscrow.Infrastructure.Kyc;

[Flags]
public enum FaceNeeds { None = 0, Eyes = 1, Live = 2, Embedding = 4 }

public interface IFaceAnalyzer
{
    // False when a model file is missing: eKYC then sends every attempt to an Admin, as before 12c.
    bool Ready { get; }
    FaceReading Read(byte[] image, FaceNeeds needs);
}

// Plan 12.5, 12c: the face models, run on the CPU with ONNX Runtime. Files come from scripts/fetch-kyc-models.ps1
// into .runtime/models (ignored by git); InsightFace models are for non-commercial research only.
//  - SCRFD 10G (det_10g): finds faces and five points (eyes, nose, mouth corners).
//  - ArcFace R50 (w600k_r50): 512-number face description, compared by cosine.
//  - 2d106det: 106 points, used here for the eye opening in the blink frame.
//  - MiniFASNet V2 and V1SE (Silent-Face-Anti-Spoofing, Apache-2.0): real face or photo/screen, averaged.
// Pre-processing follows the reference Python (insightface, uniface) so the scores mean what they mean there.
public sealed class FaceAnalyzer : IFaceAnalyzer, IDisposable
{
    public const string Detector = "det_10g.onnx", Recognizer = "w600k_r50.onnx", Landmarks = "2d106det.onnx",
        SpoofV2 = "MiniFASNetV2.onnx", SpoofV1SE = "MiniFASNetV1SE.onnx";
    public static readonly string[] Files = [Detector, Recognizer, Landmarks, SpoofV2, SpoofV1SE];

    private const int DetSize = 640, LandmarkSize = 192, ArcSize = 112;
    private const float DetThreshold = 0.5f, NmsThreshold = 0.4f;
    // A second face counts only when it is a real presence next to the first, not a poster far behind.
    private const float SecondFaceShare = 0.4f;
    private static readonly int[] Strides = [8, 16, 32];
    private static readonly (float X, float Y)[] ArcTemplate =
        [(38.2946f, 51.6963f), (73.5318f, 51.5014f), (56.0252f, 71.7366f), (41.5493f, 92.3655f), (70.7299f, 92.2041f)];
    // 2d106det eye contours.
    private static readonly int[] EyeA = [33, 35, 36, 37, 39, 40, 41, 42], EyeB = [87, 89, 90, 91, 93, 94, 95, 96];

    private readonly string directory;
    private readonly Lazy<InferenceSession> detector, recognizer, landmarks, spoofV2, spoofV1SE;

    public FaceAnalyzer(string directory)
    {
        this.directory = Path.GetFullPath(directory);
        detector = Load(Detector);
        recognizer = Load(Recognizer);
        landmarks = Load(Landmarks);
        spoofV2 = Load(SpoofV2);
        spoofV1SE = Load(SpoofV1SE);
    }

    public bool Ready => Files.All(file => File.Exists(Path.Combine(directory, file)));

    public FaceReading Read(byte[] image, FaceNeeds needs)
    {
        using var bitmap = KycImageReader.Decode(image) ?? throw new InvalidDataException("Not an image.");
        var pixels = Pixels.From(bitmap);
        var faces = Detect(pixels);
        if (faces.Count == 0) return new FaceReading(0);
        var face = faces[0];
        var count = faces.Count(other => other.Height >= face.Height * SecondFaceShare);
        var (eyeLeft, eyeRight) = face.Points[0].X <= face.Points[1].X ? (face.Points[0], face.Points[1]) : (face.Points[1], face.Points[0]);
        var span = eyeRight.X - eyeLeft.X;
        double? yaw = span > 1 ? Math.Clamp((face.Points[2].X - eyeLeft.X) / span, 0, 1) : null;
        return new FaceReading(count, yaw,
            needs.HasFlag(FaceNeeds.Eyes) ? EyeOpening(pixels, face) : null,
            needs.HasFlag(FaceNeeds.Live) ? (Spoof(spoofV2.Value, pixels, face, 2.7f) + Spoof(spoofV1SE.Value, pixels, face, 4.0f)) / 2 : null,
            needs.HasFlag(FaceNeeds.Embedding) ? Embed(pixels, face) : null);
    }

    public void Dispose()
    {
        foreach (var session in new[] { detector, recognizer, landmarks, spoofV2, spoofV1SE })
            if (session.IsValueCreated) session.Value.Dispose();
    }

    private Lazy<InferenceSession> Load(string file) => new(() =>
    {
        // BASIC measured twice as fast as ALL on the demo laptop (i5-1235U): ALL adds layout changes that do not pay off here.
        // Each session has its own thread pool, and by default its threads spin after a run, stealing the CPU from the
        // next model in the chain (measured: ArcFace 0.3 s alone, 1.5 s after the detector). So no spinning.
        var options = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_BASIC };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        return new InferenceSession(Path.Combine(directory, file), options);
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private sealed record Face(float X1, float Y1, float X2, float Y2, float Score, (float X, float Y)[] Points)
    {
        public float Width => X2 - X1;
        public float Height => Y2 - Y1;
    }

    // Largest face first.
    private List<Face> Detect(Pixels image)
    {
        var scale = Math.Min((float)DetSize / image.Width, (float)DetSize / image.Height);
        // Letterbox to the top-left corner: the rest stays black, like insightface's det_img.
        var input = Warp(image, DetSize, DetSize, 1 / scale, 0, 0, 1 / scale, 0, 0, true, 127.5f, 128f, scale);
        var session = detector.Value;
        using var results = session.Run([NamedOnnxValue.CreateFromTensor(session.InputMetadata.Keys.First(), input)]);
        var outputs = results.Select(result => result.AsTensor<float>().ToArray()).ToArray();
        var found = new List<Face>();
        for (var level = 0; level < Strides.Length; level++)
        {
            var stride = Strides[level];
            var (scores, boxes, points) = (outputs[level], outputs[level + Strides.Length], outputs[level + 2 * Strides.Length]);
            var columns = (int)Math.Ceiling((double)DetSize / stride);
            for (var k = 0; k < scores.Length; k++)
            {
                if (scores[k] < DetThreshold) continue;
                var cell = k / 2;
                float cx = cell % columns * stride, cy = cell / columns * stride;
                var kps = new (float X, float Y)[5];
                for (var p = 0; p < 5; p++)
                    kps[p] = ((cx + points[k * 10 + 2 * p] * stride) / scale, (cy + points[k * 10 + 2 * p + 1] * stride) / scale);
                found.Add(new Face((cx - boxes[k * 4] * stride) / scale, (cy - boxes[k * 4 + 1] * stride) / scale,
                    (cx + boxes[k * 4 + 2] * stride) / scale, (cy + boxes[k * 4 + 3] * stride) / scale, scores[k], kps));
            }
        }
        var kept = new List<Face>();
        foreach (var face in found.OrderByDescending(face => face.Score))
            if (kept.All(other => Overlap(face, other) <= NmsThreshold)) kept.Add(face);
        return kept.OrderByDescending(face => face.Width * face.Height).ToList();
    }

    private static float Overlap(Face a, Face b)
    {
        var w = Math.Max(0, Math.Min(a.X2, b.X2) - Math.Max(a.X1, b.X1));
        var h = Math.Max(0, Math.Min(a.Y2, b.Y2) - Math.Max(a.Y1, b.Y1));
        var inter = w * h;
        return inter / (a.Width * a.Height + b.Width * b.Height - inter);
    }

    // Least-squares similarity (rotation, uniform scale, shift) from the five points to ArcFace's template, then the
    // aligned 112x112 crop. Equivalent to insightface's norm_crop.
    private float[] Embed(Pixels image, Face face)
    {
        float msx = 0, msy = 0, mdx = 0, mdy = 0;
        for (var i = 0; i < 5; i++) { msx += face.Points[i].X; msy += face.Points[i].Y; mdx += ArcTemplate[i].X; mdy += ArcTemplate[i].Y; }
        msx /= 5; msy /= 5; mdx /= 5; mdy /= 5;
        double num1 = 0, num2 = 0, den = 0;
        for (var i = 0; i < 5; i++)
        {
            double sx = face.Points[i].X - msx, sy = face.Points[i].Y - msy, dx = ArcTemplate[i].X - mdx, dy = ArcTemplate[i].Y - mdy;
            num1 += sx * dx + sy * dy;
            num2 += sx * dy - sy * dx;
            den += sx * sx + sy * sy;
        }
        // dst = [a -b; b a] * src + t, so src = [a b; -b a] / (a² + b²) * (dst - t).
        double a = num1 / den, b = num2 / den, norm = a * a + b * b;
        double tx = mdx - (a * msx - b * msy), ty = mdy - (b * msx + a * msy);
        double ia = a / norm, ib = b / norm;
        var input = Warp(image, ArcSize, ArcSize, ia, ib, -ib, ia, -(ia * tx + ib * ty), -(-ib * tx + ia * ty), true, 127.5f, 127.5f);
        var session = recognizer.Value;
        using var results = session.Run([NamedOnnxValue.CreateFromTensor(session.InputMetadata.Keys.First(), input)]);
        var vector = results.First().AsTensor<float>().ToArray();
        var length = Math.Sqrt(vector.Sum(v => (double)v * v));
        return length == 0 ? vector : vector.Select(v => (float)(v / length)).ToArray();
    }

    // Eye opening (height / width of each eye contour, averaged), from 106 points in a crop 1.5x the face box.
    private double EyeOpening(Pixels image, Face face)
    {
        float cx = (face.X1 + face.X2) / 2, cy = (face.Y1 + face.Y2) / 2;
        var scale = LandmarkSize / (Math.Max(face.Width, face.Height) * 1.5f);
        float half = LandmarkSize / 2f, inv = 1 / scale;
        var input = Warp(image, LandmarkSize, LandmarkSize, inv, 0, 0, inv, cx - half * inv, cy - half * inv, true, 0f, 1f);
        var session = landmarks.Value;
        using var results = session.Run([NamedOnnxValue.CreateFromTensor(session.InputMetadata.Keys.First(), input)]);
        var raw = results.First().AsTensor<float>().ToArray();
        (float X, float Y) Point(int i) => (cx + ((raw[2 * i] + 1) * half - half) * inv, cy + ((raw[2 * i + 1] + 1) * half - half) * inv);
        double Opening(int[] indexes)
        {
            var points = indexes.Select(Point).ToArray();
            var width = points.Max(p => p.X) - points.Min(p => p.X);
            return width <= 0 ? 0 : (points.Max(p => p.Y) - points.Min(p => p.Y)) / width;
        }
        return (Opening(EyeA) + Opening(EyeB)) / 2;
    }

    // Probability that the face is real: a crop `scale` times the face box (shrunk to fit the image), resized to the
    // model's input, BGR 0..255 without normalisation, softmax over (spoof, real, spoof); class 1 is real.
    private static double Spoof(InferenceSession session, Pixels image, Face face, float wanted)
    {
        var meta = session.InputMetadata.First();
        int height = meta.Value.Dimensions[2], width = meta.Value.Dimensions[3];
        int bx = (int)face.X1, by = (int)face.Y1, bw = (int)(face.X2 - face.X1), bh = (int)(face.Y2 - face.Y1);
        if (bw <= 0 || bh <= 0) return 0;
        var scale = Math.Min(Math.Min((image.Height - 1f) / bh, (image.Width - 1f) / bw), wanted);
        float cx = bx + bw / 2f, cy = by + bh / 2f, nw = bw * scale, nh = bh * scale;
        var x1 = Math.Max(0, (int)(cx - nw / 2));
        var y1 = Math.Max(0, (int)(cy - nh / 2));
        var x2 = Math.Min(image.Width - 1, (int)(cx + nw / 2));
        var y2 = Math.Min(image.Height - 1, (int)(cy + nh / 2));
        float sx = (x2 - x1 + 1f) / width, sy = (y2 - y1 + 1f) / height;
        var input = Warp(image, width, height, sx, 0, 0, sy, x1 + 0.5f * sx - 0.5f, y1 + 0.5f * sy - 0.5f, false, 0f, 1f, centred: false);
        using var results = session.Run([NamedOnnxValue.CreateFromTensor(meta.Key, input)]);
        var logits = results.First().AsTensor<float>().ToArray();
        var max = logits.Max();
        var exp = logits.Select(v => Math.Exp(v - max)).ToArray();
        return exp[1] / exp.Sum();
    }

    // Output pixel (u, v) samples the source at (a·u + b·v + tx, c·u + d·v + ty), bilinear, black outside the image,
    // then (value - mean) / std as an NCHW tensor in RGB or BGR. `centred` uses pixel centres like cv2.resize/warpAffine
    // for a pure scale; affine crops pass their own offset. `limit` stops the letterbox at the resized image's edge.
    private static DenseTensor<float> Warp(Pixels image, int width, int height, double a, double b, double c, double d,
        double tx, double ty, bool rgb, float mean, float std, float? limit = null, bool centred = true)
    {
        var tensor = new DenseTensor<float>([1, 3, height, width]);
        var buffer = tensor.Buffer.Span;
        var plane = width * height;
        int maxU = limit is { } s ? (int)Math.Round(image.Width * s) : width, maxV = limit is { } t ? (int)Math.Round(image.Height * t) : height;
        var pure = b == 0 && c == 0 && limit is not null;
        for (var v = 0; v < height; v++)
            for (var u = 0; u < width; u++)
            {
                float r = 0, g = 0, bl = 0;
                if (u < maxU && v < maxV)
                {
                    double x, y;
                    if (pure && centred) { x = (u + 0.5) * a - 0.5; y = (v + 0.5) * d - 0.5; }
                    else { x = a * u + b * v + tx; y = c * u + d * v + ty; }
                    image.Sample(x, y, out r, out g, out bl);
                }
                var i = v * width + u;
                buffer[i] = ((rgb ? r : bl) - mean) / std;
                buffer[plane + i] = (g - mean) / std;
                buffer[2 * plane + i] = ((rgb ? bl : r) - mean) / std;
            }
        return tensor;
    }

    private sealed class Pixels
    {
        private readonly byte[] rgba;
        public int Width { get; }
        public int Height { get; }

        private Pixels(byte[] rgba, int width, int height) { this.rgba = rgba; Width = width; Height = height; }

        public static Pixels From(SKBitmap bitmap)
        {
            using var converted = bitmap.ColorType == SKColorType.Rgba8888 ? null : bitmap.Copy(SKColorType.Rgba8888);
            var source = converted ?? bitmap;
            return new Pixels(source.GetPixelSpan().ToArray(), source.Width, source.Height);
        }

        public void Sample(double x, double y, out float r, out float g, out float b)
        {
            r = g = b = 0;
            if (x <= -1 || y <= -1 || x >= Width || y >= Height) return;
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            float fx = (float)(x - x0), fy = (float)(y - y0);
            for (var j = 0; j < 2; j++)
                for (var i = 0; i < 2; i++)
                {
                    int px = x0 + i, py = y0 + j;
                    if (px < 0 || py < 0 || px >= Width || py >= Height) continue;
                    var weight = (i == 0 ? 1 - fx : fx) * (j == 0 ? 1 - fy : fy);
                    var o = (py * Width + px) * 4;
                    r += rgba[o] * weight;
                    g += rgba[o + 1] * weight;
                    b += rgba[o + 2] * weight;
                }
        }
    }
}
