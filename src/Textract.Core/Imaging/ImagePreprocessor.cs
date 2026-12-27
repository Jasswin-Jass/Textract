using Textract.Core.Models;

namespace Textract.Core.Imaging;

public sealed record BgraImage(byte[] Pixels, int Width, int Height, int Stride)
{
    public static BgraImage Create(int width, int height)
    {
        int stride = width * 4;
        return new BgraImage(new byte[stride * height], width, height, stride);
    }

    public BgraImage Crop(PixelRect rect, int padding = 0)
    {
        int left = Math.Clamp((int)Math.Floor(rect.Left) - padding, 0, Width);
        int top = Math.Clamp((int)Math.Floor(rect.Top) - padding, 0, Height);
        int right = Math.Clamp((int)Math.Ceiling(rect.Right) + padding, 0, Width);
        int bottom = Math.Clamp((int)Math.Ceiling(rect.Bottom) + padding, 0, Height);
        int w = Math.Max(1, right - left);
        int h = Math.Max(1, bottom - top);

        if (left >= Width || top >= Height)
            return Create(1, 1);

        var dst = Create(w, h);
        int copyBytes = w * 4;
        for (int y = 0; y < h; y++)
        {
            Buffer.BlockCopy(Pixels, ((top + y) * Stride) + (left * 4), dst.Pixels, y * dst.Stride, copyBytes);
        }
        return dst;
    }
}

public static class ImagePreprocessor
{
    /// <summary>
    /// Detects whether an image is nearly uniform/solid black (common on DRM-protected video surfaces).
    /// </summary>
    public static bool IsLikelyBlackOrUniform(BgraImage image, double maxStdDev = 2.0)
    {
        if (image.Width == 0 || image.Height == 0) return true;

        int stepX = Math.Max(1, image.Width / 48);
        int stepY = Math.Max(1, image.Height / 48);
        double sum = 0, sumSq = 0;
        int count = 0;

        for (int y = 0; y < image.Height; y += stepY)
        {
            int rowOffset = y * image.Stride;
            for (int x = 0; x < image.Width; x += stepX)
            {
                int idx = rowOffset + (x * 4);
                double lum = (0.114 * image.Pixels[idx]) + (0.587 * image.Pixels[idx + 1]) + (0.299 * image.Pixels[idx + 2]);
                sum += lum;
                sumSq += lum * lum;
                count++;
            }
        }

        if (count == 0) return true;
        double mean = sum / count;
        double variance = Math.Max(0, (sumSq / count) - (mean * mean));
        return Math.Sqrt(variance) <= maxStdDev;
    }

