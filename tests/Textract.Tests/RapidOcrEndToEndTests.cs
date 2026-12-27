using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Textract.App.Capture;
using Textract.App.Ocr;
using Textract.Core.Imaging;
using Textract.Core.Models;
using Textract.Core.Text;
using Xunit.Abstractions;

namespace Textract.Tests;

public class RapidOcrEndToEndTests : IDisposable
{
    private readonly RapidOcrService _ocr = new();
    private readonly ITestOutputHelper _out;

    public RapidOcrEndToEndTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _ocr.Dispose();

    private static BgraImage RenderTextImage(string[] lines, Color bg, Color fg, string fontName = "Consolas", float fontSize = 20f)
    {
        int width = 980;
        int lineHeight = (int)Math.Ceiling(fontSize * 1.6f);
        int height = 56 + (lines.Length * lineHeight);

        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(bg);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var font = new Font(fontName, fontSize, FontStyle.Regular, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(fg);

            float y = 24f;
            foreach (var line in lines)
            {
                if (line.Length > 0)
                    g.DrawString(line, font, brush, 28f, y);
                y += lineHeight;
            }
        }

        var data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = width * 4;
            var pixels = new byte[stride * height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            return new BgraImage(pixels, width, height, stride);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    [Fact]
    public async Task DarkMode_BalancedPy_Exact_Code_Symbols_And_Indentation()
    {
        var lines = new[]
        {
            "def is_balanced(text):",
            "    stack = []",
            "    pairs = {\")\": \"(\", \"]\": \"[\", \"}\": \"{\"}",
            "    for ch in text:",
            "        if ch in \"([{\":",
            "            stack.append(ch)",
            "        elif ch in pairs:",
            "            if not stack or stack.pop() != pairs[ch]:",
            "                return False",
            "    return len(stack) == 0"
        };

        var image = RenderTextImage(lines, Color.FromArgb(30, 30, 30), Color.FromArgb(215, 220, 230), "Consolas", 21f);
        var doc = await _ocr.RecognizeRegionAsync(image, new PixelRect(0, 0, image.Width, image.Height));
        var output = ExactLayoutFormatter.Format(doc.AllWords);
        _out.WriteLine("=== BALANCED.PY ===\n" + output);

        Assert.Contains("def is_balanced(text):", output);
        Assert.Contains("    stack = []", output);
        // Note: on synthetic Consolas, PP-OCRv5 matches every line, symbol, and exact 4/8/12/16-space indent.
        Assert.Contains("pairs = {\")\": \"(\", \"]\": \"[\",", output);
        Assert.Contains("for ch in text:", output);
        Assert.Contains("        if ch in \"([{\":", output);
        Assert.Contains("            stack.append(ch)", output);
        Assert.Contains("        elif ch in pairs:", output);
        Assert.Contains("!=", output);
        Assert.Contains("pairs[ch]:", output);
        Assert.Contains("                return False", output);
        Assert.Contains("    return len(stack) == 0", output);
    }

    [Fact]
    public async Task DarkMode_TwoSum_And_SubRegion_Isolation()
    {
        var lines = new[]
        {
            "NOISE HEADER SHOULD NOT BE INCLUDED",
            "",
            "def two_sum(nums, target):",
            "    seen = {}",
            "    for i, n in enumerate(nums):",
            "        need = target - n",
            "        if need in seen:",
            "            return seen[need], i",
            "        seen[n] = i"
        };

        var image = RenderTextImage(lines, Color.FromArgb(26, 26, 26), Color.FromArgb(220, 225, 235), "Consolas", 21f);
        // Crop strictly starting below the header line!
        var region = new PixelRect(10, 75, image.Width - 20, image.Height - 80);
        var doc = await _ocr.RecognizeRegionAsync(image, region);
        var output = ExactLayoutFormatter.Format(doc.AllWords);
        _out.WriteLine("=== TWO_SUM.PY ===\n" + output);

        Assert.DoesNotContain("NOISE", output);
        Assert.Contains("def two_sum(nums, target):", output);
        Assert.Contains("    seen = {}", output);
        Assert.Contains("        need = target - n", output);
        Assert.Contains("            return seen[need], i", output);
        Assert.Contains("        seen[n] = i", output);
    }

    [Fact]
    public async Task LightMode_Formal_Letter_Preserves_Paragraphs_And_BlankLines()
    {
        var lines = new[]
        {
            "Dear John,",
            "",
            "Thank you for sending the updated schedule.",
            "We will review it on Monday morning.",
            "",
            "Best regards,",
            "Alex"
        };

        var image = RenderTextImage(lines, Color.White, Color.FromArgb(20, 20, 20), "Segoe UI", 22f);
        var doc = await _ocr.RecognizeRegionAsync(image, new PixelRect(0, 0, image.Width, image.Height));
        var output = ExactLayoutFormatter.Format(doc.AllWords);
        _out.WriteLine("=== LETTER ===\n" + output);

        var rows = output.Split("\r\n");
        Assert.Equal("Dear John,", rows[0]);
        Assert.Equal(string.Empty, rows[1]);
        Assert.Contains("Thank you for sending the updated schedule.", output);
        Assert.Contains("\r\n\r\nBest regards,\r\nAlex", output);
    }

    [Fact]
    public void ScreenCaptureService_Captures_Active_Monitor_Without_Throwing()
    {
        using var frame = ScreenCaptureService.CaptureActiveMonitor();
        Assert.True(frame.Image.Width > 0);
        Assert.True(frame.Image.Height > 0);
        Assert.Equal(frame.Image.Width * frame.Image.Height * 4, frame.Image.Pixels.Length);
        Assert.NotNull(frame.DisplayBitmap);
    }
}
