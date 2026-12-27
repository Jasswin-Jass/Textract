using System.Text;
using Textract.Core.Models;

namespace Textract.Core.Text;

/// <summary>
/// Single unified formatter that preserves the exact visual layout of any captured area —
/// code (indentation, brackets, operators, blank lines), letters (paragraphs, spacing,
/// right-aligned dates), or tables (column gaps) — with zero mode switches.
/// </summary>
public static class ExactLayoutFormatter
{
    public static string Format(IReadOnlyList<OcrWord> words)
    {
        if (words.Count == 0) return string.Empty;

        var rows = GroupIntoRows(words);
        if (rows.Count == 0) return string.Empty;

        double charWidth = EstimateCharWidth(rows);
        double rowPitch = EstimateRowPitch(rows);
        double xOrigin = rows.Min(r => r.Words[0].Bounds.Left);

        var rawIndents = new int[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            double dx = Math.Max(0, rows[i].Words[0].Bounds.Left - xOrigin);
            rawIndents[i] = charWidth > 0 ? (int)Math.Round(dx / charWidth) : 0;
        }

        // Gently absorb ±1 column OCR jitter when a clean 2- or 4-space indentation step is clearly present
        // (common in code blocks) without altering prose, letters, or intentional alignments.
        var indents = SmoothConsistentIndents(rawIndents);

        var sb = new StringBuilder();
        for (int i = 0; i < rows.Count; i++)
        {
            if (i > 0)
            {
                sb.Append("\r\n");
                if (rowPitch > 0)
                {
                    double dy = rows[i].CenterY - rows[i - 1].CenterY;
                    int extraBlankLines = (int)Math.Round(dy / rowPitch) - 1;
                    if (extraBlankLines >= 1 && dy >= rowPitch * 1.55)
                    {
                        extraBlankLines = Math.Min(extraBlankLines, 8);
                        for (int b = 0; b < extraBlankLines; b++)
                            sb.Append("\r\n");
                    }
                }
            }

            if (indents[i] > 0)
                sb.Append(' ', indents[i]);

            var rowWords = rows[i].Words;
            for (int wi = 0; wi < rowWords.Count; wi++)
            {
                var token = CleanToken(rowWords[wi].Text);
                if (token.Length == 0) continue;

                if (wi > 0)
                {
                    var prevToken = CleanToken(rowWords[wi - 1].Text);
                    if (prevToken.Length > 0)
                    {
                        double gapPx = rowWords[wi].Bounds.Left - rowWords[wi - 1].Bounds.Right;
                        int spaces = ComputeGapSpaces(prevToken, token, gapPx, charWidth);
                        if (spaces > 0)
                            sb.Append(' ', spaces);
                    }
                }

                sb.Append(token);
            }
        }

        return sb.ToString();
    }

    public static IReadOnlyList<OcrLine> GroupIntoLines(IReadOnlyList<OcrWord> words)
    {
        var rows = GroupIntoRows(words);
        var result = new List<OcrLine>(rows.Count);
        int globalIdx = 0;

        for (int li = 0; li < rows.Count; li++)
        {
            var r = rows[li];
            var reindexed = new List<OcrWord>(r.Words.Count);
            PixelRect bounds = default;
            for (int wi = 0; wi < r.Words.Count; wi++)
            {
                var w = r.Words[wi] with
                {
                    Index = globalIdx++,
                    LineIndex = li,
                    WordIndexInLine = wi
                };
                bounds = PixelRect.Union(bounds, w.Bounds);
                reindexed.Add(w);
            }

            var text = string.Join(' ', reindexed.Select(w => CleanToken(w.Text)).Where(t => t.Length > 0));
            result.Add(new OcrLine(li, text, bounds, reindexed));
        }

        return result;
    }

    private sealed class VisualRow
    {
        public List<OcrWord> Words { get; } = [];
        public double CenterY => Words.Average(w => w.Bounds.CenterY);
        public double Height => LayoutAnalyzer.Median(Words.Select(w => w.Bounds.Height));
    }

