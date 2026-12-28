using NetNote.Core.Enums;
using NetNote.Core.Models;
using NetNote.Core.Services;

namespace NetNote.Tests;

public class TableWidthsTests
{
    private static async Task<(TestDatabase Db, Block Table)> NewTableAsync(int columns = 3)
    {
        var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var table = await db.Blocks.CreateAsync(page.Id, BlockType.Table);
        var rows = Enumerable.Range(0, 3).Select(r => Enumerable.Range(0, columns).Select(c => $"{r}{c}").ToArray()).ToArray();
        return (db, await db.Blocks.UpdateTableAsync(table.Id, rows));
    }

    [Fact]
    public async Task Widths_AreSavedAsShares_AndRead_Back()
    {
        var (db, table) = await NewTableAsync();
        await using var _ = db;
        Assert.Null(table.Props.Widths); // automatic until a column is dragged

        var saved = await db.Blocks.SetTableWidthsAsync(table.Id, [300, 100, 100]);

        Assert.Equal(new[] { 0.6, 0.2, 0.2 }, saved.Props.Widths);
        Assert.Equal(new[] { 0.6, 0.2, 0.2 }, (await db.Blocks.GetByPageAsync(table.PageId)).Single().Props.Widths);
    }

    [Fact]
    public async Task Widths_CanBeCleared_BackToAutomatic()
    {
        var (db, table) = await NewTableAsync();
        await using var _ = db;
        await db.Blocks.SetTableWidthsAsync(table.Id, [1, 2, 3]);

        var cleared = await db.Blocks.SetTableWidthsAsync(table.Id, null);

        Assert.Null(cleared.Props.Widths);
    }

    [Fact]
    public async Task Widths_NeverMakeASliver_AndRefuseNonsense()
    {
        var (db, table) = await NewTableAsync();
        await using var _ = db;

        var saved = await db.Blocks.SetTableWidthsAsync(table.Id, [1000, 1000, 1]);
        Assert.Equal(BlockService.MinColumnShare, saved.Props.Widths![2]);

        await Assert.ThrowsAsync<ArgumentException>(() => db.Blocks.SetTableWidthsAsync(table.Id, [1, 2]));       // wrong count
        await Assert.ThrowsAsync<ArgumentException>(() => db.Blocks.SetTableWidthsAsync(table.Id, [1, 0, 1]));    // zero
        await Assert.ThrowsAsync<ArgumentException>(() => db.Blocks.SetTableWidthsAsync(table.Id, [1, double.NaN, 1]));
        await Assert.ThrowsAsync<ArgumentException>(() => db.Blocks.SetTableWidthsAsync(table.Id, [1, -2, 1]));
    }

    [Fact]
    public async Task OnlyTablesHaveWidths()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var paragraph = await db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, "x");

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Blocks.SetTableWidthsAsync(paragraph.Id, [1]));
    }

    [Fact]
    public async Task EditingCells_KeepsTheWidths_ButAddingAColumn_StartsOver()
    {
        var (db, table) = await NewTableAsync();
        await using var _ = db;
        await db.Blocks.SetTableWidthsAsync(table.Id, [3, 1, 1]);

        var sameShape = table.Props.Rows!.Select(r => r.ToArray()).ToArray();
        sameShape[1][1] = "edited";
        var edited = await db.Blocks.UpdateTableAsync(table.Id, sameShape);
        Assert.Equal(new[] { 0.6, 0.2, 0.2 }, edited.Props.Widths);

        var wider = sameShape.Select(r => r.Append("new").ToArray()).ToArray();
        var withColumn = await db.Blocks.UpdateTableAsync(table.Id, wider);
        Assert.Null(withColumn.Props.Widths); // 4 columns now: the three shares no longer fit
    }

    [Fact]
    public async Task Widths_AreInTheHistory_AndSurviveACopy()
    {
        var (db, table) = await NewTableAsync();
        await using var _ = db;
        await db.Blocks.SetTableWidthsAsync(table.Id, [1, 1, 2]);

        var copy = (await db.Blocks.DuplicateAsync(table.Id)).Single();

        Assert.Equal(new[] { 0.25, 0.25, 0.5 }, copy.Props.Widths);
    }

    [Fact]
    public void PropsWithDifferentWidths_AreNotEqual()
    {
        var a = new BlockProps { Rows = [["x"]], Widths = [1.0] };
        Assert.Equal(a, new BlockProps { Rows = [["x"]], Widths = [1.0] });
        Assert.NotEqual(a, new BlockProps { Rows = [["x"]], Widths = [0.5] });
        Assert.NotEqual(a, new BlockProps { Rows = [["x"]] });
    }
}
