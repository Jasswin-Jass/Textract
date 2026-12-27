using System.Diagnostics;
using System.Text.RegularExpressions;
using Textract.App.Capture;
using Textract.App.Native;
using Textract.App.Ocr;
using Textract.App.Views;
using Textract.Core.Models;

namespace Textract.App.Services;

public sealed partial class CaptureController
{
    private readonly RapidOcrService _ocr;
    private readonly Func<AppSettings> _getSettings;
    private readonly TrayIconService? _trayIcon;
    private bool _isCapturing;

    public CaptureController(RapidOcrService ocr, Func<AppSettings> getSettings, TrayIconService? trayIcon)
    {
        _ocr = ocr;
        _getSettings = getSettings;
        _trayIcon = trayIcon;
    }

    public async Task StartCaptureAsync()
    {
        if (_isCapturing) return;
        _isCapturing = true;
        _trayIcon?.SetCapturing(true);

        var settings = _getSettings();
        bool pausedMedia = false;

        try
        {
            if (settings.PauseMediaDuringCapture)
            {
                Win32Interop.SendMediaPlayPause();
                pausedMedia = true;
                await Task.Delay(50);
            }

            using var frame = ScreenCaptureService.CaptureActiveMonitor();
            var overlay = new OverlayWindow(frame, _ocr, settings);
            overlay.ShowDialog();

            if (overlay.Result.Copied && !string.IsNullOrEmpty(overlay.Result.Text))
            {
                bool ok = ClipboardService.TrySetText(overlay.Result.Text);
                if (!ok)
                {
                    ShowToast("Could not copy", "Clipboard is currently locked by another app.");
                }
                else if (settings.ShowToastOnCopy)
                {
                    var actions = new List<ToastWindow.ToastAction>();
                    var urlMatch = UrlRegex().Match(overlay.Result.Text);
                    if (urlMatch.Success)
                    {
                        var url = urlMatch.Value.TrimEnd('.', ',', ';', ')', ']');
                        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                            url = "https://" + url;
                        actions.Add(new ToastWindow.ToastAction("Open link", () =>
                        {
                            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
                        }));
                    }

                    var lines = overlay.Result.LineCount;
                    var title = lines == 1 ? "Copied to clipboard" : $"Copied {lines} lines";
                    var preview = overlay.Result.Text.Trim();
                    if (preview.Length > 90) preview = preview[..89] + "…";
                    ShowToast(title, preview, actions);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Capture session failed.", ex);
            ShowToast("Textract error", ex.Message);
        }
        finally
        {
            if (pausedMedia)
                Win32Interop.SendMediaPlayPause();

            _trayIcon?.SetCapturing(false);
            _isCapturing = false;
        }
    }

    private static void ShowToast(
        string title,
        string? detail,
        IReadOnlyList<ToastWindow.ToastAction>? actions = null)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var toast = new ToastWindow(title, detail, actions);
            toast.Show();
        });
    }

    [GeneratedRegex(@"https?://[^\s""'<>]+|www\.[a-zA-Z0-9\-]+\.[a-zA-Z]{2,}[^\s""'<>]*", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();
}
