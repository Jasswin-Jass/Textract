using Textract.Core.Models;

namespace Textract.Core.Text;

public sealed class SelectionEngine
{
    private readonly List<SelectionRange> _ranges = [];
    private SelectionRange? _activeRange;

    public OcrDocument Document { get; private set; }
    public IReadOnlyList<SelectionRange> Ranges => _ranges;
    public SelectionRange? ActiveRange => _activeRange;
    public bool HasSelection => _ranges.Count > 0 || _activeRange.HasValue;

    public SelectionEngine(OcrDocument document)
    {
        Document = document;
    }

    public void UpdateDocument(OcrDocument document)
    {
        Document = document;
        Clear();
    }

    public void Clear()
    {
        _ranges.Clear();
        _activeRange = null;
    }

    public void SelectAll()
    {
        _ranges.Clear();
        if (Document.AllWords.Count == 0)
        {
            _activeRange = null;
            return;
        }
        _activeRange = new SelectionRange(new WordPosition(0), new WordPosition(Document.AllWords.Count - 1));
    }

    public void SelectWord(int wordIndex, bool additive = false)
    {
        if (wordIndex < 0 || wordIndex >= Document.AllWords.Count) return;
        if (!additive) _ranges.Clear();
        else CommitActive();
        _activeRange = new SelectionRange(new WordPosition(wordIndex), new WordPosition(wordIndex));
    }

    public void SelectLine(int lineIndex, bool additive = false)
    {
        if (lineIndex < 0 || lineIndex >= Document.Lines.Count) return;
        var line = Document.Lines[lineIndex];
        if (line.Words.Count == 0) return;

        if (!additive) _ranges.Clear();
        else CommitActive();
        _activeRange = new SelectionRange(
            new WordPosition(line.Words[0].Index),
            new WordPosition(line.Words[^1].Index));
    }

    public void BeginDrag(double imageX, double imageY, bool additive = false, bool extendFromAnchor = false)
    {
        var hit = HitTestNearestWord(imageX, imageY, maxDistance: double.PositiveInfinity);
        if (hit is null) return;

        if (extendFromAnchor && _activeRange.HasValue)
        {
            _activeRange = new SelectionRange(_activeRange.Value.Anchor, new WordPosition(hit.Index));
            return;
        }

        if (!additive)
            _ranges.Clear();
        else
            CommitActive();

        var pos = new WordPosition(hit.Index);
        _activeRange = new SelectionRange(pos, pos);
    }

    public void UpdateDrag(double imageX, double imageY)
    {
        if (!_activeRange.HasValue) return;
        var hit = HitTestNearestWord(imageX, imageY, maxDistance: double.PositiveInfinity);
        if (hit is null) return;
        _activeRange = new SelectionRange(_activeRange.Value.Anchor, new WordPosition(hit.Index));
    }

    public void EndDrag() => CommitActive();

    public void SelectWordsInRect(PixelRect rect, bool additive = false)
    {
        var inside = Document.AllWords
            .Where(w => rect.Intersects(w.Bounds))
            .OrderBy(w => w.Index)
            .ToList();

        if (!additive) _ranges.Clear();
        else CommitActive();

        if (inside.Count == 0)
        {
            _activeRange = null;
            return;
        }

        // Preserve disjoint segments cleanly when a marquee crosses columns.
        int runStart = inside[0].Index;
        int runPrev = inside[0].Index;
        for (int i = 1; i < inside.Count; i++)
        {
            if (inside[i].Index == runPrev + 1)
            {
                runPrev = inside[i].Index;
            }
            else
            {
                _ranges.Add(new SelectionRange(new WordPosition(runStart), new WordPosition(runPrev)));
                runStart = inside[i].Index;
                runPrev = inside[i].Index;
            }
        }
        _ranges.Add(new SelectionRange(new WordPosition(runStart), new WordPosition(runPrev)));
        _activeRange = null;
    }

    public OcrWord? HitTestWord(double imageX, double imageY, double padding = 4)
    {
        foreach (var w in Document.AllWords)
        {
            if (w.Bounds.Inflate(padding, padding).Contains(imageX, imageY))
                return w;
        }
        return null;
    }

    public OcrWord? HitTestNearestWord(double imageX, double imageY, double maxDistance = 120)
    {
        var direct = HitTestWord(imageX, imageY, padding: 3);
        if (direct is not null) return direct;

        // First prefer words whose line vertically contains imageY (natural I-beam drag behavior!).
        OcrWord? bestSameRow = null;
        double bestSameRowDist = double.MaxValue;
        OcrWord? bestOverall = null;
        double bestOverallDist = double.MaxValue;

        foreach (var w in Document.AllWords)
        {
            var b = w.Bounds;
            double dx = imageX < b.Left ? b.Left - imageX : (imageX > b.Right ? imageX - b.Right : 0);
            double dy = imageY < b.Top ? b.Top - imageY : (imageY > b.Bottom ? imageY - b.Bottom : 0);
            double dist = Math.Sqrt((dx * dx) + (dy * dy * 4.0)); // Weight vertical distance heavier.

            if (dy <= b.Height * 0.4 && dx < bestSameRowDist)
            {
                bestSameRowDist = dx;
                bestSameRow = w;
            }

            if (dist < bestOverallDist)
            {
                bestOverallDist = dist;
                bestOverall = w;
            }
        }

        if (bestSameRow is not null && bestSameRowDist <= maxDistance * 2.5)
            return bestSameRow;

        return bestOverallDist <= maxDistance ? bestOverall : null;
    }

    public HashSet<int> GetSelectedWordIndices()
    {
        var set = new HashSet<int>();
        foreach (var r in GetEffectiveRanges())
        {
            var start = Math.Clamp(r.Start.WordIndex, 0, Math.Max(0, Document.AllWords.Count - 1));
            var end = Math.Clamp(r.End.WordIndex, 0, Math.Max(0, Document.AllWords.Count - 1));
            for (int i = start; i <= end && i < Document.AllWords.Count; i++)
                set.Add(i);
        }
        return set;
    }

    public IReadOnlyList<OcrLine> GetSelectedLines()
    {
        var selected = GetSelectedWordIndices();
        if (selected.Count == 0) return [];

        var result = new List<OcrLine>();
        foreach (var line in Document.Lines)
        {
            var words = line.Words.Where(w => selected.Contains(w.Index)).ToList();
            if (words.Count == 0) continue;

            var b = words[0].Bounds;
            for (int i = 1; i < words.Count; i++)
                b = PixelRect.Union(b, words[i].Bounds);

            result.Add(line with
            {
                Text = string.Join(' ', words.Select(w => w.Text)),
                Bounds = b,
                Words = words
            });
        }
        return result;
    }

    public PixelRect GetSelectedBounds()
    {
        var selected = GetSelectedWordIndices();
        if (selected.Count == 0) return default;

        PixelRect bounds = default;
        foreach (var idx in selected)
        {
            bounds = PixelRect.Union(bounds, Document.AllWords[idx].Bounds);
        }
        return bounds;
    }

    public int GetSelectedWordCount() => GetSelectedWordIndices().Count;

    private void CommitActive()
    {
        if (!_activeRange.HasValue) return;
        _ranges.Add(_activeRange.Value.Normalize());
        _activeRange = null;
    }

    private IEnumerable<SelectionRange> GetEffectiveRanges()
    {
        foreach (var r in _ranges) yield return r.Normalize();
        if (_activeRange.HasValue) yield return _activeRange.Value.Normalize();
    }
}
