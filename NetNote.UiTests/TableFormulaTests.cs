using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Enums;

namespace NetNote.UiTests;

public class TableFormulaTests
{
    private static async Task<(AppUnderTest App, NetNote.ViewModels.BlockViewModel Table)> TableAsync(string[][] rows)
    {
        var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var block = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        await app.Db.Blocks.UpdateTableAsync(block.Id, rows);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        return (app, editor.Blocks[0]);
    }

    [AvaloniaFact]
    public async Task FormulaCells_ShowTheirResult_AndUpdateWhenACellChanges()
    {
        var (app, table) = await TableAsync([["Qty", "Price", "Total"], ["2", "3", "=A2*B2"]]);
        await using var _ = app;
        var total = table.TableRows[1].Cells[2];

        Assert.Equal("6", total.Display);
        var shown = app.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("cellResult") && t.DataContext == total);
        Assert.True(shown.IsEffectivelyVisible);
        Assert.Equal("6", shown.Text);

        table.TableRows[1].Cells[0].Text = "5"; // like typing in the cell
        Assert.Equal("15", total.Display);
        Assert.Equal(["A", "B", "C"], table.TableColumns.Select(c => c.Name));
        Assert.Equal([1, 2], table.TableRows.Select(r => r.Number));
    }

    [AvaloniaFact]
    public async Task EditingACell_ShowsTheFormulaBar_WithItsNameAndResult()
    {
        var (app, table) = await TableAsync([["Hours", "Rate", "Cost"], ["6", "$40", "=A2*B2"]]);
        await using var _ = app;
        var cost = table.TableRows[1].Cells[2];
        Assert.Equal("$240.00", cost.Display);

        var box = app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("cell") && t.DataContext == cost);
        box.Focus();
        await app.SettleAsync();

        Assert.Same(cost, table.ActiveCell);
        Assert.Equal("C2", table.ActiveCellName);
        var bar = app.Window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("formulaBar"));
        Assert.True(bar.IsEffectivelyVisible);
        Assert.Contains(bar.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "= $240.00" && t.IsEffectivelyVisible);

        // Typing a new formula updates the result shown in the bar
        cost.Text = "=IF(A2>5, \"long\", \"short\")";
        await app.SettleAsync();
        Assert.Contains(bar.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "= long" && t.IsEffectivelyVisible);

        // Leaving the table hides it
        app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("title")).Focus();
        await app.SettleAsync();
        Assert.Null(table.ActiveCell);
        Assert.False(bar.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Sort_ReadsMoneyAsNumbers()
    {
        var (app, table) = await TableAsync([["Item", "Cost"], ["a", "$1,200"], ["b", "$90"], ["c", "$300"]]);
        await using var _ = app;

        table.TableRows[1].Cells[1].SortAscendingCommand.Execute(null);
        Assert.Equal(["b", "c", "a"], table.TableRows.Skip(1).Select(r => r.Cells[0].Text));
    }

    [AvaloniaFact]
    public async Task Sort_ByAColumn_AndUndo()
    {
        var (app, table) = await TableAsync([["Name", "Score"], ["b", "10"], ["a", "2"], ["c", "=5*5"]]);
        await using var _ = app;

        table.TableRows[1].Cells[1].SortDescendingCommand.Execute(null);
        Assert.Equal(["c", "b", "a"], table.TableRows.Skip(1).Select(r => r.Cells[0].Text));

        await app.Editor.UndoCommand.ExecuteAsync(null); // the page has only the table: no text block to press Ctrl+Z in
        await app.WaitUntilAsync(() => table.TableRows.Skip(1).Select(r => r.Cells[0].Text).SequenceEqual(["b", "a", "c"]));
    }
}
