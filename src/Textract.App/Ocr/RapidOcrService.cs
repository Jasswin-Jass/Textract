using System.Diagnostics;
using System.IO;
using RapidOcrNet;
using SkiaSharp;
using Textract.Core.Imaging;
using Textract.Core.Models;
using Textract.Core.Text;

namespace Textract.App.Ocr;

/// <summary>
/// Bundled offline PP-OCRv5 ONNX engine (via RapidOcrNet).
/// Requires zero external downloads, zero Windows OCR language packs, and reads code symbols,
/// brackets, braces, operators, dark-mode syntax themes, and normal prose/letters cleanly.
/// </summary>
public sealed class RapidOcrService : IDisposable
{
    private readonly object _initLock = new();
    private RapidOcr? _engine;
    private bool _disposed;

    private static readonly RapidOcrOptions ScreenOptions = RapidOcrOptions.Default with
    {
        DoAngle = false,          // Screen text is horizontal — faster and prevents 180° flips on short symbols.
        ReturnWordBox = true,     // Tight CTC-aligned word bounding boxes for native drag selection.
        TextScore = 0.30f,        // Keep short tokens like ':', '=', '0', 'i', '{}' intact.
        BoxScoreThresh = 0.35f,   // Catch thin punctuation boxes ('=', '{}', '[]') on code lines.
        BoxThresh = 0.22f,
        UnClipRatio = 1.9f,       // Slight expansion ensures edge quotes/braces aren't clipped off.
        Padding = 40,
        ImgResize = 1600          // High clarity for wide code windows and small video fonts.
    };

    /// <summary>
    /// Warms up ONNX models in the background so the user's first capture feels snappy.
    /// </summary>
    public void WarmUpAsync()
    {
        _ = Task.Run(() =>
        {
            try
            {
                EnsureInitialized();
            }
            catch (Exception ex)
            {
                Services.Logger.Error("Failed to warm up PP-OCRv5 engine.", ex);
            }
        });
    }

    public async Task<OcrDocument> RecognizeRegionAsync(
        BgraImage fullImage,
        PixelRect regionBounds,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var clamped = regionBounds.ClampTo(fullImage.Width, fullImage.Height);
        if (clamped.Width < 4 || clamped.Height < 4)
            return new OcrDocument(fullImage.Width, fullImage.Height, "PP-OCRv5", [], sw.Elapsed);

        // Small quiet margin around the selected area helps edge characters ('d', '}', '"') read cleanly.
        const int pad = 8;
        int cropLeft = Math.Max(0, (int)Math.Floor(clamped.Left) - pad);
        int cropTop = Math.Max(0, (int)Math.Floor(clamped.Top) - pad);
        var crop = fullImage.Crop(clamped, pad);

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var engine = EnsureInitialized();

            var normalizedCrop = InvertIfDarkBackground(crop);
            using var skBitmap = CreateSkBitmap(normalizedCrop);
            var ocrResult = engine.Detect(skBitmap, ScreenOptions);

            var words = new List<OcrWord>();
            foreach (var block in ocrResult.TextBlocks)
            {
                if (string.IsNullOrWhiteSpace(block.Text)) continue;

                double avgScore = block.CharScores is { Length: > 0 } ? block.CharScores.Average() : 1.0;

                if (block.WordResults is { Length: > 0 })
                {
                    foreach (var wr in block.WordResults)
                    {
                        var text = wr.Text?.Trim();
                        if (string.IsNullOrEmpty(text)) continue;

                        var rect = ToImageRect(wr.BoxPoints, cropLeft, cropTop);
                        // Keep word boxes strictly inside the user's chosen rectangle (tiny tolerance for edge glyph rounding).
                        if (!clamped.Inflate(4, 4).Intersects(rect)) continue;

                        words.Add(new OcrWord(0, text, rect, 0, 0, wr.Score));
                    }
                }
                else
                {
                    var rect = ToImageRect(block.BoxPoints, cropLeft, cropTop);
                    if (!clamped.Inflate(4, 4).Intersects(rect)) continue;

                    words.Add(new OcrWord(0, block.Text.Trim(), rect, 0, 0, avgScore));
                }
            }

            var lines = ExactLayoutFormatter.GroupIntoLines(words);
            sw.Stop();
            return new OcrDocument(fullImage.Width, fullImage.Height, "PP-OCRv5", lines, sw.Elapsed);
        }, cancellationToken).ConfigureAwait(false);
    }

    private RapidOcr EnsureInitialized()
    {
        if (_engine is not null) return _engine;
        lock (_initLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_engine is not null) return _engine;

            var modelDir = Path.Combine(AppContext.BaseDirectory, "models", "v5");
            var det = Path.Combine(modelDir, "ch_PP-OCRv5_mobile_det.onnx");
            var cls = Path.Combine(modelDir, "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx");
            var rec = Path.Combine(modelDir, "latin_PP-OCRv5_rec_mobile_infer.onnx");
            var keys = Path.Combine(modelDir, "ppocrv5_latin_dict.txt");

            var engine = new RapidOcr();
            engine.InitModels(det, cls, rec, keys);
            _engine = engine;
            return engine;
        }
    }

    /// <summary>
    /// PP-OCRv5 is primarily trained on dark text over light backgrounds. For dark-mode editors/videos
    /// (median luminance &lt; 105), smooth RGB inversion (255 - channel) preserves anti-aliasing 100%
    /// while boosting recognition of thin brackets, quotes, and '=' / '-' operators.
    /// </summary>
    private static BgraImage InvertIfDarkBackground(BgraImage src)
    {
        int stepX = Math.Max(1, src.Width / 40);
        int stepY = Math.Max(1, src.Height / 40);
        long sum = 0;
        int count = 0;
        for (int y = 0; y < src.Height; y += stepY)
        {
            int row = y * src.Stride;
            for (int x = 0; x < src.Width; x += stepX)
            {
                int i = row + (x * 4);
                sum += (long)((0.114 * src.Pixels[i]) + (0.587 * src.Pixels[i + 1]) + (0.299 * src.Pixels[i + 2]));
                count++;
            }
        }

        if (count == 0 || (sum / count) >= 105)
            return src;

        var dst = BgraImage.Create(src.Width, src.Height);
        for (int i = 0; i < src.Pixels.Length; i += 4)
        {
            dst.Pixels[i] = (byte)(255 - src.Pixels[i]);
            dst.Pixels[i + 1] = (byte)(255 - src.Pixels[i + 1]);
            dst.Pixels[i + 2] = (byte)(255 - src.Pixels[i + 2]);
            dst.Pixels[i + 3] = 255;
        }
        return dst;
    }

    private static SKBitmap CreateSkBitmap(BgraImage image)
    {
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bmp = new SKBitmap(info);
        var dstPtr = bmp.GetPixels();
        System.Runtime.InteropServices.Marshal.Copy(image.Pixels, 0, dstPtr, image.Pixels.Length);
        return bmp;
    }

    private static PixelRect ToImageRect(SKPointI[]? points, int offsetX, int offsetY)
    {
        if (points is null || points.Length == 0) return default;
        int minX = points.Min(p => p.X);
        int maxX = points.Max(p => p.X);
        int minY = points.Min(p => p.Y);
        int maxY = points.Max(p => p.Y);
        return new PixelRect(offsetX + minX, offsetY + minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
    }

    public void Dispose()
    {
        lock (_initLock)
        {
            if (_disposed) return;
            _disposed = true;
            _engine?.Dispose();
            _engine = null;
        }
    }
}
