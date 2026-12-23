using NetNote.Core.Enums;
using NetNote.Core.Formatting;

namespace NetNote.Tests;

public class ImportTests
{
    [Fact]
    public async Task ImportFolder_CreatesPagesSubpagesLinksAndImages()
    {
        await using var db = await TestDatabase.CreateAsync();
        var folder = db.TempFile("My notes");
        Directory.CreateDirectory(Path.Combine(folder, "Alpha"));
        Directory.CreateDirectory(Path.Combine(folder, "Loose"));
        await File.WriteAllTextAsync(Path.Combine(folder, "Alpha.md"),
            "# Alpha page\n\n## Section\n\nSee [Beta](Beta%20notes.md)\n\n![](pic.png)\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "Alpha", "Child.md"), "- [ ] task\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "Beta notes.md"), "Plain text, no title heading\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "Loose", "Inner.md"), "x\n");
        await File.WriteAllBytesAsync(Path.Combine(folder, "pic.png"), [1, 2, 3]);

        var root = await db.Import.ImportFolderAsync(folder);

        Assert.Equal("My notes", root.Title);
        var top = await db.Pages.GetChildrenAsync(root.Id);
        Assert.Equal(["Alpha page", "Beta notes", "Loose"], top.Select(p => p.Title));
        Assert.Equal(["Child"], (await db.Pages.GetChildrenAsync(top[0].Id)).Select(p => p.Title));
        Assert.Equal(["Inner"], (await db.Pages.GetChildrenAsync(top[2].Id)).Select(p => p.Title));

        var blocks = await db.Blocks.GetByPageAsync(top[0].Id);
        Assert.Equal(BlockType.Heading, blocks[0].Type);
        Assert.Equal(1, blocks[0].Props.Level); // "##" under the "# " title becomes heading 1
        Assert.Equal($"See [Beta]({PageLinks.UrlFor(top[1].Id)})", blocks[1].Content);
        Assert.NotNull(blocks[2].Props.Source); // the image was stored
    }

    [Fact]
    public async Task ExportThenImport_GivesTheSamePages()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Round trip", null))!;
        var h = await db.Blocks.CreateAsync(page.Id, BlockType.Heading, "Part");
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "body");

        var exported = await db.Export.ExportAsync(page.Id, db.TempFile("export"));
        var imported = await db.Import.ImportFolderAsync(exported);

        var copy = Assert.Single(await db.Pages.GetChildrenAsync(imported.Id));
        Assert.Equal("Round trip", copy.Title);
        var blocks = await db.Blocks.GetByPageAsync(copy.Id);
        Assert.Equal(["Heading:Part:1", "Paragraph:body:"], blocks.Select(b => $"{b.Type}:{b.Content}:{b.Props.Level}"));
    }
}
