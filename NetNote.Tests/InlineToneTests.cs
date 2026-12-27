using NetNote.Core.Formatting;

namespace NetNote.Tests;

/// <summary>Coloured text and highlights: reading them, and applying them without breaking the text.</summary>
public class InlineToneTests
{
    [Fact]
    public void Parse_ColouredAndHighlightedText()
    {
        var spans = InlineMarkdown.Parse("a <span class=\"nn-blue\">b</span> c <mark class=\"nn-yellow\">d</mark> e");

        Assert.Equal(["a ", "b", " c ", "d", " e"], spans.Select(s => s.Text));
        Assert.Equal([null, "blue", null, null, null], spans.Select(s => s.Ink));
        Assert.Equal([null, null, null, "yellow", null], spans.Select(s => s.Mark));
    }

    [Fact]
    public void Parse_TonesCombineWithOtherFormatting_AndWithEachOther()
    {
        var spans = InlineMarkdown.Parse("<mark class=\"nn-yellow\">x <span class=\"nn-red\">**y**</span></mark>");

        Assert.Equal(["x ", "y"], spans.Select(s => s.Text));
        Assert.Equal(("yellow", null), (spans[0].Mark, spans[0].Ink));
        Assert.Equal(("yellow", "red", InlineStyle.Bold), (spans[1].Mark, spans[1].Ink, spans[1].Style));
        Assert.Equal("x y", InlineMarkdown.ToPlainText("<mark class=\"nn-yellow\">x <span class=\"nn-red\">**y**</span></mark>"));
    }

    [Theory]
    [InlineData("<span class=\"nn-nope\">x</span>")]   // not one of the tones
    [InlineData("<span class=\"nn-blue\">x")]          // never closed
    [InlineData("<span class=\"other\">x</span>")]     // somebody else's span
    [InlineData("a < b and c > d")]
    public void Parse_NotATone_StaysAsTyped(string text)
    {
        Assert.Equal(text, InlineMarkdown.ToPlainText(text));
        Assert.All(InlineMarkdown.Parse(text), s => Assert.True(s.Ink is null && s.Mark is null));
    }

    [Fact]
    public void ToneTags_CountAsFormatting_AndHideFromPlainText()
    {
        Assert.True(InlineMarkdown.HasFormatting("<span class=\"nn-blue\">x</span>"));
        Assert.False(InlineMarkdown.HasFormatting("2 < 3"));
        Assert.Equal("a b", InlineMarkdown.ToPlainText("a <span class=\"nn-blue\">b</span>"));
    }

    [Fact]
    public void AClickOnColouredText_FindsItsPlaceInTheRawText_NotALetterInsideATag()
    {
        // shown: "a bee c": the letters of 'class="nn-blue"' are all over the tag, and must not be taken for the text
        var raw = "a <span class=\"nn-blue\">bee</span> c";

        Assert.Equal(raw.IndexOf("ee</span>", StringComparison.Ordinal), InlineMarkdown.ToMarkdownIndex(raw, 3)); // after the first "b"
        Assert.Equal(raw.IndexOf("</span>", StringComparison.Ordinal), InlineMarkdown.ToMarkdownIndex(raw, 5));   // after "bee"
        Assert.Equal(raw.Length, InlineMarkdown.ToMarkdownIndex(raw, 7));

        var nested = "<mark class=\"nn-yellow\">x <span class=\"nn-red\">yz</span></mark>";
        Assert.Equal(nested.IndexOf("z</span>", StringComparison.Ordinal), InlineMarkdown.ToMarkdownIndex(nested, 3));
    }

    // ---------- Applying ----------

    // The selection is marked in the text with « and » (it's in the raw text, as in a TextBox)
    private static string Apply(string marked, bool highlight, string? tone, out string selectionAfter)
    {
        var start = marked.IndexOf('«');
        var text = marked.Remove(start, 1);
        var end = text.IndexOf('»');
        text = text.Remove(end, 1);

        var result = InlineFormatting.SetTone(text, start, end, highlight, tone);
        selectionAfter = result.Text[result.SelectionStart..result.SelectionEnd];
        return result.Text;
    }

