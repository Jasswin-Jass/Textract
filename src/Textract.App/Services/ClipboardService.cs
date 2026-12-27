using System.Windows;

namespace Textract.App.Services;

public static class ClipboardService
{
    public static bool TrySetText(string text, int maxAttempts = 10)
    {
        if (text is null) return false;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                System.Windows.Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                Logger.Warn($"Clipboard attempt {attempt} failed: {ex.Message}");
                Thread.Sleep(25 * attempt);
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to write text to clipboard.", ex);
                return false;
            }
        }
        return false;
    }
}
