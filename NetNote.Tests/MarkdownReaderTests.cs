using NetNote.Core.Enums;
using NetNote.Core.Export;
using NetNote.Core.Import;

namespace NetNote.Tests;

public class MarkdownReaderTests
{
    private static string[] Read(string markdown) =>
        MarkdownReader.Read(markdown).Select(b => $"{b.Depth}:{b.Type}:{b.Content}").ToArray();

    [Fact]
    public void Read_EachBlockType()
    {
        var blocks = MarkdownReader.Read("""
            # Title
            Some **text**
            continues here

            - one
            - [x] done
            1. first
            > quoted
            > more
            ```csharp
            var x = 1;
            ```
            ---
            | A | B\|C |
            | --- | --- |
            | 1 | 2 |
            ![](files/pic.png)
            """);

        Assert.Equal(
        [
            "0:Heading:Title", "0:Paragraph:Some **text**\ncontinues here", "0:BulletedList:one", "0:Todo:done",
            "0:NumberedList:first", "0:Quote:quoted\nmore", "0:Code:var x = 1;", "0:Divider:", "0:Table:", "0:Image:"
        ], blocks.Select(b => $"{b.Depth}:{b.Type}:{b.Content}"));
        Assert.True(blocks[3].Props.Checked);
        Assert.Equal("csharp", blocks[6].Props.Language);
        Assert.Equal([["A", "B|C"], ["1", "2"]], blocks[8].Props.Rows);
        Assert.Equal("files/pic.png", blocks[9].Props.Source);
    }

    [Fact]
    public void Read_NestedLists()
    {
        Assert.Equal(["0:BulletedList:a", "1:BulletedList:b", "2:NumberedList:c", "0:BulletedList:d"],
            Read("- a\n  - b\n    1. c\n- d"));
    }

    [Fact]
    public async Task WriteThenRead_KeepsTheBlocks()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var parsed = MarkdownReader.Read("## Section\n\n- a\n  - b\n\n> q\n\n```py\nprint(1)\n```");

        await db.Blocks.InsertParsedAsync(page.Id, null, parsed);
        var markdown = MarkdownWriter.Write("P", await db.Blocks.GetByPageAsync(page.Id), s => s);

        Assert.Equal("# P\n\n### Section\n\n- a\n  - b\n\n> q\n\n```py\nprint(1)\n```\n", markdown);
    }

    [Fact]
    public async Task InsertParsed_AfterABlock_KeepsOrder()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var first = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "first");
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "last");

        await db.Blocks.InsertParsedAsync(page.Id, first.Id, MarkdownReader.Read("x\n\ny"));

        Assert.Equal(["first", "x", "y", "last"], (await db.Blocks.GetByPageAsync(page.Id)).Select(b => b.Content));
    }
}
