using NetNote.Core.Formatting;

namespace NetNote.Tests;

public class InlineUnderlineTests
{
    [Fact]
    public void Parse_TreatsUTagsAsUnderline_AndHidesThem()
    {
        var spans = InlineMarkdown.Parse("a <u>b</u> c");

        Assert.Equal([("a ", InlineStyle.None), ("b", InlineStyle.Underline), (" c", InlineStyle.None)], spans.Select(s => (s.Text, s.Style)));
    }

    [Fact]
    public void Parse_UnderlineCombinesWithOtherStyles_InEitherOrder()
    {
        // As Notion writes underlined bold text, and a struck date inside an underline
        Assert.Equal([("Title", InlineStyle.Bold | InlineStyle.Underline)],
            InlineMarkdown.Parse("**<u>Title</u>**").Select(s => (s.Text, s.Style)));
        Assert.Equal([("13 Dezembro", InlineStyle.Strike | InlineStyle.Underline), (" 1 Fevereiro", InlineStyle.Underline)],
            InlineMarkdown.Parse("<u>~~13 Dezembro~~ 1 Fevereiro</u>").Select(s => (s.Text, s.Style)));
        Assert.Equal([("x", InlineStyle.Underline | InlineStyle.Link)],
            InlineMarkdown.Parse("<u>[x](https://a.b)</u>").Select(s => (s.Text, s.Style)));
    }

    [Theory]
    [InlineData("<u>never closed")]
    [InlineData("just </u> a closing one")]
    [InlineData("a < u > b")]
    public void Parse_AnUnmatchedTag_StaysAsText(string text) => Assert.Equal(text, InlineMarkdown.ToPlainText(text));

    [Fact]
    public void PlainText_HasNoTags_ForSearchAndPreviews() =>
        Assert.Equal("Identidade Taça", InlineMarkdown.ToPlainText("**<u>Identidade Taça</u>**"));

    [Theory]
    [InlineData("<u>abc</u>def", 2, 5)]   // after "ab": past the opening tag
    [InlineData("<u>abc</u>def", 3, 6)]   // after "abc", before the closing tag
    [InlineData("<u>abc</u>def", 4, 11)]  // after "d": past the closing tag
    [InlineData("x <u>abc</u>", 3, 6)]
    public void ToMarkdownIndex_SkipsTheTags(string markdown, int shown, int raw) =>
        Assert.Equal(raw, InlineMarkdown.ToMarkdownIndex(markdown, shown));

    [Fact]
    public void HasFormatting_SeesUnderline() => Assert.True(InlineMarkdown.HasFormatting("plain <u>words</u>"));

    // ---------- Ctrl+U ----------

    [Fact]
    public void Toggle_WrapsWithTheTags_AndUnwrapsAgain()
    {
        var wrapped = InlineFormatting.Toggle("say hello now", 4, 9, InlineFormatting.UnderlineOpen, InlineFormatting.UnderlineClose);

        Assert.Equal("say <u>hello</u> now", wrapped.Text);
        Assert.Equal("hello", wrapped.Text[wrapped.SelectionStart..wrapped.SelectionEnd]);

        var again = InlineFormatting.Toggle(wrapped.Text, wrapped.SelectionStart, wrapped.SelectionEnd,
            InlineFormatting.UnderlineOpen, InlineFormatting.UnderlineClose);
        Assert.Equal("say hello now", again.Text);
        Assert.Equal("hello", again.Text[again.SelectionStart..again.SelectionEnd]);
    }

    [Fact]
    public void Toggle_WhenTheSelectionIncludesTheTags_RemovesThem()
    {
        var text = "say <u>hello</u> now";

        var result = InlineFormatting.Toggle(text, 4, 16, InlineFormatting.UnderlineOpen, InlineFormatting.UnderlineClose);

        Assert.Equal("say hello now", result.Text);
    }

    [Fact]
    public void Toggle_WithNothingSelected_PutsTheCaretBetweenTheTags()
    {
        var result = InlineFormatting.Toggle("ab", 1, 1, InlineFormatting.UnderlineOpen, InlineFormatting.UnderlineClose);

        Assert.Equal("a<u></u>b", result.Text);
        Assert.Equal(4, result.SelectionStart);
    }

    [Fact]
    public void Toggle_TheOldSingleMarkerWay_StillWorks() =>
        Assert.Equal("a**b**c", InlineFormatting.Toggle("abc", 1, 2, InlineFormatting.Bold).Text);

    // ---------- Colour next to underline: the tags must never overlap ----------

    [Fact]
    public void SetTone_AcrossAnUnderline_KeepsTheTagsNested_AndTheTextTheSame()
    {
        var text = "one <u>two three</u> four";

        // From the middle of "one" to the middle of "four": through both underline tags
        var result = InlineFormatting.SetTone(text, 1, 22, highlight: false, "red");

        Assert.Equal(InlineMarkdown.ToPlainText(text), InlineMarkdown.ToPlainText(result.Text));
        var underlined = InlineMarkdown.Parse(result.Text).Where(s => s.Style.HasFlag(InlineStyle.Underline)).Select(s => s.Text);
        Assert.Equal("two three", string.Concat(underlined)); // the underline still covers exactly what it did
        Assert.All(InlineMarkdown.Parse(result.Text).Where(s => s.Text.Contains("two")), s => Assert.Equal("red", s.Ink));
    }
}
