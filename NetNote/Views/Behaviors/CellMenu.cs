using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// The right-click menu of a table cell (link to a page, rows, columns, sort). It is built the first time a cell's menu is asked for:
/// a table has hundreds of cells and nearly none is ever right-clicked, so making the menu for each one up front cost more than all
/// the rest of the cell. The menu is built once per text box; each time it opens it points at the cell the box shows at that moment.
/// Usage: <c>behaviors:CellMenu.IsEnabled="True"</c> on the cell's border (while it shows its text) and on its TextBox (while it is
/// edited); their DataContext is a TableCellViewModel.
/// </summary>
public static class CellMenu
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsEnabled", typeof(CellMenu));

    public static bool GetIsEnabled(Control box) => box.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(Control box, bool value) => box.SetValue(IsEnabledProperty, value);

    static CellMenu()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>((box, e) =>
        {
            if (e.NewValue is true)
                box.AddHandler(Control.ContextRequestedEvent, OnContextRequested, RoutingStrategies.Tunnel);
        });
    }

    // The menu items of a text box, once built
    private static readonly AttachedProperty<Items?> BuiltProperty =
        AvaloniaProperty.RegisterAttached<Control, Items?>("Built", typeof(CellMenu));

    private sealed record Items(
        MenuItem LinkToPage, MenuItem RowAbove, MenuItem RowBelow, MenuItem DeleteRow,
        MenuItem ColumnLeft, MenuItem ColumnRight, MenuItem DeleteColumn, MenuItem SortAscending, MenuItem SortDescending);

    private static void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: TableCellViewModel cell } box)
            return;

        // The replacement for the TextBox's cut/copy/paste menu (Ctrl+X/C/V still work)
        if (box.GetValue(BuiltProperty) is not { } items)
        {
            items = new Items(
                new MenuItem { Header = "Link to page..." }, new MenuItem { Header = "Insert row above" },
                new MenuItem { Header = "Insert row below" }, new MenuItem { Header = "Delete row" },
                new MenuItem { Header = "Insert column left" }, new MenuItem { Header = "Insert column right" },
                new MenuItem { Header = "Delete column" }, new MenuItem { Header = "Sort ascending (this column)" },
                new MenuItem { Header = "Sort descending (this column)" });
            box.SetValue(BuiltProperty, items);
            box.ContextFlyout = new MenuFlyout
            {
                ItemsSource = new Control[]
                {
                    items.LinkToPage, new Separator(), items.RowAbove, items.RowBelow, items.DeleteRow, new Separator(),
                    items.ColumnLeft, items.ColumnRight, items.DeleteColumn, new Separator(), items.SortAscending, items.SortDescending
                }
            };
        }

        // Rows are reused while scrolling: the same text box can show another cell by now
        items.LinkToPage.Command = cell.LinkToPageCommand;
        items.RowAbove.Command = cell.InsertRowAboveCommand;
        items.RowBelow.Command = cell.InsertRowBelowCommand;
        items.DeleteRow.Command = cell.DeleteRowCommand;
        items.ColumnLeft.Command = cell.InsertColumnLeftCommand;
        items.ColumnRight.Command = cell.InsertColumnRightCommand;
        items.DeleteColumn.Command = cell.DeleteColumnCommand;
        items.SortAscending.Command = cell.SortAscendingCommand;
        items.SortDescending.Command = cell.SortDescendingCommand;
    }
}