    [Fact]
    public void Colour_WrapsTheSelection_AndSelectsTheTextInsideTheTags()
    {
        var text = Apply("make «this» blue", highlight: false, "blue", out var selection);

        Assert.Equal("make <span class=\"nn-blue\">this</span> blue", text);
        Assert.Equal("this", selection);
    }

    [Fact]
    public void Highlight_IsItsOwnKind_AndNestsWithColour()
    {
        var text = Apply("one «two»", highlight: true, "yellow", out _);
        Assert.Equal("one <mark class=\"nn-yellow\">two</mark>", text);

        // colour the highlighted word too: select it inside the highlight
        text = Apply("one <mark class=\"nn-yellow\">«two»</mark>", highlight: false, "red", out var selection);
        Assert.Equal("one <mark class=\"nn-yellow\"><span class=\"nn-red\">two</span></mark>", text);
        Assert.Equal("two", selection);
    }

    [Fact]
    public void AnotherColour_ReplacesTheOne_TheSameColourAgainTakesItOff_NullClears()
    {
        const string blue = "a <span class=\"nn-blue\">«bee»</span> c";

        Assert.Equal("a <span class=\"nn-red\">bee</span> c", Apply(blue, false, "red", out _));
        Assert.Equal("a bee c", Apply(blue, false, "blue", out _));
        Assert.Equal("a bee c", Apply(blue, false, null, out _));
    }

    [Fact]
    public void ColouringPartOfAColouredPhrase_SplitsIt()
    {
        var text = Apply("<span class=\"nn-blue\">one «two» three</span>", false, "red", out var selection);

        Assert.Equal("<span class=\"nn-blue\">one </span><span class=\"nn-red\">two</span><span class=\"nn-blue\"> three</span>", text);
        Assert.Equal("two", selection);
        Assert.Equal("one two three", InlineMarkdown.ToPlainText(text));
    }

    [Fact]
    public void ColouringAcrossSeveralPhrases_MakesOne()
    {
        var text = Apply("«<span class=\"nn-blue\">aa</span> bb <span class=\"nn-green\">cc</span>»", false, "red", out _);
        Assert.Equal("<span class=\"nn-red\">aa bb cc</span>", text);
    }

    [Fact]
    public void ATag_OfTheOtherKind_NeverEndsUpOverlapped()
    {
        // The selection starts inside a highlight and ends after it: the colour stops at the highlight's edge and carries on
        var text = Apply("x <mark class=\"nn-yellow\">he«llo</mark> wor»ld", false, "red", out _);

        Assert.Equal("x hello world", InlineMarkdown.ToPlainText(text));
        var spans = InlineMarkdown.Parse(text);
        Assert.All(spans, s => Assert.DoesNotContain('<', s.Text)); // no tag was left showing as text
        Assert.Contains(spans, s => s is { Ink: "red", Mark: "yellow" });
        Assert.Contains(spans, s => s is { Ink: "red", Mark: null });
    }

    [Fact]
    public void NothingSelected_OrAnUnknownTone_ChangesNothing()
    {
        Assert.Equal("abc", InlineFormatting.SetTone("abc", 1, 1, false, "blue").Text);
        Assert.Equal("abc", InlineFormatting.SetTone("abc", 0, 3, false, "chartreuse").Text);
    }

    [Fact]
    public void OtherMarkdownInside_IsKept()
    {
        var text = Apply("a «**bold**» b", false, "green", out _);
        Assert.Equal("a <span class=\"nn-green\">**bold**</span> b", text);
        var span = Assert.Single(InlineMarkdown.Parse(text), s => s.Style.HasFlag(InlineStyle.Bold));
        Assert.Equal("green", span.Ink);

        // Selecting only the word inside the bold markers works as well
        text = Apply("a **«bold»** b", false, "green", out _);
        Assert.Equal("a **<span class=\"nn-green\">bold</span>** b", text);
        Assert.Equal("green", Assert.Single(InlineMarkdown.Parse(text), s => s.Style.HasFlag(InlineStyle.Bold)).Ink);
    }
}
