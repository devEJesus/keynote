using NetNote.Core.Enums;
using NetNote.Core.Formatting;

namespace NetNote.Tests;

public class PageLinkTests
{
    [Fact]
    public async Task Backlinks_ListPagesThatLinkHere()
    {
        await using var db = await TestDatabase.CreateAsync();
        var target = (await db.Pages.CreateAsync("Target", null))!;
        var a = (await db.Pages.CreateAsync("A", null))!;
        var b = (await db.Pages.CreateAsync("B", null))!;
        await db.Pages.CreateAsync("Unrelated", null);

        await db.Blocks.CreateAsync(a.Id, BlockType.Paragraph, $"see {PageLinks.Markdown("Target", target.Id)}");
        var deleted = await db.Blocks.CreateAsync(b.Id, BlockType.Paragraph, PageLinks.Markdown("Target", target.Id));
        await db.Blocks.CreateAsync(target.Id, BlockType.Paragraph, PageLinks.Markdown("Self", target.Id)); // itself: not listed

        Assert.Equal(["A", "B"], (await db.Pages.GetBacklinksAsync(target.Id)).Select(p => p.Title));

        await db.Blocks.DeleteAsync(deleted.Id);
        Assert.Equal(["A"], (await db.Pages.GetBacklinksAsync(target.Id)).Select(p => p.Title));
    }

    [Fact]
    public async Task SearchTitles_MatchesAnyCase()
    {
        await using var db = await TestDatabase.CreateAsync();
        await db.Pages.CreateAsync("Meeting notes", null);
        await db.Pages.CreateAsync("Groceries", null);

        Assert.Equal(["Meeting notes"], (await db.Pages.SearchTitlesAsync("NOTES")).Select(p => p.Title));
        Assert.Equal(2, (await db.Pages.SearchTitlesAsync("")).Count);
    }

    [Fact]
    public void Markdown_RoundTrips_AndRewrite_KeepsTextWhenTargetIsUnknown()
    {
        var id = Guid.NewGuid();
        var link = PageLinks.Markdown("A [draft]", id);

        Assert.Equal($"[A (draft)](netnote://page/{id})", link);
        Assert.True(PageLinks.TryParse(InlineMarkdown.Parse(link).Single().Url!, out var parsed));
        Assert.Equal(id, parsed);
        Assert.Equal("go A (draft) now", PageLinks.Rewrite($"go {link} now", _ => null));
        Assert.Equal("[A (draft)](x.md)", PageLinks.Rewrite(link, _ => "x.md"));
    }

    [Fact]
    public async Task Export_PointsPageLinksAtTheExportedFiles()
    {
        await using var db = await TestDatabase.CreateAsync();
        var target = (await db.Pages.CreateAsync("My target", null))!;
        var source = (await db.Pages.CreateAsync("Source", null))!;
        await db.Blocks.CreateAsync(source.Id, BlockType.Paragraph, PageLinks.Markdown("My target", target.Id));

        var root = await db.Export.ExportAsync(null, db.TempFile("export"));

        Assert.Contains("[My target](My%20target.md)", await File.ReadAllTextAsync(Path.Combine(root, "Source.md")));
    }
}
