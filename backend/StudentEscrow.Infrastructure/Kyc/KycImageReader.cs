using SkiaSharp;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Kyc;
using ZXing;
using ZXing.Common;

namespace StudentEscrow.Infrastructure.Kyc;

public sealed record ImageQuality(int Width, int Height, double Brightness, double Sharpness, double EdgeDensity);

// A photo checked, turned upright and re-encoded without metadata (phone photos carry GPS), ready to encrypt.
public sealed record KycImage(byte[] Jpeg, ImageQuality Quality, bool EdgesCut, string? QrText);

public sealed class KycImageReader(KycSettings settings)
{
    private const int MaxPixels = 50_000_000, MetricSide = 1200, StoredSide = 2000;
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    public async Task<KycImage> ReadAsync(Stream source, string label, bool card, CancellationToken ct) =>
        Read(await BufferAsync(source, label, ct), label, card);

    // A webcam frame (option A). Size and light are checked on the frames where the user looks straight at the camera,
    // which 12c compares with the card; blur only flags, since webcams are soft and turning the head smears a frame.
    public async Task<(KycImage Image, bool Blurry)> ReadFrameAsync(Stream source, string label, bool frontal, CancellationToken ct)
    {
        var bytes = await BufferAsync(source, label, ct);
        using var image = Decode(bytes) ?? throw new ApplicationError("IMAGE_UNREADABLE", $"Không đọc được {label}.", 400);
        if (Math.Max(image.Width, image.Height) < settings.MinFrameLongSide)
            throw new ApplicationError("FRAME_TOO_SMALL", $"Webcam cho ảnh quá nhỏ: cần cạnh dài ít nhất {settings.MinFrameLongSide} px.", 400);
        var quality = Measure(image);
        if (frontal && quality.Brightness < settings.MinBrightness)
            throw new ApplicationError("FRAME_TOO_DARK", "Hình từ webcam quá tối. Bật thêm đèn rồi thử lại, hoặc tải ảnh chân dung lên.", 400);
        if (frontal && quality.Brightness > settings.MaxBrightness)
            throw new ApplicationError("FRAME_TOO_BRIGHT", "Hình từ webcam bị chói. Tránh ngồi ngược sáng rồi thử lại.", 400);
        using var stored = Fit(image, StoredSide);
        return (new KycImage(Jpeg(stored ?? image), quality, false, null), quality.Sharpness < settings.MinFrameSharpness);
    }

    private async Task<byte[]> BufferAsync(Stream source, string label, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int count;
        while ((count = await source.ReadAsync(chunk, ct)) != 0)
        {
            if (buffer.Length + count > settings.MaxImageBytes)
                throw new ApplicationError("IMAGE_TOO_LARGE", $"Ảnh {label} vượt quá {settings.MaxImageBytes / 1024 / 1024} MB.", 400);
            buffer.Write(chunk, 0, count);
        }
        if (buffer.Length == 0) throw new ApplicationError("IMAGE_REQUIRED", $"Thiếu ảnh {label}.", 400);
        return buffer.ToArray();
    }

    public KycImage Read(byte[] bytes, string label, bool card)
    {
        using var image = Decode(bytes) ?? throw new ApplicationError("IMAGE_UNREADABLE", $"Không đọc được ảnh {label}. Dùng ảnh JPG, PNG hoặc WebP.", 400);
        if (Math.Max(image.Width, image.Height) < settings.MinLongSide)
            throw new ApplicationError("IMAGE_TOO_SMALL", $"Ảnh {label} quá nhỏ: cần cạnh dài ít nhất {settings.MinLongSide} px.", 400);
        var quality = Measure(image);
        if (quality.Brightness < settings.MinBrightness)
            throw new ApplicationError("IMAGE_TOO_DARK", $"Ảnh {label} quá tối. Chụp lại ở nơi đủ sáng.", 400);
        if (quality.Brightness > settings.MaxBrightness)
            throw new ApplicationError("IMAGE_TOO_BRIGHT", $"Ảnh {label} bị chói. Tránh đèn chiếu thẳng vào thẻ.", 400);
        if (quality.Sharpness < settings.MinSharpness)
            throw new ApplicationError("IMAGE_BLURRY", $"Ảnh {label} bị mờ. Giữ máy chắc tay và chụp lại.", 400);
        var qr = card ? ReadQr(image) : null;
        using var stored = Fit(image, StoredSide);
        return new KycImage(Jpeg(stored ?? image), quality, card && quality.EdgeDensity > settings.MaxEdgeDensity, qr);
    }

