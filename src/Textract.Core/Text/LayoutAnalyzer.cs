using System.Text.RegularExpressions;
using Textract.Core.Models;

namespace Textract.Core.Text;

public static partial class LayoutAnalyzer
{
    public static IReadOnlyList<OcrLine> OrganizeLines(
        IReadOnlyList<OcrLine> rawLines,
        int imageWidth)
    {
        _ = imageWidth;
        var allWords = rawLines.SelectMany(l => l.Words).ToList();
        return ExactLayoutFormatter.GroupIntoLines(allWords);
    }

    public static IReadOnlyList<SmartChip> DetectSmartChips(OcrDocument document)
    {
        var chips = new List<SmartChip>();
        foreach (var line in document.Lines)
        {
            foreach (var w in line.Words)
            {
                var cleaned = w.Text.Trim('(', ')', '[', ']', '{', '}', '<', '>', ',', ';', '"', '\'');
                if (string.IsNullOrEmpty(cleaned)) continue;

                if (UrlRegex().IsMatch(cleaned))
                {
                    var url = cleaned.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                              cleaned.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        ? cleaned
                        : "https://" + cleaned;
                    chips.Add(new SmartChip("URL", url, Truncate(cleaned, 36), w.Bounds, w.Index, w.Index));
                }
                else if (EmailRegex().IsMatch(cleaned))
                {
                    chips.Add(new SmartChip("Email", cleaned, cleaned, w.Bounds, w.Index, w.Index));
                }
            }
        }
        return chips;
    }

    public static double Median(IEnumerable<double> values)
    {
        var arr = values.Where(v => double.IsFinite(v) && v > 0).OrderBy(v => v).ToArray();
        if (arr.Length == 0) return 0;
        var mid = arr.Length / 2;
        return arr.Length % 2 == 1 ? arr[mid] : (arr[mid - 1] + arr[mid]) * 0.5;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..(max - 1)] + "…";

    [GeneratedRegex(@"^(https?://[^\s]+|www\.[a-zA-Z0-9\-]+\.[a-zA-Z]{2,}[^\s]*)$", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,}$")]
    private static partial Regex EmailRegex();
}
