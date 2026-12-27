using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Textract.App.Native;
using Textract.Core.Imaging;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace Textract.App.Capture;

public sealed class CapturedFrame : IDisposable
{
    public CapturedFrame(BgraImage image, BitmapSource displayBitmap, MonitorBounds monitor, bool likelyBlackOrDrm)
    {
        Image = image;
        DisplayBitmap = displayBitmap;
        Monitor = monitor;
        LikelyBlackOrDrm = likelyBlackOrDrm;
    }

    public BgraImage Image { get; private set; }
    public BitmapSource DisplayBitmap { get; private set; }
    public MonitorBounds Monitor { get; }
    public bool LikelyBlackOrDrm { get; }

    public void Dispose()
    {
        // Release ephemeral frame buffer immediately so no screen pixels linger in memory.
        Array.Clear(Image.Pixels, 0, Image.Pixels.Length);
        Image = BgraImage.Create(0, 0);
        DisplayBitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
    }
}

public static class ScreenCaptureService
{
    private const int SRCCOPY = 0x00CC0020;
    private const int CAPTUREBLT = 0x40000000;

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(
        IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight,
        IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

    /// <summary>
    /// Captures the monitor currently containing the mouse cursor strictly into RAM (never writes to disk
    /// and never touches the clipboard image buffer).
    /// </summary>
    public static CapturedFrame CaptureActiveMonitor()
    {
        var monitor = Win32Interop.GetMonitorAtCursor();
        int width = monitor.Width;
        int height = monitor.Height;

        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            IntPtr destDc = graphics.GetHdc();
            IntPtr srcDc = GetDC(IntPtr.Zero);
            bool blitted = false;
            try
            {
                if (srcDc != IntPtr.Zero)
                {
                    blitted = BitBlt(destDc, 0, 0, width, height, srcDc, monitor.Left, monitor.Top, SRCCOPY | CAPTUREBLT);
                }
            }
            finally
            {
                if (srcDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, srcDc);
                graphics.ReleaseHdc(destDc);
            }

            if (!blitted)
            {
                // Clean fallback (single valid enum value — CopyPixelOperation is not [Flags]).
                graphics.CopyFromScreen(monitor.Left, monitor.Top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
            }
        }

        var rect = new Rectangle(0, 0, width, height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = width * 4;
            var pixels = new byte[stride * height];
            if (data.Stride == stride)
            {
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * stride, stride);
                }
            }

            var bgra = new BgraImage(pixels, width, height, stride);
            var display = BitmapSource.Create(
                width,
                height,
                monitor.DpiX,
                monitor.DpiY,
                PixelFormats.Bgra32,
                null,
                pixels,
                stride);
            display.Freeze();

            bool likelyDrm = ImagePreprocessor.IsLikelyBlackOrUniform(bgra);
            return new CapturedFrame(bgra, display, monitor, likelyDrm);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    public static BitmapSource CreateFrozenBitmapSource(BgraImage image)
    {
        if (image.Width <= 0 || image.Height <= 0)
            return BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);

        var bmp = BitmapSource.Create(
            image.Width,
            image.Height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            image.Pixels,
            image.Stride);
        bmp.Freeze();
        return bmp;
    }
}