    private static List<VisualRow> GroupIntoRows(IReadOnlyList<OcrWord> words)
    {
        var valid = words
            .Where(w => !string.IsNullOrWhiteSpace(CleanToken(w.Text)))
            .OrderBy(w => w.Bounds.CenterY)
            .ThenBy(w => w.Bounds.Left)
            .ToList();

        var rows = new List<VisualRow>();
        foreach (var word in valid)
        {
            VisualRow? target = null;
            double bestDist = double.MaxValue;

            foreach (var row in rows)
            {
                double minH = Math.Max(6, Math.Min(row.Height, word.Bounds.Height));
                double dist = Math.Abs(row.CenterY - word.Bounds.CenterY);
                if (dist <= minH * 0.58 && dist < bestDist)
                {
                    bestDist = dist;
                    target = row;
                }
            }

            if (target is null)
            {
                target = new VisualRow();
                rows.Add(target);
            }
            target.Words.Add(word);
        }

        foreach (var row in rows)
            row.Words.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));

        return rows.OrderBy(r => r.CenterY).ToList();
    }

    private static double EstimateCharWidth(IReadOnlyList<VisualRow> rows)
    {
        var samples = new List<double>();
        foreach (var row in rows)
        {
            foreach (var w in row.Words)
            {
                var t = CleanToken(w.Text);
                if (t.Length < 2 || w.Bounds.Width <= 0) continue;

                // Prefer tokens with letters/digits because standalone punctuation boxes have tight padding.
                int alnum = t.Count(char.IsLetterOrDigit);
                if (alnum >= 2 && (double)alnum / t.Length >= 0.55)
                    samples.Add(w.Bounds.Width / t.Length);
            }
        }

        if (samples.Count == 0)
        {
            foreach (var row in rows)
            {
                foreach (var w in row.Words)
                {
                    var t = CleanToken(w.Text);
                    if (t.Length >= 1 && w.Bounds.Width > 0)
                        samples.Add(w.Bounds.Width / t.Length);
                }
            }
        }

        if (samples.Count == 0)
        {
            var medH = LayoutAnalyzer.Median(rows.SelectMany(r => r.Words).Select(w => w.Bounds.Height));
            return medH > 0 ? medH * 0.54 : 8.0;
        }

        samples.Sort();
        int trim = samples.Count >= 10 ? samples.Count / 10 : 0;
        var core = samples.Skip(trim).Take(Math.Max(1, samples.Count - (trim * 2))).ToArray();
        return core[core.Length / 2];
    }

    private static double EstimateRowPitch(IReadOnlyList<VisualRow> rows)
    {
        if (rows.Count == 0) return 0;
        double medH = LayoutAnalyzer.Median(rows.SelectMany(r => r.Words).Select(w => w.Bounds.Height));
        if (rows.Count < 2) return medH * 1.35;

        var diffs = new List<double>();
        for (int i = 1; i < rows.Count; i++)
        {
            double dy = rows[i].CenterY - rows[i - 1].CenterY;
            if (dy >= medH * 0.85 && dy <= medH * 2.6)
                diffs.Add(dy);
        }

        if (diffs.Count == 0) return medH * 1.35;

        // Anchor on single-line spacing cluster (gaps near the smallest real row delta)
        // so letters with frequent paragraph breaks don't inflate the median pitch.
        diffs.Sort();
        double minStep = diffs[0];
        var singleSpaced = diffs.Where(d => d <= minStep * 1.45).ToList();
        return LayoutAnalyzer.Median(singleSpaced);
    }

    private static int[] SmoothConsistentIndents(int[] rawIndents)
    {
        var result = (int[])rawIndents.Clone();
        var positive = rawIndents.Where(c => c > 0).ToList();
        if (positive.Count < 2) return result;

        // Only smooth when the indented lines strongly follow a 4-space or 2-space grid.
        int bestUnit = 0;
        foreach (int unit in new[] { 4, 2 })
        {
            int nearMultiple = positive.Count(c =>
            {
                int rem = c % unit;
                return Math.Min(rem, unit - rem) <= 1;
            });
            if (nearMultiple == positive.Count)
            {
                if (unit == 2 && positive.Any(c => c is 2 or 6 or 10))
                {
                    bestUnit = 2;
                    break;
                }
                if (unit == 4)
                    bestUnit = 4;
            }
        }

        if (bestUnit == 0) return result;

        for (int i = 0; i < result.Length; i++)
        {
            if (result[i] <= 0) continue;
            int snapped = (int)Math.Round((double)result[i] / bestUnit) * bestUnit;
            if (Math.Abs(snapped - result[i]) == 1)
                result[i] = snapped;
        }
        return result;
    }

    private static int ComputeGapSpaces(string prev, string next, double gapPx, double charWidth)
    {
        if (charWidth <= 0) return 1;
        double cols = gapPx / charWidth;

        // Tightly join closing/attaching punctuation (",", ";", ":", ")", "]", "}", ".") so
        // "pairs[ch]:" or "greet(name):" never gains a bogus space.
        if (IsLeadingAttachingPunct(next) && cols <= 1.15)
            return 0;

        // Tightly join opening punctuation ("(", "[", "{", ".", "->", "::").
        if (IsTrailingAttachingPunct(prev) && cols <= 0.85)
            return 0;

        // Never inject a space when two split word pieces physically overlap, otherwise trust OCR word boundaries!
        if (cols < -0.05)
            return 0;

        if (cols <= 1.95)
            return 1;

        // Preserve intentional multi-space gaps (aligned assignments, columns, right-aligned letter dates).
        return Math.Clamp((int)Math.Round(cols), 2, 64);
    }

    private static bool IsLeadingAttachingPunct(string next) =>
        next.Length > 0 && next[0] is ')' or ']' or '}' or ',' or ';' or ':' or '.';

    private static bool IsTrailingAttachingPunct(string prev) =>
        prev.Length > 0 && (prev[^1] is '(' or '[' or '{' or '.' ||
                            prev.EndsWith("::", StringComparison.Ordinal) ||
                            prev.EndsWith("->", StringComparison.Ordinal));

    private static string CleanToken(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text
            .Replace('\u00A0', ' ')
            .Replace("\u200B", "")
            .Replace("\uFEFF", "")
            .Replace('θ', '0') // Latin PP-OCRv5 occasionally maps slashed monospace '0' to Greek theta
            .Trim();
    }
}
