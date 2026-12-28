using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.ViewModels;
using NetNote.Views.Controls;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Makes an element the draggable edge of a table column (in the row of column letters): dragging it makes that column wider and
/// its neighbour narrower, live; the widths are saved when the mouse is released. A double-click goes back to automatic widths.
/// Usage: <c>behaviors:ColumnResize.IsEdge="True"</c> on an element whose DataContext is a TableColumnViewModel,
/// inside the column's cell of a <see cref="WeightedRowPanel"/>.
/// </summary>
public static class ColumnResize
{
    public static readonly AttachedProperty<bool> IsEdgeProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsEdge", typeof(ColumnResize));

    public static bool GetIsEdge(Control control) => control.GetValue(IsEdgeProperty);
    public static void SetIsEdge(Control control, bool value) => control.SetValue(IsEdgeProperty, value);

    private static double _lastX;
    private static bool _dragging;

    static ColumnResize()
    {
        IsEdgeProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (e.NewValue is not true)
                return;

            control.Cursor = new Cursor(StandardCursorType.SizeWestEast);
            control.PointerPressed += OnPressed;
            control.PointerMoved += OnMoved;
            control.PointerReleased += OnReleased;
            control.PointerCaptureLost += (_, _) => _dragging = false;
            control.DoubleTapped += (_, args) =>
            {
                if (control.DataContext is TableColumnViewModel column)
                    column.Owner.ResetColumnWidthsCommand.Execute(null);
                args.Handled = true;
            };
        });
    }

    // Positions are taken in the row's own coordinates: the edge moves as the widths change, the row doesn't
    private static WeightedRowPanel? RowOf(Control edge) => edge.FindAncestorOfType<WeightedRowPanel>();

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control edge || RowOf(edge) is not { } row || !e.GetCurrentPoint(edge).Properties.IsLeftButtonPressed)
            return;

        _dragging = true;
        _lastX = e.GetPosition(row).X;
        e.Pointer.Capture(edge);
        e.Handled = true; // not a click on the column's menu
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging || sender is not Control { DataContext: TableColumnViewModel column } edge || RowOf(edge) is not { } row)
            return;

        var x = e.GetPosition(row).X;
        var widths = ResizedWidths(row, column.Index, x - _lastX);
        _lastX = x;
        if (widths is not null)
            column.Owner.ResizeColumns(widths);
        e.Handled = true;
    }

    private static async void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging || sender is not Control { DataContext: TableColumnViewModel column })
            return;

        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
        await column.Owner.CommitColumnWidthsAsync();
    }

    /// <summary>
    /// The widths after moving the edge on the right of column <paramref name="index"/> by <paramref name="delta"/> pixels: that column
    /// takes from (or gives to) the next one, and neither goes below its least width. Null when there is no column to the right.
    /// </summary>
    public static double[]? ResizedWidths(WeightedRowPanel row, int index, double delta)
    {
        var widths = row.ArrangedWidths.ToArray();
        if (index < 0 || index + 1 >= widths.Length)
            return null;

        var mins = WeightedRowPanel.GetMinWidths(row) is { } m && m.Count == widths.Length ? m : new double[widths.Length];
        var move = Math.Clamp(delta, Math.Min(0, mins[index] - widths[index]), Math.Max(0, widths[index + 1] - mins[index + 1]));
        widths[index] += move;
        widths[index + 1] -= move;
        return widths;
    }
}
