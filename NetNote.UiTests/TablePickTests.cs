using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>Click-to-reference while typing a formula, and outlines on the cells it uses.</summary>
public class TablePickTests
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

    private static TextBox Box(AppUnderTest app, TableCellViewModel cell) =>
        app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("cell") && t.DataContext == cell);

    private static Point Center(AppUnderTest app, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), app.Window)!.Value;

    [Theory]
    [InlineData("=", 1, true)]
    [InlineData("=SUM(", 5, true)]
    [InlineData("=A1+ ", 5, true)]
    [InlineData("=A1", 3, false)]   // right after a reference: a click there moves to the cell
    [InlineData("hello", 5, false)] // not a formula
    public void AcceptsReference(string text, int caret, bool expected) =>
        Assert.Equal(expected, TableCellViewModel.AcceptsReference(text, caret));

    [AvaloniaFact]
    public async Task ClickingACell_WhileTypingAFormula_InsertsItsName_DragMakesARange()
    {
        var (app, table) = await TableAsync([["A", "B"], ["2", "3"], ["4", ""]]);
        await using var _ = app;
        var target = table.TableRows[2].Cells[1];
        var box = Box(app, target);
        box.Focus();
        await app.TypeAsync("=SUM(");
        await app.SettleAsync();

        // Press on A2, drag to B2, release: "A2:B2"
        var a2 = Center(app, Box(app, table.TableRows[1].Cells[0]));
        var b2 = Center(app, Box(app, table.TableRows[1].Cells[1]));
        app.Window.MouseDown(a2, MouseButton.Left);
        app.Window.MouseMove(b2);
        app.Window.MouseUp(b2, MouseButton.Left);
        await app.SettleAsync();

        Assert.Equal("=SUM(A2:B2", target.Text);
        Assert.True(box.IsFocused); // still typing the formula
        Assert.True(table.TableRows[1].Cells[0].IsReferenced);
        Assert.True(table.TableRows[1].Cells[1].IsReferenced);
        Assert.False(table.TableRows[0].Cells[0].IsReferenced);

        await app.TypeAsync(")+");
        app.Window.MouseDown(Center(app, Box(app, table.TableRows[2].Cells[0])), MouseButton.Left);
        app.Window.MouseUp(Center(app, Box(app, table.TableRows[2].Cells[0])), MouseButton.Left);
        await app.SettleAsync();
        Assert.Equal("=SUM(A2:B2)+A3", target.Text);
        Assert.Equal("9", target.Display);

        // Leaving the cell: no outlines
        Box(app, table.TableRows[0].Cells[0]).Focus();
        await app.SettleAsync();
        Assert.DoesNotContain(table.TableRows.SelectMany(r => r.Cells), c => c.IsReferenced);
    }
}
