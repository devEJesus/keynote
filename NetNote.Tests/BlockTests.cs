using Dapper;
using NetNote.Core.Enums;
using NetNote.Core.Models;
using NetNote.Data.TypeHandlers;

namespace NetNote.Tests;

public class BlockTests
{
    private static async Task<(TestDatabase Db, Guid PageId)> CreatePageAsync()
    {
        var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Page", null))!;
        return (db, page.Id);
    }

    private static async Task<string[]> ContentsAsync(TestDatabase db, Guid pageId) =>
        (await db.Blocks.GetByPageAsync(pageId)).Where(b => b.ParentBlockId is null).Select(b => b.Content).ToArray();

    // ---------- Order ----------

    [Fact]
    public async Task InsertAfter_PlacesBlockBetweenNeighbours()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var a = await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "A");
        await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "C");

        await db.Blocks.InsertAfterAsync(a.Id, BlockType.Paragraph, "B");

        Assert.Equal(["A", "B", "C"], await ContentsAsync(db, pageId));
    }

    [Fact]
    public async Task Create_AppendsPerPage_NotAcrossPages()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var other = (await db.Pages.CreateAsync("Other", null))!;
        await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "A");
        await db.Blocks.CreateAsync(other.Id, BlockType.Paragraph, "other page");

        await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "B");

        Assert.Equal(["A", "B"], await ContentsAsync(db, pageId));
    }

    [Fact]
    public async Task ManyInsertsAfterTheSameBlock_KeepOrder()
    {
        // Every insert lands right after "first", so keys get squeezed into an ever smaller gap
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var first = await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "first");
        await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "last");

        for (var i = 1; i <= 30; i++)
            await db.Blocks.InsertAfterAsync(first.Id, BlockType.Paragraph, i.ToString());

        var expected = new[] { "first" }.Concat(Enumerable.Range(1, 30).Reverse().Select(i => i.ToString())).Append("last");
        Assert.Equal(expected, await ContentsAsync(db, pageId));
    }

    [Fact]
    public async Task ParentFromAnotherPage_IsRejected()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var other = (await db.Pages.CreateAsync("Other", null))!;
        var parent = await db.Blocks.CreateAsync(other.Id, BlockType.Paragraph, "x");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "child", parent.Id));
    }

    // ---------- Content and types ----------

    [Fact]
    public async Task UpdateContent_WithSameText_WritesNothing()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var block = await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "same");
        var logsBefore = await CountChangeLogAsync(db);

        await db.Blocks.UpdateContentAsync(block.Id, "same");

        Assert.Equal(logsBefore, await CountChangeLogAsync(db));
    }

    [Fact]
    public async Task ChangeType_KeepsOnlyPropsOfTheNewType()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var heading = await db.Blocks.CreateAsync(pageId, BlockType.Heading, "Title");
        await db.Blocks.SetHeadingLevelAsync(heading.Id, 2);

        var todo = await db.Blocks.ChangeTypeAsync(heading.Id, BlockType.Todo);

        Assert.Null(todo.Props.Level);
        Assert.False(todo.Props.Checked);
        Assert.Equal("Title", todo.Content);
    }

    [Fact]
    public async Task Divider_NeverHasText()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var paragraph = await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "text");

        var divider = await db.Blocks.ChangeTypeAsync(paragraph.Id, BlockType.Divider);

        Assert.Equal("", divider.Content);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Blocks.UpdateContentAsync(divider.Id, "x"));
    }

    [Fact]
    public async Task TypeSpecificSetters_RejectOtherTypes()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var paragraph = await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "text");

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Blocks.SetCheckedAsync(paragraph.Id, true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Blocks.SetHeadingLevelAsync(paragraph.Id, 1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Blocks.UpdateTableAsync(paragraph.Id, [["a"]]));
    }

    [Fact]
    public async Task UndefinedType_IsRejected()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => db.Blocks.CreateAsync(pageId, (BlockType)999));
    }

    // ---------- Tables ----------

    [Fact]
    public async Task Table_IsSavedAndReadBack()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var table = await db.Blocks.CreateAsync(pageId, BlockType.Table);
        Assert.Equal(3, table.Props.Rows!.Length);

        await db.Blocks.UpdateTableAsync(table.Id, [["Name", "Qty"], ["Milk", "2"]]);

        var read = Assert.Single(await db.Blocks.GetByPageAsync(pageId));
        Assert.Equal([["Name", "Qty"], ["Milk", "2"]], read.Props.Rows!);
    }

    [Fact]
    public async Task Table_SavingIdenticalCells_WritesNothing()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var table = await db.Blocks.CreateAsync(pageId, BlockType.Table);
        await db.Blocks.UpdateTableAsync(table.Id, [["a", "b"]]);
        var logsBefore = await CountChangeLogAsync(db);

        await db.Blocks.UpdateTableAsync(table.Id, [["a", "b"]]); // new arrays, same values

        Assert.Equal(logsBefore, await CountChangeLogAsync(db));
    }

    [Fact]
    public async Task Table_WithRowsOfDifferentLengths_IsRejected()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var table = await db.Blocks.CreateAsync(pageId, BlockType.Table);

        await Assert.ThrowsAsync<ArgumentException>(() => db.Blocks.UpdateTableAsync(table.Id, [["a", "b"], ["c"]]));
    }

    // ---------- Images ----------

    [Fact]
    public async Task Image_IsStoredInTheFileStore()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var image = await db.Blocks.CreateAsync(pageId, BlockType.Image);
        var source = db.TempFile("photo.PNG");
        await File.WriteAllBytesAsync(source, [1, 2, 3]);

        var saved = await db.Blocks.SetImageAsync(image.Id, source);

        var storedPath = db.Blocks.GetFilePath(saved.Props.Source!);
        Assert.NotEqual(source, storedPath);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(storedPath));
    }

    [Fact]
    public async Task Image_FromNonImageFile_IsRejected()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var image = await db.Blocks.CreateAsync(pageId, BlockType.Image);

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Blocks.SetImageAsync(image.Id, "notes.txt"));
    }

    // ---------- Props JSON ----------

    [Fact]
    public void PropsJson_LeavesOutUnsetFields()
    {
        Assert.Equal("{}", BlockPropsJson.Serialize(BlockProps.Empty));
        Assert.Equal("""{"checked":true}""", BlockPropsJson.Serialize(new BlockProps { Checked = true }));
    }

    [Fact]
    public void PropsJson_RoundTrips()
    {
        var props = new BlockProps { Level = 2, Source = "x.webp", Rows = [["a", "b"], ["c", "d"]] };

        Assert.Equal(props, BlockPropsJson.Deserialize(BlockPropsJson.Serialize(props)));
    }

    private static async Task<long> CountChangeLogAsync(TestDatabase db)
    {
        await using var connection = await db.OpenAsync();
        return await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM change_log");
    }

    // ---------- Restore ----------

    [Fact]
    public async Task Restore_BringsBlockBackWithSameIdAtItsPlace()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "A");
        var b = await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "B");
        await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "C");

        await db.Blocks.DeleteAsync(b.Id);
        Assert.Equal(["A", "C"], await ContentsAsync(db, pageId));

        var restored = await db.Blocks.RestoreAsync(b.Id);

        Assert.Equal(b.Id, restored.Id);
        Assert.Null(restored.DeletedAt);
        Assert.Equal(["A", "B", "C"], await ContentsAsync(db, pageId));
    }

    [Fact]
    public async Task Restore_WhenParentIsDeleted_GoesToTopLevelEnd()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var parent = await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "Parent");
        var child = await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "Child", parent.Id);
        await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "Last");
        await db.Blocks.DeleteAsync(child.Id);
        await db.Blocks.DeleteAsync(parent.Id);

        var restored = await db.Blocks.RestoreAsync(child.Id);

        Assert.Null(restored.ParentBlockId);
        Assert.Equal(["Last", "Child"], await ContentsAsync(db, pageId));
    }

    [Fact]
    public async Task Restore_NotDeleted_ChangesNothing()
    {
        var (db, pageId) = await CreatePageAsync();
        await using var _ = db;
        var block = await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "A");

        Assert.Equal(block, await db.Blocks.RestoreAsync(block.Id));
    }
}

public class CalloutAndToggleTests
{
    [Fact]
    public async Task Callout_HasDefaultIcon_ThatCanChange()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var callout = await db.Blocks.CreateAsync(page.Id, BlockType.Callout, "Careful");

        Assert.Equal(NetNote.Core.Services.BlockService.DefaultCalloutIcon, callout.Props.Icon);
        var changed = await db.Blocks.SetCalloutIconAsync(callout.Id, "⚠️");
        Assert.Equal("⚠️", (await db.Blocks.GetByPageAsync(page.Id)).Single().Props.Icon);
        Assert.Equal(changed, (await db.Blocks.GetByPageAsync(page.Id)).Single());
    }

    [Fact]
    public async Task Toggle_CollapsedIsSaved()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var toggle = await db.Blocks.CreateAsync(page.Id, BlockType.Toggle, "More");
        Assert.False(toggle.Props.Collapsed);

        await db.Blocks.SetCollapsedAsync(toggle.Id, true);

        Assert.True((await db.Blocks.GetByPageAsync(page.Id)).Single().Props.Collapsed);
    }
}