    public static byte[] Jpeg(SKBitmap bitmap, int quality = 90)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
    }

    // Decodes and applies the EXIF orientation, so a portrait phone photo is upright. Null when it is not an image.
    public static SKBitmap? Decode(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height > MaxPixels) return null;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var raw = new SKBitmap(info);
        var result = codec.GetPixels(info, raw.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) { raw.Dispose(); return null; }
        if (codec.EncodedOrigin == SKEncodedOrigin.TopLeft) return raw;
        using (raw) return Orient(raw, codec.EncodedOrigin);
    }

    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int w = source.Width, h = source.Height;
        var output = new SKBitmap(new SKImageInfo(swap ? h : w, swap ? w : h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(output);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Scale(-1, 1); canvas.Translate(-w, 0); break;
            case SKEncodedOrigin.BottomRight: canvas.RotateDegrees(180); canvas.Translate(-w, -h); break;
            case SKEncodedOrigin.BottomLeft: canvas.Scale(1, -1); canvas.Translate(0, -h); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(h, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(h, w); canvas.RotateDegrees(90); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, w); canvas.RotateDegrees(270); break;
        }
        using var picture = SKImage.FromBitmap(source);
        canvas.DrawImage(picture, 0, 0, Smooth);
        return output;
    }

    // Scaled copy with the longest side at most `side`; null when already small enough.
    public static SKBitmap? Fit(SKBitmap source, int side)
    {
        var longest = Math.Max(source.Width, source.Height);
        if (longest <= side) return null;
        var scale = (double)side / longest;
        return source.Resize(new SKImageInfo(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)),
            SKColorType.Rgba8888, SKAlphaType.Premul), Smooth);
    }

    // Mean brightness, variance of the Laplacian (low = blurry) and the share of strong edges in the border bands
    // (high = the card runs off the photo, so a corner is missing). Measured at a fixed size so thresholds do not depend on the camera.
    public static ImageQuality Measure(SKBitmap source)
    {
        using var scaled = Fit(source, MetricSide);
        var small = scaled ?? source;
        int width = small.Width, height = small.Height;
        var gray = Gray(small);

        double sum = 0;
        foreach (var value in gray) sum += value;
        double mean = sum / gray.Length, lapSum = 0, lapSquares = 0;
        long lapCount = 0;
        for (var y = 1; y < height - 1; y++)
            for (var x = 1; x < width - 1; x++)
            {
                var i = y * width + x;
                double lap = gray[i - 1] + gray[i + 1] + gray[i - width] + gray[i + width] - 4 * gray[i];
                lapSum += lap; lapSquares += lap * lap; lapCount++;
            }
        var lapMean = lapCount == 0 ? 0 : lapSum / lapCount;
        var sharpness = lapCount == 0 ? 0 : lapSquares / lapCount - lapMean * lapMean;

        int bandX = Math.Max(2, width / 50), bandY = Math.Max(2, height / 50);
        double worst = 0;
        foreach (var (x0, y0, x1, y1) in new[] { (1, 1, width - 1, 1 + bandY), (1, height - 1 - bandY, width - 1, height - 1),
                     (1, 1, 1 + bandX, height - 1), (width - 1 - bandX, 1, width - 1, height - 1) })
        {
            long strong = 0, total = 0;
            for (var y = Math.Max(1, y0); y < Math.Min(height - 1, y1); y++)
                for (var x = Math.Max(1, x0); x < Math.Min(width - 1, x1); x++)
                {
                    var i = y * width + x;
                    var gx = gray[i + 1] - gray[i - 1];
                    var gy = gray[i + width] - gray[i - width];
                    if (gx * gx + gy * gy > 60 * 60) strong++;
                    total++;
                }
            if (total > 0) worst = Math.Max(worst, (double)strong / total);
        }
        return new ImageQuality(source.Width, source.Height, mean, sharpness, worst);
    }

    public static float[] Gray(SKBitmap bitmap)
    {
        var pixels = bitmap.Pixels;
        var gray = new float[pixels.Length];
        for (var i = 0; i < pixels.Length; i++) gray[i] = 0.299f * pixels[i].Red + 0.587f * pixels[i].Green + 0.114f * pixels[i].Blue;
        return gray;
    }

    private const int QrSearchSide = 1000, QrCell = 12, QrCandidates = 4;
    private const float QrCropSide = 1000f;

    // Where a QR may be: on a copy 1000 px long, 12 px cells crowded with sharp dark/light changes (a QR is half dark,
    // half light, with a module edge every few pixels), joined into clusters. Text lines join into long thin clusters and
    // plain areas never qualify, so only roughly square, well-filled clusters are kept, largest first. Rectangles are in
    // the coordinates of `image`.
    public static IReadOnlyList<SKRect> QrAreas(SKBitmap image)
    {
        var scale = Math.Min(1.0, (double)QrSearchSide / Math.Max(image.Width, image.Height));
        using var resized = scale < 1 ? image.Resize(new SKImageInfo(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)),
            SKColorType.Rgba8888, SKAlphaType.Premul), Smooth) : null;
        var small = resized ?? image;
        int width = small.Width, columns = width / QrCell, rows = small.Height / QrCell;
        if (columns < 3 || rows < 3) return [];
        var gray = Gray(small);
        var busy = new bool[columns, rows];
        const double CellArea = QrCell * QrCell;
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                int dark = 0, light = 0, jumps = 0;
                for (var y = row * QrCell; y < (row + 1) * QrCell; y++)
                    for (var x = column * QrCell; x < (column + 1) * QrCell; x++)
                    {
                        var value = gray[y * width + x];
                        if (value < 80) dark++; else if (value > 140) light++;
                        if (x > column * QrCell && Math.Abs(value - gray[y * width + x - 1]) > 60) jumps++;
                        if (y > row * QrCell && Math.Abs(value - gray[(y - 1) * width + x]) > 60) jumps++;
                    }
                busy[column, row] = dark / CellArea is > 0.2 and < 0.8 && light / CellArea > 0.15 && jumps / CellArea > 0.12;
            }

        var seen = new bool[columns, rows];
        var clusters = new List<(SKRect Area, int Cells)>();
        var pending = new Stack<(int Column, int Row)>();
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                if (!busy[column, row] || seen[column, row]) continue;
                int left = column, right = column, top = row, bottom = row, cells = 0;
                seen[column, row] = true;
                pending.Push((column, row));
                while (pending.Count > 0)
                {
                    var (x, y) = pending.Pop();
                    cells++;
                    left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= columns || ny >= rows || !busy[nx, ny] || seen[nx, ny]) continue;
                            seen[nx, ny] = true;
                            pending.Push((nx, ny));
                        }
                }
                int spanX = right - left + 1, spanY = bottom - top + 1;
                if (spanX < 3 || spanY < 3 || spanX > 3 * spanY || spanY > 3 * spanX || cells < 0.4 * spanX * spanY) continue;
                var back = 1 / scale;
                clusters.Add((new SKRect((float)(left * QrCell * back), (float)(top * QrCell * back),
                    (float)((right + 1) * QrCell * back), (float)((bottom + 1) * QrCell * back)), cells));
            }
        return clusters.OrderByDescending(cluster => cluster.Cells).Take(QrCandidates).Select(cluster => cluster.Area).ToList();
    }

    // The CCCD QR is small (about 2 cm) in a corner of a large photo: try the whole image, then the places that look like a
    // QR cut out and enlarged, then a smaller copy and each upscaled quarter.
    public static string? ReadQr(SKBitmap image)
    {
        var reader = new ZXing.SkiaSharp.BarcodeReader
        {
            AutoRotate = true,
            Options = new DecodingOptions { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true, CharacterSet = "UTF-8" }
        };
        foreach (var attempt in Attempts(image))
        {
            try
            {
                var text = reader.Decode(attempt.Bitmap)?.Text;
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
            finally { if (attempt.Owned) attempt.Bitmap.Dispose(); }
        }
        return null;
    }

    private static IEnumerable<(SKBitmap Bitmap, bool Owned)> Attempts(SKBitmap image)
    {
        yield return (image, false);
        using var whole = SKImage.FromBitmap(image);
        // On a real phone photo the QR is a few hundred pixels of a 12 MP image, soft and over the card's printed pattern:
        // ZXing misses it in the whole image but reads it once it is cut out and enlarged, so find where it is first.
        foreach (var area in QrAreas(image))
        {
            var margin = Math.Max(area.Width, area.Height) * 0.25f;
            var source = new SKRect(Math.Max(0, area.Left - margin), Math.Max(0, area.Top - margin),
                Math.Min(image.Width, area.Right + margin), Math.Min(image.Height, area.Bottom + margin));
            var scale = QrCropSide / Math.Max(source.Width, source.Height);
            var crop = new SKBitmap(new SKImageInfo(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(crop))
                canvas.DrawImage(whole, source, new SKRect(0, 0, crop.Width, crop.Height), Smooth);
            yield return (crop, true);
        }
        if (Fit(image, 1600) is { } smaller) yield return (smaller, true);
        int halfW = image.Width / 2, halfH = image.Height / 2;
        foreach (var (x, y) in new[] { (halfW, 0), (0, 0), (halfW, halfH), (0, halfH) })
        {
            var crop = new SKBitmap(new SKImageInfo(halfW, halfH, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(crop))
                canvas.DrawImage(whole, new SKRect(x, y, x + halfW, y + halfH), new SKRect(0, 0, halfW, halfH), Smooth);
            if (Math.Max(halfW, halfH) >= 1200) { yield return (crop, true); continue; }
            var scale = 1200.0 / Math.Max(halfW, halfH);
            using (crop)
            {
                var larger = crop.Resize(new SKImageInfo((int)(halfW * scale), (int)(halfH * scale), SKColorType.Rgba8888, SKAlphaType.Premul), Smooth);
                yield return (larger, true);
            }
        }
    }
}
