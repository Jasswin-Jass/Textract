using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Textract.App.Assets;

/// <summary>
/// Loads the bundled high-resolution Textract icon (with a subtle emerald recording dot when actively capturing),
/// falling back gracefully to a procedural vector icon if resources are unavailable.
/// </summary>
public static class IconFactory
{
    private static readonly Uri PngPackUri = new("pack://application:,,,/Textract;component/Assets/textract.png", UriKind.Absolute);

    public static Icon CreateTrayIcon(bool active = false)
    {
        try
        {
            var streamInfo = System.Windows.Application.GetResourceStream(PngPackUri);
            if (streamInfo is not null)
            {
                using var stream = streamInfo.Stream;
                using var source = new Bitmap(stream);
                using var resized = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(resized))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(System.Drawing.Color.Transparent);
                    g.DrawImage(source, 0, 0, 32, 32);

                    if (active)
                    {
                        using var ring = new SolidBrush(System.Drawing.Color.FromArgb(255, 15, 18, 28));
                        using var dot = new SolidBrush(System.Drawing.Color.FromArgb(255, 16, 185, 129));
                        g.FillEllipse(ring, 19, 19, 12, 12);
                        g.FillEllipse(dot, 21, 21, 8, 8);
                    }
                }

                var hIcon = resized.GetHicon();
                using var tmp = Icon.FromHandle(hIcon);
                var clone = (Icon)tmp.Clone();
                DestroyIcon(hIcon);
                return clone;
            }
        }
        catch
        {
            // Fall back to procedural icon below.
        }

        using var bmp = RenderFallbackBitmap(32, active);
        var fallbackHandle = bmp.GetHicon();
        using var fallbackTmp = Icon.FromHandle(fallbackHandle);
        var fallbackClone = (Icon)fallbackTmp.Clone();
        DestroyIcon(fallbackHandle);
        return fallbackClone;
    }

    public static ImageSource CreateWindowIcon()
    {
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.UriSource = PngPackUri;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            using var bmp = RenderFallbackBitmap(64, active: false);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            ms.Position = 0;

            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
    }

    private static Bitmap RenderFallbackBitmap(int size, bool active)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(System.Drawing.Color.Transparent);

        float pad = size * 0.06f;
        float w = size - (pad * 2);
        float radius = size * 0.24f;

        using var bgPath = RoundedRect(new RectangleF(pad, pad, w, w), radius);
        var c1 = active ? System.Drawing.Color.FromArgb(255, 16, 185, 129) : System.Drawing.Color.FromArgb(255, 56, 189, 248);
        var c2 = active ? System.Drawing.Color.FromArgb(255, 6, 95, 70) : System.Drawing.Color.FromArgb(255, 79, 70, 229);
        using (var bgBrush = new System.Drawing.Drawing2D.LinearGradientBrush(new PointF(0, 0), new PointF(size, size), c1, c2))
        {
            g.FillPath(bgBrush, bgPath);
        }

        float stroke = Math.Max(1.6f, size * 0.08f);
        using var pen = new System.Drawing.Pen(System.Drawing.Color.White, stroke)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLine(pen, size * 0.30f, size * 0.33f, size * 0.70f, size * 0.33f);
        g.DrawLine(pen, size * 0.50f, size * 0.33f, size * 0.50f, size * 0.69f);
        return bmp;
    }

    private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
