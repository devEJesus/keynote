using NetNote.Core.Enums;

namespace NetNote.Tests;

public class HistoryTests
{
    [Fact]
    public async Task Restore_BringsBackTextTitleAndDeletedBlocks_AndRemovesNewOnes()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Draft", null))!;
        var a = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "first version");
        var b = await db.Blocks.CreateAsync(page.Id, BlockType.Todo, "keep me");
        var then = db.Clock.UtcNow; // everything above happened before this moment

        await db.Pages.RenameAsync(page.Id, "Final");
        await db.Blocks.UpdateContentAsync(a.Id, "second version");
        await db.Blocks.ChangeTypeAsync(a.Id, BlockType.Heading);
        await db.Blocks.DeleteAsync(b.Id);
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "added later");

        await db.History.RestoreAsync(page.Id, then);

        Assert.Equal("Draft", (await db.Pages.GetByIdAsync(page.Id)).Title);
        var blocks = await db.Blocks.GetByPageAsync(page.Id);
        Assert.Equal(["Paragraph:first version", "Todo:keep me"], blocks.Select(x => $"{x.Type}:{x.Content}"));
    }

    [Fact]
    public async Task Restore_IsItselfInTheHistory()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var block = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "one");
        var then = db.Clock.UtcNow;
        await db.Blocks.UpdateContentAsync(block.Id, "two");
        var beforeRestore = db.Clock.UtcNow;

        await db.History.RestoreAsync(page.Id, then);
        await db.History.RestoreAsync(page.Id, beforeRestore); // undo the restore

        Assert.Equal("two", (await db.Blocks.GetByPageAsync(page.Id)).Single().Content);
    }

    [Fact]
    public async Task Versions_GroupChangesIntoSessions_WithoutTheCurrentOne()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "x");

        // The fake clock moves 1 ms per change: all of this is one session, which is the current state
        Assert.Empty(await db.History.GetVersionsAsync(page.Id));
    }
}
