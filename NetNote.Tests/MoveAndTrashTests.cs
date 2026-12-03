using NetNote.Core.Enums;

namespace NetNote.Tests;

public class MoveAndTrashTests
{
    private static async Task<string[]> TitlesAsync(TestDatabase db, Guid? parentId) =>
        (await db.Pages.GetChildrenAsync(parentId)).Select(p => p.Title).ToArray();

    // ---------- Moving pages ----------

    [Fact]
    public async Task MovePage_ReordersSiblings()
    {
        await using var db = await TestDatabase.CreateAsync();
        var a = (await db.Pages.CreateAsync("A", null))!;
        var b = (await db.Pages.CreateAsync("B", null))!;
        var c = (await db.Pages.CreateAsync("C", null))!;

        await db.Pages.MoveAsync(c.Id, newParentId: null, afterSiblingId: a.Id);
        Assert.Equal(["A", "C", "B"], await TitlesAsync(db, null));

        await db.Pages.MoveAsync(b.Id, newParentId: null, afterSiblingId: null);
        Assert.Equal(["B", "A", "C"], await TitlesAsync(db, null));
    }

    [Fact]
    public async Task MovePage_UnderAnotherParent()
    {
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Parent", null))!;
        var page = (await db.Pages.CreateAsync("Page", null))!;

        await db.Pages.MoveAsync(page.Id, parent.Id, afterSiblingId: null);

        Assert.Equal(["Parent"], await TitlesAsync(db, null));
        Assert.Equal(["Page"], await TitlesAsync(db, parent.Id));
        Assert.Equal([parent.Id, page.Id], await db.Pages.GetPathAsync(page.Id));
    }

    [Fact]
    public async Task MovePage_IntoItsOwnSubpage_IsRejected()
    {
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Parent", null))!;
        var child = (await db.Pages.CreateAsync("Child", parent.Id))!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Pages.MoveAsync(parent.Id, child.Id, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Pages.MoveAsync(parent.Id, parent.Id, null));
    }

    // ---------- Moving blocks ----------

    [Fact]
    public async Task MoveBlock_ReordersSiblings()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Page", null))!;
        var a = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "A");
        var b = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "B");
        var c = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "C");

        await db.Blocks.MoveAfterAsync(a.Id, c.Id);   // A to the end
        await db.Blocks.MoveAfterAsync(c.Id, null);   // C to the top

        var order = (await db.Blocks.GetByPageAsync(page.Id)).Select(x => x.Content);
        Assert.Equal(["C", "B", "A"], order);
        Assert.Equal(b.SortKey, (await db.Blocks.GetByPageAsync(page.Id)).Single(x => x.Id == b.Id).SortKey); // untouched
    }

    // ---------- Trash ----------

    [Fact]
    public async Task Restore_BringsPageBackWithItsSubpages()
    {
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Parent", null))!;
        await db.Pages.CreateAsync("Child", parent.Id);
        await db.Pages.DeleteAsync(parent.Id);

        var trash = await db.Pages.GetTrashAsync();
        Assert.Equal(parent.Id, Assert.Single(trash).Id);

        await db.Pages.RestoreAsync(parent.Id);

        Assert.Empty(await db.Pages.GetTrashAsync());
        Assert.Equal(["Parent"], await TitlesAsync(db, null));
        Assert.Equal(["Child"], await TitlesAsync(db, parent.Id));
    }

    [Fact]
    public async Task Restore_WhenParentIsDeleted_GoesToTopLevel()
    {
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Parent", null))!;
        var child = (await db.Pages.CreateAsync("Child", parent.Id))!;
        await db.Pages.DeleteAsync(child.Id);
        await db.Pages.DeleteAsync(parent.Id);

        var restored = await db.Pages.RestoreAsync(child.Id);

        Assert.Null(restored.ParentId);
        Assert.Equal(["Child"], await TitlesAsync(db, null));
    }
}
