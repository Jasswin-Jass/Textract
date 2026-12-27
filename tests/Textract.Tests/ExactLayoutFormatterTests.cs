using Textract.Core.Models;
using Textract.Core.Text;

namespace Textract.Tests;

public class ExactLayoutFormatterTests
{
    private static OcrWord W(string text, double x, double y, double charW = 10, double h = 16) =>
        new(0, text, new PixelRect(x, y, Math.Max(4, text.Length * charW), h), 0, 0);

    [Fact]
    public void Preserves_Python_FourSpace_Indentation_BlankLines_And_Tight_Punctuation()
    {
        var words = new[]
        {
            W("def", 10, 0), W("greet(name)", 50, 0), W(":", 166, 0),
            W("if", 50, 24), W("name", 80, 24), W(":", 125, 24),
            W("return", 90, 48), W("name", 160, 48),
            // One blank line gap (48 -> 96)
            W("return", 50, 96), W("\"world\"", 120, 96)
        };

        var result = ExactLayoutFormatter.Format(words);
        var expected =
            "def greet(name):\r\n" +
            "    if name:\r\n" +
            "        return name\r\n" +
            "\r\n" +
            "    return \"world\"";

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Preserves_TwoSpace_Indentation_And_Split_SameBaseline_Segments()
    {
        var words = new[]
        {
            W("const", 20, 0), W("fn", 80, 0), W("=", 110, 0), W("(x)", 130, 0), W("=>", 170, 0), W("{", 200, 0),
            W("return", 40, 22), W("x", 110, 22), W("*", 130, 22), W("2", 150, 22), W(";", 163, 22),
            W("}", 20, 44), W(";", 33, 44)
        };

        var result = ExactLayoutFormatter.Format(words);
        var expected =
            "const fn = (x) => {\r\n" +
            "  return x * 2;\r\n" +
            "};";

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Preserves_Letter_Paragraphs_BlankLines_And_Wide_Spacing()
    {
        var words = new[]
        {
            // "Dear John," on left, "2026" right-aligned with wide gap
            W("Dear", 20, 0), W("John,", 70, 0), W("2026", 200, 0),
            // Blank line before body paragraph
            W("Thank", 20, 48), W("you", 80, 48), W("for", 120, 48), W("writing.", 160, 48),
            // Blank line before signature
            W("Best,", 20, 96),
            W("Sam", 20, 120)
        };

        var result = ExactLayoutFormatter.Format(words);
        var lines = result.Split("\r\n");

        Assert.Equal(6, lines.Length);
        Assert.StartsWith("Dear John,", lines[0]);
        Assert.EndsWith("2026", lines[0]);
        Assert.Contains("     ", lines[0]); // Preserved wide gap!
        Assert.Equal(string.Empty, lines[1]);
        Assert.Equal("Thank you for writing.", lines[2]);
        Assert.Equal(string.Empty, lines[3]);
        Assert.Equal("Best,", lines[4]);
        Assert.Equal("Sam", lines[5]);
    }

    [Fact]
    public void Merges_Split_Operators_Without_Dropping_Symbols()
    {
        var words = new[]
        {
            W("stack", 10, 0), W("= []", 70, 1),
            W("return len(stack)", 10, 26), W("==", 190, 27), W("0", 220, 27)
        };

        var result = ExactLayoutFormatter.Format(words);
        var expected =
            "stack = []\r\n" +
            "return len(stack) == 0";

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Strips_NonBreaking_Spaces_And_ZeroWidth_Markers()
    {
        var words = new[]
        {
            W("a\u00A0=\u200B1", 0, 0)
        };

        Assert.Equal("a =1", ExactLayoutFormatter.Format(words));
    }
}
