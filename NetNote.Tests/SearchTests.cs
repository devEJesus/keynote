using NetNote.Core.Enums;

namespace NetNote.Tests;

public class SearchTests
{
    [Fact]
    public async Task FindsPageTitlesAndBlockText()
    {
        await using var db = await TestDatabase.CreateAsync();
        var groceries = (await db.Pages.CreateAsync("Groceries", null))!;
        var notes = (await db.Pages.CreateAsync("Notes", null))!;
        var block = await db.Blocks.CreateAsync(notes.Id, BlockType.Paragraph, "Buy groceries on Friday");

        var results = await db.Search.SearchAsync("groceries");

        Assert.Contains(results, r => r.PageId == groceries.Id && r.BlockId is null);
        Assert.Contains(results, r => r.PageId == notes.Id && r.BlockId == block.Id && r.PageTitle == "Notes");
    }

    [Fact]
    public async Task MatchesPrefixes_CaseAndAccentInsensitive()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Page", null))!;
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "Reunião no Café");

        Assert.NotEmpty(await db.Search.SearchAsync("cafe"));    // accent-insensitive
        Assert.NotEmpty(await db.Search.SearchAsync("REUN"));    // prefix, case-insensitive
        Assert.Empty(await db.Search.SearchAsync("cafe tea"));   // every word must match
    }

    [Fact]
    public async Task FollowsEditsAndDeletes()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Page", null))!;
        var block = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "alpha");

        await db.Blocks.UpdateContentAsync(block.Id, "beta");
        Assert.Empty(await db.Search.SearchAsync("alpha"));
        Assert.NotEmpty(await db.Search.SearchAsync("beta"));

        await db.Blocks.DeleteAsync(block.Id);
        Assert.Empty(await db.Search.SearchAsync("beta"));
    }

    [Fact]
    public async Task HidesBlocksOfDeletedPages()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Page", null))!;
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "secret");

        await db.Pages.DeleteAsync(page.Id);

        Assert.Empty(await db.Search.SearchAsync("secret"));
    }

    [Fact]
    public async Task FindsTableCells()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Page", null))!;
        var table = await db.Blocks.CreateAsync(page.Id, BlockType.Table);

        await db.Blocks.UpdateTableAsync(table.Id, [["Fruit", "Qty"], ["Mango", "3"]]);

        var result = Assert.Single(await db.Search.SearchAsync("mango"));
        Assert.Equal(table.Id, result.BlockId);
    }

    [Theory]
    [InlineData("\"")]
    [InlineData("OR")]
    [InlineData("a - b * (c)")]
    [InlineData("   ")]
    public async Task OddInput_IsSearchedLiterally_NotAsQuerySyntax(string text)
    {
        await using var db = await TestDatabase.CreateAsync();
        await db.Pages.CreateAsync("Page", null);

        await db.Search.SearchAsync(text); // must not throw an FTS5 syntax error
    }
}

public class SearchPlainTextTests
{
    [Fact]
    public async Task Search_IgnoresMarkersAndLinkUrls()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Notes", null))!;
        var other = (await db.Pages.CreateAsync("Other", null))!;
        await db.Blocks.CreateAsync(page.Id, NetNote.Core.Enums.BlockType.Paragraph,
            $"a **bold** word and {NetNote.Core.Formatting.PageLinks.Markdown("Other", other.Id)}");

        var bold = Assert.Single(await db.Search.SearchAsync("bold"));
        Assert.Equal("a bold word and Other", bold.Snippet);
        Assert.Empty(await db.Search.SearchAsync("netnote")); // the link's URL isn't text
    }

    [Fact]
    public async Task NewPage_IsUntitled()
    {
        await using var db = await TestDatabase.CreateAsync();
        Assert.Equal("Untitled", (await db.Pages.CreateAsync(null, null))!.Title);
    }
}
