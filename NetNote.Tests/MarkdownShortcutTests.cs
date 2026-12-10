using NetNote.Core.Enums;
using NetNote.ViewModels;

namespace NetNote.Tests;

public class MarkdownShortcutTests
{
    [Theory]
    [InlineData("#", "# ", BlockType.Heading, 1)]
    [InlineData("##", "## ", BlockType.Heading, 2)]
    [InlineData("###", "### ", BlockType.Heading, 3)]
    [InlineData("-", "- ", BlockType.BulletedList, null)]
    [InlineData("*", "* ", BlockType.BulletedList, null)]
    [InlineData("1.", "1. ", BlockType.NumberedList, null)]
    [InlineData("12.", "12. ", BlockType.NumberedList, null)]
    [InlineData("[]", "[] ", BlockType.Todo, null)]
    [InlineData(">", "> ", BlockType.Quote, null)]
    [InlineData("--", "---", BlockType.Divider, null)]
    [InlineData("``", "```", BlockType.Code, null)]
    public void TypingTheMarker_Converts(string before, string after, BlockType type, int? level)
    {
        var shortcut = MarkdownShortcuts.Detect(before, after);

        Assert.NotNull(shortcut);
        Assert.Equal(type, shortcut.Type);
        Assert.Equal(level, shortcut.HeadingLevel);
        Assert.Equal("", shortcut.Rest);
    }

    [Fact]
    public void SpaceTypedBetweenMarkerAndText_KeepsTheText()
    {
        var shortcut = MarkdownShortcuts.Detect("#Hello world", "# Hello world");

        Assert.Equal(new MarkdownShortcut(BlockType.Heading, 1, "Hello world"), shortcut);
    }

    [Theory]
    [InlineData("", "- hello")]          // pasted
    [InlineData("- hell", "- hello")]    // typing after an existing marker
    [InlineData("hello", "hello ")]      // a normal word
    [InlineData("####", "#### ")]        // no heading 4
    [InlineData("a.", "a. ")]            // not a number
    [InlineData("---", "----")]          // longer than the marker
    [InlineData("x--", "x---")]
    public void OtherEdits_DoNotConvert(string before, string after)
    {
        Assert.Null(MarkdownShortcuts.Detect(before, after));
    }
}
