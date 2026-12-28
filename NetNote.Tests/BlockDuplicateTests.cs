using NetNote.Core.Enums;
using NetNote.Core.Models;

namespace NetNote.Tests;

public class BlockDuplicateTests
{
    [Fact]
    public async Task Duplicate_CopiesTheBlockAndWhatIsNestedInIt_RightAfterIt()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var first = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "first");
        var list = await db.Blocks.CreateAsync(page.Id, BlockType.BulletedList, "parent");
        var child = await db.Blocks.CreateAsync(page.Id, BlockType.Todo, "child one", list.Id);
        var grandchild = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "grandchild", child.Id);
        await db.Blocks.CreateAsync(page.Id, BlockType.Todo, "child two", list.Id);
        var last = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "last");

        var copies = await db.Blocks.DuplicateAsync(list.Id);

        Assert.Equal(["parent", "child one", "grandchild", "child two"], copies.Select(c => c.Content)); // the block first, parents before children
        Assert.Equal(list.ParentBlockId, copies[0].ParentBlockId); // at the same level
        Assert.DoesNotContain(copies, c => new[] { first.Id, list.Id, child.Id, grandchild.Id, last.Id }.Contains(c.Id)); // new ids

        // Nesting is the same shape, under the copy
        var byContent = copies.ToDictionary(c => c.Content);
        Assert.Equal(copies[0].Id, byContent["child one"].ParentBlockId);
        Assert.Equal(copies[0].Id, byContent["child two"].ParentBlockId);
        Assert.Equal(byContent["child one"].Id, byContent["grandchild"].ParentBlockId);
        Assert.Equal(BlockType.Todo, byContent["child one"].Type);

        // The page now reads: first, parent (+ its tree), the copy (+ its tree), last
        var top = (await db.Blocks.GetByPageAsync(page.Id)).Where(b => b.ParentBlockId is null).OrderBy(b => b.SortKey, StringComparer.Ordinal).Select(b => b.Content).ToList();
        Assert.Equal(["first", "parent", "parent", "last"], top);
        var all = await db.Blocks.GetByPageAsync(page.Id);
        Assert.Equal(10, all.Count);
    }

    [Fact]
    public async Task Duplicate_KeepsThePropsAndTheCopyIsIndependent()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var callout = await db.Blocks.CreateAsync(page.Id, BlockType.Callout, "careful");
        await db.Blocks.SetCalloutAsync(callout.Id, "⚠️", "orange");

        var copy = (await db.Blocks.DuplicateAsync(callout.Id)).Single();

        Assert.Equal(("⚠️", "orange"), (copy.Props.Icon, copy.Props.Tone));
        await db.Blocks.SetCalloutAsync(copy.Id, null, "blue");
        Assert.Equal("orange", (await db.Blocks.GetByPageAsync(page.Id)).Single(b => b.Id == callout.Id).Props.Tone);
    }

    [Fact]
    public async Task Duplicate_OfAMiddleBlock_GoesBetweenItAndTheNext_EvenRepeatedly()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var a = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "a");
        await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "b");

        await db.Blocks.DuplicateAsync(a.Id);
        await db.Blocks.DuplicateAsync(a.Id);

        var order = (await db.Blocks.GetByPageAsync(page.Id)).OrderBy(b => b.SortKey, StringComparer.Ordinal).Select(b => b.Content).ToList();
        Assert.Equal(["a", "a", "a", "b"], order);
        Assert.Equal(4, (await db.Blocks.GetByPageAsync(page.Id)).Select(b => b.SortKey).Distinct().Count()); // unique keys
    }

    [Fact]
    public async Task Duplicate_OfADeletedOrUnknownBlock_Fails()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var block = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "x");
        await db.Blocks.DeleteAsync(block.Id);

        await Assert.ThrowsAnyAsync<Exception>(() => db.Blocks.DuplicateAsync(block.Id));
        await Assert.ThrowsAnyAsync<Exception>(() => db.Blocks.DuplicateAsync(Guid.NewGuid()));
    }
}
