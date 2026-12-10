using NetNote.Core.Enums;
using NetNote.Core.Models;

namespace NetNote.Tests;

public class NestingTests
{
    private static async Task<(TestDatabase Db, Guid PageId, Block[] Blocks)> PageWithAsync(params string[] contents)
    {
        var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Page", null))!;
        var blocks = new List<Block>();
        foreach (var content in contents)
            blocks.Add(await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, content));
        return (db, page.Id, blocks.ToArray());
    }

    // The page as an outline: "A", "  B" (two spaces per level), in document order
    private static async Task<string[]> OutlineAsync(TestDatabase db, Guid pageId)
    {
        var all = await db.Blocks.GetByPageAsync(pageId);
        var children = all.ToLookup(b => b.ParentBlockId);
        var lines = new List<string>();
        void Walk(Guid? parent, int depth)
        {
            foreach (var block in children[parent])
            {
                lines.Add(new string(' ', depth * 2) + block.Content);
                Walk(block.Id, depth + 1);
            }
        }
        Walk(null, 0);
        return lines.ToArray();
    }

    [Fact]
    public async Task Indent_NestsUnderTheBlockAbove_AsLastChild()
    {
        var (db, pageId, b) = await PageWithAsync("A", "B", "C");
        await using var _ = db;

        await db.Blocks.IndentAsync(b[1].Id);
        await db.Blocks.IndentAsync(b[2].Id);

        Assert.Equal(["A", "  B", "  C"], await OutlineAsync(db, pageId));
    }

    [Fact]
    public async Task Indent_FirstBlock_IsRejected()
    {
        var (db, _, b) = await PageWithAsync("A");
        await using var __ = db;

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Blocks.IndentAsync(b[0].Id));
    }

    [Fact]
    public async Task Outdent_FollowingSiblingsBecomeItsChildren()
    {
        var (db, pageId, b) = await PageWithAsync("A", "B", "C", "D", "E");
        await using var _ = db;
        foreach (var block in b[1..4])
            await db.Blocks.IndentAsync(block.Id); // A > B C D, then E

        await db.Blocks.OutdentAsync(b[2].Id);     // C goes up; D was after it, so D follows under C

        Assert.Equal(["A", "  B", "C", "  D", "E"], await OutlineAsync(db, pageId));
    }

    [Fact]
    public async Task Move_UnderAnotherParent_TakesItsChildrenAlong()
    {
        var (db, pageId, b) = await PageWithAsync("A", "B", "C", "D");
        await using var _ = db;
        await db.Blocks.IndentAsync(b[2].Id); // B > C

        await db.Blocks.MoveAsync(b[1].Id, b[3].Id, null); // B (with C) under D

        Assert.Equal(["A", "D", "  B", "    C"], await OutlineAsync(db, pageId));
    }

    [Fact]
    public async Task Move_IntoItsOwnChild_IsRejected()
    {
        var (db, _, b) = await PageWithAsync("A", "B");
        await using var __ = db;
        await db.Blocks.IndentAsync(b[1].Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Blocks.MoveAsync(b[0].Id, b[1].Id, null));
    }

    [Fact]
    public async Task InsertFirstChild_GoesBeforeExistingChildren()
    {
        var (db, pageId, b) = await PageWithAsync("A", "C");
        await using var _ = db;
        await db.Blocks.IndentAsync(b[1].Id);

        await db.Blocks.InsertFirstChildAsync(b[0].Id, BlockType.Paragraph, "B");

        Assert.Equal(["A", "  B", "  C"], await OutlineAsync(db, pageId));
    }

    [Fact]
    public async Task DeleteAndRestore_TakeNestedBlocksAlong()
    {
        var (db, pageId, b) = await PageWithAsync("A", "B", "C", "D");
        await using var _ = db;
        await db.Blocks.IndentAsync(b[1].Id);
        await db.Blocks.IndentAsync(b[2].Id);
        await db.Blocks.DeleteAsync(b[2].Id);  // deleted on its own before: stays deleted

        await db.Blocks.DeleteAsync(b[0].Id);
        Assert.Equal(["D"], await OutlineAsync(db, pageId));

        await db.Blocks.RestoreAsync(b[0].Id);
        Assert.Equal(["A", "  B", "D"], await OutlineAsync(db, pageId));
    }

    [Fact]
    public async Task SetPositions_PutsBlocksBack()
    {
        var (db, pageId, b) = await PageWithAsync("A", "B", "C");
        await using var _ = db;
        var before = (await db.Blocks.GetByPageAsync(pageId))
            .Select(x => new BlockPosition(x.Id, x.ParentBlockId, x.SortKey)).ToList();

        await db.Blocks.IndentAsync(b[1].Id);
        await db.Blocks.IndentAsync(b[2].Id);
        await db.Blocks.SetPositionsAsync(before);

        Assert.Equal(["A", "B", "C"], await OutlineAsync(db, pageId));
    }
}

public class BlockTreeTests
{
    [Fact]
    public async Task Flatten_ListsBlocksInDocumentOrderWithDepth()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var a = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "A");
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "C");
        var b = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "B", a.Id);
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "B1", b.Id);

        var flat = NetNote.ViewModels.BlockTree.Flatten(await db.Blocks.GetByPageAsync(page.Id));

        Assert.Equal(["A:0", "B:1", "B1:2", "C:0"], flat.Select(x => $"{x.Block.Content}:{x.Depth}"));
    }
}
