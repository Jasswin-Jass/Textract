using Textract.Core.Imaging;
using Textract.Core.Models;
using Textract.Core.Text;
using Textract.Core.Utilities;

namespace Textract.Tests;

public class CoreUtilitiesTests
{
    [Fact]
    public void ImagePreprocessor_Detects_Black_DRM_Frame()
    {
        var black = BgraImage.Create(64, 64);
        Assert.True(ImagePreprocessor.IsLikelyBlackOrUniform(black));

        var nonBlack = BgraImage.Create(64, 64);
        for (int y = 10; y < 30; y++)
            for (int x = 10; x < 30; x++)
            {
                int i = (y * nonBlack.Stride) + (x * 4);
                nonBlack.Pixels[i] = 220;
                nonBlack.Pixels[i + 1] = 220;
                nonBlack.Pixels[i + 2] = 220;
            }
        Assert.False(ImagePreprocessor.IsLikelyBlackOrUniform(nonBlack));
    }

    [Fact]
    public void SettingsStore_RoundTrips_Cleanly()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"textract-test-{Guid.NewGuid():N}", "settings.json");
        try
        {
            var store = new SettingsStore(tmp);
            store.Save(new AppSettings
            {
                CaptureModifiers = HotkeyModifiers.Ctrl | HotkeyModifiers.Shift,
                CaptureKey = "X",
                AutoCopyAfterAreaSelect = true,
                ShowToastOnCopy = false,
                PauseMediaDuringCapture = true
            });

            var loaded = store.Load();
            Assert.Equal("Ctrl + Shift + X", loaded.CaptureHotkeyDisplay);
            Assert.True(loaded.AutoCopyAfterAreaSelect);
            Assert.False(loaded.ShowToastOnCopy);
            Assert.True(loaded.PauseMediaDuringCapture);
        }
        finally
        {
            var dir = Path.GetDirectoryName(tmp);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void HotkeyFormatter_Orders_Modifiers_And_Detects_Conflicts()
    {
        Assert.True(HotkeyFormatter.TryGetKnownConflict(HotkeyModifiers.Win | HotkeyModifiers.Shift, "T", out _));
        Assert.True(HotkeyFormatter.TryGetKnownConflict(HotkeyModifiers.Win | HotkeyModifiers.Shift, "S", out _));
        Assert.False(HotkeyFormatter.TryGetKnownConflict(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, "Space", out _));
        Assert.True(HotkeyFormatter.IsValidCombo(HotkeyModifiers.None, "F9"));
        Assert.False(HotkeyFormatter.IsValidCombo(HotkeyModifiers.None, "A"));
    }

    [Fact]
    public void SmartChipDetector_Finds_Url_And_Email()
    {
        var doc = new OcrDocument(600, 100, "PP-OCRv5", [
            new OcrLine(0, "Visit https://example.com or dev@test.org", new PixelRect(0, 0, 400, 20), [
                new OcrWord(0, "Visit", new PixelRect(0, 0, 40, 20), 0, 0),
                new OcrWord(1, "https://example.com", new PixelRect(50, 0, 150, 20), 0, 1),
                new OcrWord(2, "or", new PixelRect(210, 0, 20, 20), 0, 2),
                new OcrWord(3, "dev@test.org", new PixelRect(240, 0, 100, 20), 0, 3)
            ])
        ], TimeSpan.Zero);

        var chips = LayoutAnalyzer.DetectSmartChips(doc);
        Assert.Contains(chips, c => c.Kind == "URL" && c.Value == "https://example.com");
        Assert.Contains(chips, c => c.Kind == "Email" && c.Value == "dev@test.org");
    }
}