    /// <summary>
    /// Prepares a code-region crop for high-accuracy OCR:
    /// 1. Estimates background RGB color (handles dark-mode and light-mode themes equally well).
    /// 2. Converts pixels via max per-channel color distance from background so dim syntax-highlighted
    ///    tokens (dark red, dim blue, slate gray comments) become razor-sharp dark text on white!
    /// 3. Upscales 2x-3x (respecting Windows OCR MaxImageDimension) with gentle sharpening.
    /// </summary>
    public static (BgraImage Processed, double ScaleFactor) PrepareForCodeOcr(
        BgraImage source,
        int maxDimension = 4096,
        double targetScale = 2.5,
        bool sharpen = true)
    {
        if (source.Width == 0 || source.Height == 0)
            return (source, 1.0);

        double maxAllowedScale = Math.Min(
            (double)maxDimension / Math.Max(1, source.Width),
            (double)maxDimension / Math.Max(1, source.Height));
        double scale = Math.Clamp(Math.Min(targetScale, maxAllowedScale), 1.0, 3.0);

        // Estimate background color via coarse RGB quantile histogram (most frequent/median border+interior color).
        var (bgB, bgG, bgR) = EstimateBackgroundColor(source);

        // Build polarity-normalized grayscale (dark ink on crisp white background) using max-channel distance.
        var contrastImg = BgraImage.Create(source.Width, source.Height);
        var distances = new int[256];
        int pixelCount = source.Width * source.Height;

        var rawDist = new byte[pixelCount];
        int pIdx = 0;
        for (int y = 0; y < source.Height; y++)
        {
            int row = y * source.Stride;
            for (int x = 0; x < source.Width; x++)
            {
                int i = row + (x * 4);
                int db = Math.Abs(source.Pixels[i] - bgB);
                int dg = Math.Abs(source.Pixels[i + 1] - bgG);
                int dr = Math.Abs(source.Pixels[i + 2] - bgR);

                // Perceptual + max-channel hybrid keeps saturated blue/red syntax tokens equally sharp.
                int maxCh = Math.Max(dr, Math.Max(dg, db));
                int lumDiff = (int)Math.Round(Math.Abs(
                    ((0.299 * source.Pixels[i + 2]) + (0.587 * source.Pixels[i + 1]) + (0.114 * source.Pixels[i])) -
                    ((0.299 * bgR) + (0.587 * bgG) + (0.114 * bgB))));
                int d = Math.Clamp(Math.Max(maxCh, lumDiff), 0, 255);
                rawDist[pIdx++] = (byte)d;
                distances[d]++;
            }
        }

        // Auto stretch contrast smoothly (black point at 98.5th percentile distance, white floor at subtle noise gate).
        int noiseFloor = FindPercentile(distances, pixelCount, 0.55);
        noiseFloor = Math.Clamp(Math.Min(noiseFloor, 18), 4, 24);
        int inkPeak = FindPercentile(distances, pixelCount, 0.985);
        inkPeak = Math.Max(inkPeak, noiseFloor + 40);
        double invRange = 255.0 / (inkPeak - noiseFloor);

        pIdx = 0;
        for (int y = 0; y < source.Height; y++)
        {
            int row = y * contrastImg.Stride;
            for (int x = 0; x < source.Width; x++)
            {
                int d = rawDist[pIdx++];
                double norm = (d - noiseFloor) * invRange;
                byte gray = (byte)Math.Clamp((int)Math.Round(255.0 - Math.Clamp(norm * 255.0, 0, 255)), 0, 255);

                int di = row + (x * 4);
                contrastImg.Pixels[di] = gray;
                contrastImg.Pixels[di + 1] = gray;
                contrastImg.Pixels[di + 2] = gray;
                contrastImg.Pixels[di + 3] = 255;
            }
        }

        // Upscale with smooth bilinear interpolation so curved/thin symbols (e.g. ; : , _ { }) resolve crisply.
        var upscaled = scale > 1.01
            ? UpscaleBilinear(contrastImg, (int)Math.Round(source.Width * scale), (int)Math.Round(source.Height * scale))
            : contrastImg;

        // Add thin white quiet margin so edge glyphs (first col / last col / top line) are never clipped by OCR.
        int pad = Math.Max(8, (int)Math.Round(12 * scale));
        var padded = AddWhiteBorder(upscaled, pad);

        var finalImg = sharpen ? ApplyGentleUnsharpMask(padded, amount: 0.45) : padded;
        // Adjust scale info by returning pad offset separately via overload? Keep cleaner: call Pad-free or expose method!
        return (finalImg, scale);
    }

