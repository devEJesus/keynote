using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>Spreadsheet keys in table cells, and pasting cells copied from a spreadsheet.</summary>
public class TableKeyboardTests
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

    private static async Task FocusAsync(AppUnderTest app, TableCellViewModel cell)
    {
        app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("cell") && t.DataContext == cell).Focus();
        await app.SettleAsync();
    }

    private static TableCellViewModel? Focused(AppUnderTest app) =>
        (app.Window.FocusManager?.GetFocusedElement() as TextBox)?.DataContext as TableCellViewModel;

    [AvaloniaFact]
    public async Task Arrows_Tab_AndEnter_MoveBetweenCells()
    {
        var (app, table) = await TableAsync([["A", "B"], ["1", "2"]]);
        await using var _ = app;
        TableCellViewModel Cell(int r, int c) => table.TableRows[r].Cells[c];

        await FocusAsync(app, Cell(0, 0));
        await app.PressAsync(Key.Tab);
        Assert.Same(Cell(0, 1), Focused(app));
        await app.PressAsync(Key.Tab); // end of the row: the next row
        Assert.Same(Cell(1, 0), Focused(app));
        await app.PressAsync(Key.Tab, RawInputModifiers.Shift);
        Assert.Same(Cell(0, 1), Focused(app));
        await app.PressAsync(Key.Down);
        Assert.Same(Cell(1, 1), Focused(app));
        await app.PressAsync(Key.Up);
        Assert.Same(Cell(0, 1), Focused(app));

        // Left/right only leave the cell at the edge of its text
        await app.PressAsync(Key.End);
        await app.PressAsync(Key.Left);
        Assert.Same(Cell(0, 1), Focused(app)); // moved inside "B"
        await app.PressAsync(Key.Left);
        Assert.Same(Cell(0, 0), Focused(app));

        // Enter in the last row adds one
        await FocusAsync(app, Cell(1, 1));
        await app.PressAsync(Key.Enter);
        Assert.Equal(3, table.TableRows.Count);
        Assert.Same(table.TableRows[2].Cells[1], Focused(app));

        // Ctrl+Enter: a row below this one
        await FocusAsync(app, Cell(0, 0));
        await app.PressAsync(Key.Enter, RawInputModifiers.Control);
        Assert.Equal(4, table.TableRows.Count);
        Assert.Same(table.TableRows[1].Cells[0], Focused(app));

        // Tab in the very last cell adds a row too
        await FocusAsync(app, table.TableRows[^1].Cells[^1]);
        await app.PressAsync(Key.Tab);
        Assert.Equal(5, table.TableRows.Count);

        await app.PressAsync(Key.Escape);
        Assert.Null(Focused(app));
    }

    [AvaloniaFact]
    public async Task Paste_CellsFromASpreadsheet_FillTheTable_AndUndo()
    {
        var (app, table) = await TableAsync([["Item", "Qty"], ["", ""]]);
        await using var _ = app;
        app.Clipboard.Text = "Pens\t3\t$1.50\r\nPaper\t2\t$4\r\n";

        await FocusAsync(app, table.TableRows[1].Cells[0]);
        await app.PressAsync(Key.V, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => table.TableRows.Count == 3);

        Assert.Equal(3, table.TableRows[0].Cells.Count); // a column was added for the prices
        Assert.Equal(["Pens", "3", "$1.50"], table.TableRows[1].Cells.Select(c => c.Text));
        Assert.Equal(["Paper", "2", "$4"], table.TableRows[2].Cells.Select(c => c.Text));

        await app.Editor.UndoCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => table.TableRows.Count == 2);
        Assert.Equal(["", ""], table.TableRows[1].Cells.Select(c => c.Text));
    }

    [AvaloniaFact]
    public async Task Paste_PlainText_GoesInAtTheCaret()
    {
        var (app, table) = await TableAsync([["Item"], ["ab"]]);
        await using var _ = app;
        app.Clipboard.Text = "XY";

        await FocusAsync(app, table.TableRows[1].Cells[0]);
        await app.PressAsync(Key.End);
        await app.PressAsync(Key.V, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => table.TableRows[1].Cells[0].Text == "abXY");
    }
}
