using NetNote.Core.Formatting;
using NetNote.Core.Import;

namespace NetNote.Tests;

public class InlineOverlapsTests
{
    [Theory]
    // As Notion writes it: bold opened inside one underline, closed after the next
    [InlineData("<u>**~~7 Novembro~~</u>  <u>4 Dezembro</u>**", "<u>**~~7 Novembro~~**</u>  **<u>4 Dezembro</u>**")]
    [InlineData("a <u>**b</u> c <u>d</u>** e", "a <u>**b**</u> **c <u>d</u>** e")]
    // Already nested: untouched
    [InlineData("<u>**~~7 Novembro~~**</u>  <u>**11 Dezembro**</u>", "<u>**~~7 Novembro~~**</u>  <u>**11 Dezembro**</u>")]
    [InlineData("**<u>both</u>**", "**<u>both</u>**")]
    // Nothing to do without an underline tag: exactly as written (even odd markers)
    [InlineData("plain **bold and ~~strike", "plain **bold and ~~strike")]
    [InlineData("2 ** 3 is 8", "2 ** 3 is 8")]
    public void Fix(string line, string expected) => Assert.Equal(expected, InlineOverlaps.Fix(line));

    [Fact]
    public void Fix_LeavesCodeAndEscapesAlone() =>
        Assert.Equal("<u>`**`</u> and <u>\\**x</u>", InlineOverlaps.Fix("<u>`**`</u> and <u>\\**x</u>"));

    [Fact]
    public void Fix_AStrayClosingTag_StaysText() => Assert.Equal("a </u> b <u>c</u>", InlineOverlaps.Fix("a </u> b <u>c</u>"));

    [Fact]
    public void TheRepairedLine_ReadsAsBoldUnderlinedText_WithNoMarkersShowing()
    {
        var line = "Imagem - <u>**~~7 Novembro~~</u>  <u>4 Dezembro</u>**";

        var block = Assert.Single(MarkdownReader.Read(line));

        var spans = InlineMarkdown.Parse(block.Content);
        var text = string.Concat(spans.Select(s => s.Text));
        Assert.Equal("Imagem - 7 Novembro  4 Dezembro", text);
        Assert.All(spans.Where(s => s.Text.Contains("Novembro") || s.Text.Contains("Dezembro")),
            s => Assert.True(s.Style.HasFlag(InlineStyle.Bold) && s.Style.HasFlag(InlineStyle.Underline), s.Text));
    }
}