    /// <summary>
    /// Prepares a code crop with exact padding information so OCR bounding boxes map cleanly back to original pixels.
    /// </summary>
    public static (BgraImage Processed, double ScaleFactor, int PadPixels) PrepareForCodeOcrWithPadding(
        BgraImage source,
        int maxDimension = 4096,
        double targetScale = 2.5,
        bool sharpen = true)
    {
        if (source.Width == 0 || source.Height == 0)
            return (source, 1.0, 0);

        int padBase = 10;
        double maxAllowedScale = Math.Min(
            (double)(maxDimension - (padBase * 2)) / Math.Max(1, source.Width),
            (double)(maxDimension - (padBase * 2)) / Math.Max(1, source.Height));
        double scale = Math.Clamp(Math.Min(targetScale, maxAllowedScale), 1.0, 3.0);

        var (bgB, bgG, bgR) = EstimateBackgroundColor(source);
        var contrastImg = BgraImage.Create(source.Width, source.Height);
        var distances = new int[256];
        int pixelCount = source.Width * source.Height;
        var rawDist = new byte[pixelCount];

        int pIdx = 0;
        for (int y = 0; y < source.Height; y++)
        {
            int row = y * source.Stride;
            for (int x = 0; x < source.Width; x++)
            {
                int i = row + (x * 4);
                int db = Math.Abs(source.Pixels[i] - bgB);
                int dg = Math.Abs(source.Pixels[i + 1] - bgG);
                int dr = Math.Abs(source.Pixels[i + 2] - bgR);
                int maxCh = Math.Max(dr, Math.Max(dg, db));
                int lumDiff = (int)Math.Round(Math.Abs(
                    ((0.299 * source.Pixels[i + 2]) + (0.587 * source.Pixels[i + 1]) + (0.114 * source.Pixels[i])) -
                    ((0.299 * bgR) + (0.587 * bgG) + (0.114 * bgB))));
                int d = Math.Clamp(Math.Max(maxCh, lumDiff), 0, 255);
                rawDist[pIdx++] = (byte)d;
                distances[d]++;
            }
        }

        int noiseFloor = Math.Clamp(Math.Min(FindPercentile(distances, pixelCount, 0.55), 18), 4, 24);
        int inkPeak = Math.Max(FindPercentile(distances, pixelCount, 0.985), noiseFloor + 40);
        double invRange = 255.0 / (inkPeak - noiseFloor);

        pIdx = 0;
        for (int y = 0; y < source.Height; y++)
        {
            int row = y * contrastImg.Stride;
            for (int x = 0; x < source.Width; x++)
            {
                int d = rawDist[pIdx++];
                double norm = (d - noiseFloor) * invRange;
                byte gray = (byte)Math.Clamp((int)Math.Round(255.0 - Math.Clamp(norm * 255.0, 0, 255)), 0, 255);
                int di = row + (x * 4);
                contrastImg.Pixels[di] = gray;
                contrastImg.Pixels[di + 1] = gray;
                contrastImg.Pixels[di + 2] = gray;
                contrastImg.Pixels[di + 3] = 255;
            }
        }

        int dstW = Math.Clamp((int)Math.Round(source.Width * scale), 1, maxDimension - (padBase * 2));
        int dstH = Math.Clamp((int)Math.Round(source.Height * scale), 1, maxDimension - (padBase * 2));
        var upscaled = scale > 1.01 ? UpscaleBilinear(contrastImg, dstW, dstH) : contrastImg;
        var padded = AddWhiteBorder(upscaled, padBase);
        var finalImg = sharpen ? ApplyGentleUnsharpMask(padded, amount: 0.45) : padded;
        return (finalImg, (double)dstW / source.Width, padBase);
    }

    public static (byte B, byte G, byte R) EstimateBackgroundColor(BgraImage image)
    {
        // Quantize RGB into 16-value bins to find the dominant background color robustly.
        var counts = new Dictionary<int, (int Count, long SumB, long SumG, long SumR)>();
        int stepX = Math.Max(1, image.Width / 64);
        int stepY = Math.Max(1, image.Height / 64);

        for (int y = 0; y < image.Height; y += stepY)
        {
            int row = y * image.Stride;
            for (int x = 0; x < image.Width; x += stepX)
            {
                int i = row + (x * 4);
                byte b = image.Pixels[i];
                byte g = image.Pixels[i + 1];
                byte r = image.Pixels[i + 2];
                int key = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
                if (counts.TryGetValue(key, out var acc))
                    counts[key] = (acc.Count + 1, acc.SumB + b, acc.SumG + g, acc.SumR + r);
                else
                    counts[key] = (1, b, g, r);
            }
        }

        if (counts.Count == 0) return (255, 255, 255);
        var best = counts.Values.OrderByDescending(v => v.Count).First();
        return ((byte)(best.SumB / best.Count), (byte)(best.SumG / best.Count), (byte)(best.SumR / best.Count));
    }

