namespace Textract.Core.Models;

public readonly record struct PixelRect(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + (Width * 0.5);
    public double CenterY => Y + (Height * 0.5);
    public double Area => Math.Max(0, Width) * Math.Max(0, Height);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(double px, double py) =>
        px >= Left && px <= Right && py >= Top && py <= Bottom;

    public bool Intersects(PixelRect other) =>
        Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;

    public PixelRect Inflate(double dx, double dy) =>
        new(X - dx, Y - dy, Math.Max(0, Width + (dx * 2)), Math.Max(0, Height + (dy * 2)));

    public static PixelRect Union(PixelRect a, PixelRect b)
    {
        if (a.IsEmpty) return b;
        if (b.IsEmpty) return a;
        var left = Math.Min(a.Left, b.Left);
        var top = Math.Min(a.Top, b.Top);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return new PixelRect(left, top, right - left, bottom - top);
    }

    public PixelRect ClampTo(double maxWidth, double maxHeight)
    {
        var left = Math.Clamp(Left, 0, maxWidth);
        var top = Math.Clamp(Top, 0, maxHeight);
        var right = Math.Clamp(Right, 0, maxWidth);
        var bottom = Math.Clamp(Bottom, 0, maxHeight);
        return new PixelRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public static PixelRect FromPoints(double x1, double y1, double x2, double y2)
    {
        var left = Math.Min(x1, x2);
        var top = Math.Min(y1, y2);
        return new PixelRect(left, top, Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }
}

public sealed record OcrWord(
    int Index,
    string Text,
    PixelRect Bounds,
    int LineIndex,
    int WordIndexInLine,
    double Confidence = 1.0,
    string? AlternateText = null);

public sealed record OcrLine(
    int Index,
    string Text,
    PixelRect Bounds,
    IReadOnlyList<OcrWord> Words,
    int ColumnGroup = 0,
    bool IsLineNumberPrefix = false);

public sealed class OcrDocument
{
    public OcrDocument(
        int imageWidth,
        int imageHeight,
        string languageTag,
        IReadOnlyList<OcrLine> lines,
        TimeSpan elapsed,
        bool likelyDrmOrBlank = false)
    {
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        LanguageTag = languageTag;
        Lines = lines;
        Elapsed = elapsed;
        LikelyDrmOrBlank = likelyDrmOrBlank;

        var allWords = new List<OcrWord>();
        foreach (var line in lines)
        {
            foreach (var word in line.Words)
            {
                allWords.Add(word);
            }
        }
        AllWords = allWords;
    }

    public int ImageWidth { get; }
    public int ImageHeight { get; }
    public string LanguageTag { get; }
    public IReadOnlyList<OcrLine> Lines { get; }
    public IReadOnlyList<OcrWord> AllWords { get; }
    public TimeSpan Elapsed { get; }
    public bool LikelyDrmOrBlank { get; }
    public int WordCount => AllWords.Count;
    public bool IsEmpty => AllWords.Count == 0;
}

public readonly record struct WordPosition(int WordIndex, int CharOffset = 0) : IComparable<WordPosition>
{
    public int CompareTo(WordPosition other)
    {
        var c = WordIndex.CompareTo(other.WordIndex);
        return c != 0 ? c : CharOffset.CompareTo(other.CharOffset);
    }
}

public readonly record struct SelectionRange(WordPosition Anchor, WordPosition Active)
{
    public SelectionRange Normalize() =>
        Anchor.CompareTo(Active) <= 0 ? this : new SelectionRange(Active, Anchor);

    public WordPosition Start => Anchor.CompareTo(Active) <= 0 ? Anchor : Active;
    public WordPosition End => Anchor.CompareTo(Active) <= 0 ? Active : Anchor;
}

public sealed record SmartChip(
    string Kind,
    string Value,
    string DisplayText,
    PixelRect Bounds,
    int StartWordIndex,
    int EndWordIndex);
