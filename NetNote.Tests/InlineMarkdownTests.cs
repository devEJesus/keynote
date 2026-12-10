using NetNote.Core.Formatting;
using static NetNote.Core.Formatting.InlineStyle;

namespace NetNote.Tests;

public class InlineMarkdownTests
{
    // Spans written compactly: "text:Style"
    private static string[] Spans(string text) =>
        InlineMarkdown.Parse(text).Select(s => $"{s.Text}:{s.Style}").ToArray();

    [Fact]
    public void Parse_EachStyle()
    {
        Assert.Equal(["a :None", "b:Bold", " :None", "c:Italic", " :None", "d:Italic", " :None", "e:Code", " :None", "f:Strike"],
            Spans("a **b** *c* _d_ `e` ~~f~~"));
    }

    [Fact]
    public void Parse_Nested()
    {
        Assert.Equal(["x :Bold", "y:Bold, Italic"], Spans("**x _y_**"));
    }

    [Fact]
    public void Parse_Link()
    {
        var span = Assert.Single(InlineMarkdown.Parse("[NetNote](https://example.com)"));
        Assert.Equal(new InlineSpan("NetNote", Link, "https://example.com"), span);
    }

    [Theory]
    [InlineData("2 * 3 * 4")]          // spaces inside the markers
    [InlineData("snake_case_name")]    // underscores inside a word
    [InlineData("**unclosed")]
    [InlineData("[text](no closing")]
    [InlineData("plain text")]
    public void Parse_LeavesTheseAsPlainText(string text)
    {
        Assert.Equal([$"{text}:None"], Spans(text));
        Assert.False(InlineMarkdown.HasFormatting(text));
    }

    [Fact]
    public void Parse_EscapedMarker_IsLiteral()
    {
        Assert.Equal(["*not italic*:None"], Spans(@"\*not italic\*"));
    }

    [Fact]
    public void Parse_CodeIsNotParsedInside()
    {
        Assert.Equal(["**x**:Code"], Spans("`**x**`"));
    }

    [Fact]
    public void LinkAt_FindsTheLinkUnderTheCaret()
    {
        const string text = "see [docs](https://a.b) here";
        Assert.Equal("https://a.b", InlineMarkdown.LinkAt(text, 6));
        Assert.Null(InlineMarkdown.LinkAt(text, 1));
    }

    [Fact]
    public void Toggle_WrapsSelection_ThenUnwrapsIt()
    {
        var wrapped = InlineFormatting.Toggle("a word here", 2, 6, InlineFormatting.Bold);
        Assert.Equal(new FormattedText("a **word** here", 4, 8), wrapped);

        var unwrapped = InlineFormatting.Toggle(wrapped.Text, wrapped.SelectionStart, wrapped.SelectionEnd, InlineFormatting.Bold);
        Assert.Equal(new FormattedText("a word here", 2, 6), unwrapped);
    }

    [Fact]
    public void Toggle_SelectionIncludingMarkers_Unwraps()
    {
        Assert.Equal(new FormattedText("a word", 2, 6), InlineFormatting.Toggle("a _word_", 2, 8, InlineFormatting.Italic));
    }

    [Fact]
    public void Toggle_NoSelection_PutsCaretBetweenMarkers()
    {
        Assert.Equal(new FormattedText("ab``", 3, 3), InlineFormatting.Toggle("ab", 2, 2, InlineFormatting.Code));
    }
}