    public static BgraImage UpscaleBilinear(BgraImage src, int dstW, int dstH)
    {
        var dst = BgraImage.Create(dstW, dstH);
        double xRatio = src.Width > 1 ? (double)(src.Width - 1) / Math.Max(1, dstW - 1) : 0;
        double yRatio = src.Height > 1 ? (double)(src.Height - 1) / Math.Max(1, dstH - 1) : 0;

        for (int y = 0; y < dstH; y++)
        {
            double sy = y * yRatio;
            int y0 = (int)sy;
            int y1 = Math.Min(y0 + 1, src.Height - 1);
            double fy = sy - y0;
            int row0 = y0 * src.Stride;
            int row1 = y1 * src.Stride;
            int dRow = y * dst.Stride;

            for (int x = 0; x < dstW; x++)
            {
                double sx = x * xRatio;
                int x0 = (int)sx;
                int x1 = Math.Min(x0 + 1, src.Width - 1);
                double fx = sx - x0;

                int i00 = row0 + (x0 * 4);
                int i10 = row0 + (x1 * 4);
                int i01 = row1 + (x0 * 4);
                int i11 = row1 + (x1 * 4);
                int di = dRow + (x * 4);

                for (int c = 0; c < 3; c++)
                {
                    double top = src.Pixels[i00 + c] + ((src.Pixels[i10 + c] - src.Pixels[i00 + c]) * fx);
                    double bot = src.Pixels[i01 + c] + ((src.Pixels[i11 + c] - src.Pixels[i01 + c]) * fx);
                    dst.Pixels[di + c] = (byte)Math.Clamp((int)Math.Round(top + ((bot - top) * fy)), 0, 255);
                }
                dst.Pixels[di + 3] = 255;
            }
        }
        return dst;
    }

    public static BgraImage AddWhiteBorder(BgraImage src, int pad)
    {
        if (pad <= 0) return src;
        var dst = BgraImage.Create(src.Width + (pad * 2), src.Height + (pad * 2));
        Array.Fill(dst.Pixels, (byte)255);

        int copyBytes = src.Width * 4;
        for (int y = 0; y < src.Height; y++)
        {
            Buffer.BlockCopy(src.Pixels, y * src.Stride, dst.Pixels, ((y + pad) * dst.Stride) + (pad * 4), copyBytes);
        }
        return dst;
    }

    public static BgraImage ApplyGentleUnsharpMask(BgraImage src, double amount = 0.45)
    {
        var dst = BgraImage.Create(src.Width, src.Height);
        Buffer.BlockCopy(src.Pixels, 0, dst.Pixels, 0, src.Pixels.Length);

        for (int y = 1; y < src.Height - 1; y++)
        {
            int row = y * src.Stride;
            int rowUp = (y - 1) * src.Stride;
            int rowDn = (y + 1) * src.Stride;

            for (int x = 1; x < src.Width - 1; x++)
            {
                int i = row + (x * 4);
                byte c = src.Pixels[i];
                double blur = (
                    src.Pixels[rowUp + ((x - 1) * 4)] + src.Pixels[rowUp + (x * 4)] + src.Pixels[rowUp + ((x + 1) * 4)] +
                    src.Pixels[row + ((x - 1) * 4)] + (c * 2.0) + src.Pixels[row + ((x + 1) * 4)] +
                    src.Pixels[rowDn + ((x - 1) * 4)] + src.Pixels[rowDn + (x * 4)] + src.Pixels[rowDn + ((x + 1) * 4)]) / 10.0;

                byte sharp = (byte)Math.Clamp((int)Math.Round(c + ((c - blur) * amount)), 0, 255);
                dst.Pixels[i] = sharp;
                dst.Pixels[i + 1] = sharp;
                dst.Pixels[i + 2] = sharp;
                dst.Pixels[i + 3] = 255;
            }
        }
        return dst;
    }

    private static int FindPercentile(int[] histogram, int total, double p)
    {
        int target = (int)Math.Round(total * p);
        int acc = 0;
        for (int i = 0; i < histogram.Length; i++)
        {
            acc += histogram[i];
            if (acc >= target) return i;
        }
        return histogram.Length - 1;
    }
}
