using Textract.Core.Models;
using Textract.Core.Text;

namespace Textract.Tests;

public class SelectionEngineTests
{
    private static OcrDocument CreateDoc()
    {
        var w0 = new OcrWord(0, "Hello", new PixelRect(10, 10, 50, 20), 0, 0);
        var w1 = new OcrWord(1, "world", new PixelRect(68, 10, 52, 20), 0, 1);
        var w2 = new OcrWord(2, "second", new PixelRect(10, 40, 62, 20), 1, 0);
        var w3 = new OcrWord(3, "line", new PixelRect(80, 40, 34, 20), 1, 1);
        var l0 = new OcrLine(0, "Hello world", new PixelRect(10, 10, 110, 20), [w0, w1]);
        var l1 = new OcrLine(1, "second line", new PixelRect(10, 40, 104, 20), [w2, w3]);
        return new OcrDocument(400, 200, "en-US", [l0, l1], TimeSpan.FromMilliseconds(12));
    }

    [Fact]
    public void SelectAll_Selects_Every_Word()
    {
        var eng = new SelectionEngine(CreateDoc());
        eng.SelectAll();
        Assert.Equal(4, eng.GetSelectedWordCount());
    }

    [Fact]
    public void Drag_Across_Lines_Selects_Range()
    {
        var eng = new SelectionEngine(CreateDoc());
        eng.BeginDrag(75, 20);  // "world"
        eng.UpdateDrag(40, 50); // "second"
        eng.EndDrag();
        var words = eng.GetSelectedWordIndices();
        Assert.Equal([1, 2], words.OrderBy(i => i).ToArray());
    }

    [Fact]
    public void Backwards_Drag_Normalizes_Cleanly()
    {
        var eng = new SelectionEngine(CreateDoc());
        eng.BeginDrag(90, 50);  // "line"
        eng.UpdateDrag(20, 18); // "Hello"
        eng.EndDrag();
        Assert.Equal(4, eng.GetSelectedWordCount());
    }

    [Fact]
    public void Ctrl_MultiSelect_Keeps_Disjoint_Ranges()
    {
        var eng = new SelectionEngine(CreateDoc());
        eng.SelectWord(0);
        eng.SelectWord(3, additive: true);
        Assert.Equal([0, 3], eng.GetSelectedWordIndices().OrderBy(i => i).ToArray());
    }

    [Fact]
    public void SelectLine_Selects_Full_Line()
    {
        var eng = new SelectionEngine(CreateDoc());
        eng.SelectLine(1);
        Assert.Equal([2, 3], eng.GetSelectedWordIndices().OrderBy(i => i).ToArray());
    }

    [Fact]
    public void Marquee_Rect_Selects_Intersecting_Words()
    {
        var eng = new SelectionEngine(CreateDoc());
        eng.SelectWordsInRect(new PixelRect(5, 35, 120, 30));
        Assert.Equal([2, 3], eng.GetSelectedWordIndices().OrderBy(i => i).ToArray());
    }
}
