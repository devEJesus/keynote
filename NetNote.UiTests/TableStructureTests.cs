using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>Row and column menus, totals; formulas follow their cells.</summary>
public class TableStructureTests
{
    private static async Task<(AppUnderTest App, BlockViewModel Table)> TableAsync(string[][] rows)
    {
        var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var block = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        await app.Db.Blocks.UpdateTableAsync(block.Id, rows);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        return (app, editor.Blocks[0]);
    }

    private static string[] Column(BlockViewModel table, int c) => table.TableRows.Select(r => r.Cells[c].Text).ToArray();

    [AvaloniaFact]
    public async Task InsertingARow_KeepsFormulasOnTheirCells_AndUndoPutsItBack()
    {
        var (app, table) = await TableAsync([["Qty", "Total"], ["2", "=SUM(A2:A3)"], ["3", ""]]);
        await using var _ = app;
        Assert.Equal("5", table.TableRows[1].Cells[1].Display);

        table.TableRows[1].InsertAboveCommand.Execute(null); // above row 2: rows 2-3 become 3-4
        Assert.Equal("=SUM(A3:A4)", table.TableRows[2].Cells[1].Text);
        Assert.Equal("5", table.TableRows[2].Cells[1].Display);

        await app.Editor.UndoCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => table.TableRows.Count == 3);
        Assert.Equal("=SUM(A2:A3)", table.TableRows[1].Cells[1].Text);
    }

    [AvaloniaFact]
    public async Task ColumnMenu_MovesAndDeletesColumns_WithTheirReferences()
    {
        var (app, table) = await TableAsync([["A", "B", "C"], ["1", "2", "=A2+B2"]]);
        await using var _ = app;

        table.TableColumns[0].MoveRightCommand.Execute(null); // A and B swap
        Assert.Equal(["B", "2"], Column(table, 0));
        Assert.Equal("=B2+A2", table.TableRows[1].Cells[2].Text);
        Assert.Equal("3", table.TableRows[1].Cells[2].Display);

        table.TableColumns[0].DeleteCommand.Execute(null); // the "B" column, which the formula used
        Assert.Equal("=A2+#REF!", table.TableRows[1].Cells[1].Text); // B2 (the old A) moved to A; A2 was deleted
        Assert.StartsWith("#", table.TableRows[1].Cells[1].Display);
    }

    [AvaloniaFact]
    public async Task RowMenu_MovesRows()
    {
        var (app, table) = await TableAsync([["Name"], ["a"], ["b"], ["c"]]);
        await using var _ = app;

        table.TableRows[3].MoveUpCommand.Execute(null);
        Assert.Equal(["Name", "a", "c", "b"], Column(table, 0));
        table.TableRows[1].DeleteCommand.Execute(null);
        Assert.Equal(["Name", "c", "b"], Column(table, 0));
    }

    [AvaloniaFact]
    public async Task Totals_AddsUpTheColumnsWithNumbers()
    {
        var (app, table) = await TableAsync([["Item", "Cost", "Note"], ["Pens", "$3", "blue"], ["Paper", "$4", ""]]);
        await using var _ = app;

        table.AddTotalsRowCommand.Execute(null);
        var totals = table.TableRows[^1].Cells;
        Assert.Equal(["Total", "=SUM(B2:B3)", ""], totals.Select(c => c.Text));
        Assert.Equal("$7.00", totals[1].Display);
    }

    [AvaloniaFact]
    public async Task HandlesAreButtons_WithMenus()
    {
        var (app, table) = await TableAsync([["A", "B"], ["1", "2"]]);
        await using var _ = app;

        var handles = app.Window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tableHandle")).ToList();
        Assert.Equal(2 + 2, handles.Count); // two columns, two rows
        Assert.All(handles, h => Assert.IsType<MenuFlyout>(h.Flyout));
    }
}
