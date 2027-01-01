using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>A table creates only the rows near the screen (a table can be hundreds of cells), and everything still works on the rest.</summary>
public class TableVirtualizationTests
{
    private const int Rows = 100;

    private static async Task<(AppUnderTest App, BlockViewModel Table)> OpenAsync(int rows = Rows, bool withChecks = false)
    {
        var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var block = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        var data = new List<string[]> { withChecks ? new[] { "Name", "Qty", "Done" } : new[] { "Name", "Qty", "Note" } };
        for (var r = 1; r < rows; r++)
            data.Add([$"Item {r}", $"{r}", withChecks ? (r % 2 == 0 ? "TRUE" : "FALSE") : "note"]);
        await app.Db.Blocks.UpdateTableAsync(block.Id, data.ToArray());
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph, "after the table");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        return (app, editor.Blocks[0]);
    }

    private static List<TextBox> CellBoxes(AppUnderTest app) =>
        app.Window.GetVisualDescendants().OfType<TextBox>().Where(t => t.Classes.Contains("cell")).ToList();

    private static ScrollViewer PageScroll(AppUnderTest app) =>
        app.Window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Content is StackPanel);

    [AvaloniaFact]
    public async Task ALongTable_CreatesOnlyTheRowsNearTheScreen_AndTheHeader()
    {
        var (app, table) = await OpenAsync();
        await using var _ = app;

        var boxes = CellBoxes(app);

        Assert.True(boxes.Count > 0);
        Assert.True(boxes.Count < Rows * 3 / 2, $"{boxes.Count} cells of {Rows * 3} were created");
        Assert.Contains(boxes, b => b.DataContext == table.TableRows[0].Cells[0]); // the header row is there
        Assert.Contains(boxes, b => b.DataContext == table.TableRows[1].Cells[0]);
        Assert.DoesNotContain(boxes, b => b.DataContext == table.TableRows[Rows - 1].Cells[0]); // the last row is far below
    }

    [AvaloniaFact]
    public async Task Scrolling_CreatesTheRowsThatComeIntoView_KeepsTheHeader_AndShowsTheirText()
    {
        var (app, table) = await OpenAsync();
        await using var _ = app;
        var scroll = PageScroll(app);

        scroll.Offset = new Vector(0, scroll.Extent.Height); // the end of the page
        await app.SettleAsync();
        await app.SettleAsync();

        var boxes = CellBoxes(app);
        var last = boxes.FirstOrDefault(b => b.DataContext == table.TableRows[Rows - 1].Cells[0]);
        Assert.NotNull(last);
        Assert.Equal($"Item {Rows - 1}", last.Text);
        Assert.Contains(boxes, b => b.DataContext == table.TableRows[0].Cells[0]); // the header did not go away
        Assert.DoesNotContain(boxes, b => b.DataContext == table.TableRows[1].Cells[0]); // the rows up there did
        Assert.True(boxes.Count < Rows * 3 / 2);
    }

    [AvaloniaFact]
    public async Task TheArrowKeys_MoveDownThroughRowsThatDidNotExistYet()
    {
        var (app, table) = await OpenAsync();
        await using var _ = app;
        var first = CellBoxes(app).First(b => b.DataContext == table.TableRows[1].Cells[1]);
        first.Focus();
        await app.SettleAsync();

        for (var i = 0; i < 60; i++) // well past the rows that were created at the start
        {
            app.PressNow(Key.Down);
            if (i % 5 == 4)
                await app.SettleAsync();
        }
        await app.SettleAsync();

        var focused = app.Window.FocusManager!.GetFocusedElement() as TextBox;
        Assert.NotNull(focused);
        Assert.Same(table.TableRows[61].Cells[1], focused.DataContext);
    }

    [AvaloniaFact]
    public async Task Tab_InTheLastCell_OfALongTable_AddsARow_AndPutsTheCursorInIt()
    {
        var (app, table) = await OpenAsync(rows: Rows - 10); // a table has at most 100 rows: room for one more
        await using var _ = app;
        var scroll = PageScroll(app);
        scroll.Offset = new Vector(0, scroll.Extent.Height);
        await app.SettleAsync();
        await app.SettleAsync();
        var lastCell = table.TableRows[^1].Cells[^1];
        CellBoxes(app).First(b => b.DataContext == lastCell).Focus();
        await app.SettleAsync();

        await app.PressAsync(Key.Tab);
        await app.SettleAsync();

        Assert.Equal(Rows - 9, table.TableRows.Count);
        var focused = app.Window.FocusManager!.GetFocusedElement() as TextBox;
        Assert.NotNull(focused);
        Assert.Same(table.TableRows[^1].Cells[0], focused.DataContext);
    }

    [AvaloniaFact]
    public async Task TheRowBeingEdited_IsKeptWhenYouScrollAway_AndItsTextIsNotLost()
    {
        var (app, table) = await OpenAsync();
        await using var _ = app;
        var cell = table.TableRows[3].Cells[0];
        var box = CellBoxes(app).First(b => b.DataContext == cell);
        box.Focus();
        box.CaretIndex = box.Text!.Length; // focusing selects the text: typing would replace it
        await app.TypeAsync(" edited");
        var scroll = PageScroll(app);

        scroll.Offset = new Vector(0, scroll.Extent.Height);
        await app.SettleAsync();
        await app.SettleAsync();

        Assert.Equal("Item 3 edited", cell.Text);
        Assert.Contains(CellBoxes(app), b => b.DataContext == cell); // the row with the cursor in it was not taken away
    }

    [AvaloniaFact]
    public async Task TheCellMenu_IsBuiltWhenAsked_AndPointsAtTheCellTheBoxShowsNow()
    {
        var (app, table) = await OpenAsync(rows: 5);
        await using var _ = app;
        var box = CellBoxes(app).First(b => b.DataContext == table.TableRows[1].Cells[0]);
        // Ours is not built up front (a table has hundreds of cells): until asked, the box has only its own cut/copy/paste menu
        Assert.DoesNotContain(((MenuFlyout)box.ContextFlyout!).Items.OfType<MenuItem>(), i => i.Header as string == "Link to page...");

        void AskForTheMenu() => box.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
        AskForTheMenu();

        var menu = Assert.IsType<MenuFlyout>(box.ContextFlyout);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(9, items.Count);
        Assert.Equal("Link to page...", items[0].Header);
        var firstCell = table.TableRows[1].Cells[0];
        Assert.Same(firstCell.LinkToPageCommand, items[0].Command);
        Assert.Same(firstCell.DeleteRowCommand, items[3].Command);

        // A row that scrolled away is reused for another row: the same box, another cell
        var other = table.TableRows[2].Cells[1];
        box.DataContext = other;
        AskForTheMenu();

        Assert.Same(menu, box.ContextFlyout); // built once
        Assert.Same(other.InsertRowAboveCommand, items[1].Command);
        Assert.Same(other.SortDescendingCommand, items[8].Command);
    }

    [AvaloniaFact]
    public async Task PlainCells_HaveNoOverlay_ButCheckboxColumnsDo_AndTheLinkMenuExistsOnlyWhileOpen()
    {
        var (app, table) = await OpenAsync(rows: 6, withChecks: true);
        await using var _ = app;

        var checks = app.Window.GetVisualDescendants().OfType<CheckBox>().Where(c => c.Classes.Contains("cellCheck") && c.IsVisible).ToList();
        Assert.Equal(5, checks.Count); // the five data rows of the "Done" column; the header and the other columns have none

        var plain = table.TableRows[1].Cells[0];
        Assert.Null(plain.OverlayPart);
        Assert.Null(plain.LinkMenuPart);
        Assert.NotNull(table.TableRows[1].Cells[2].OverlayPart);

        plain.IsLinkMenuOpen = true;
        Assert.Same(plain, plain.LinkMenuPart);
        plain.IsLinkMenuOpen = false;
        Assert.Null(plain.LinkMenuPart);
    }
}
