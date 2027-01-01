using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Click-to-reference, like a spreadsheet: while a formula is typed in a cell and the caret is where a cell can
/// go (after "=", "(", ",", an operator...), clicking another cell of the table inserts its name ("B3") instead
/// of moving there, and dragging makes a range ("B3:B9").
/// </summary>
public static class CellPicker
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("IsEnabled", typeof(CellPicker));

    public static bool GetIsEnabled(TextBox box) => box.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(TextBox box, bool value) => box.SetValue(IsEnabledProperty, value);

    // The cell whose formula is being typed (focused), and the reference being dragged out
    private static TextBox? _editing;
    private static (TextBox Box, TableCellViewModel From, int Start, int Length)? _picking;

    static CellPicker()
    {
        IsEnabledProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            box.GotFocus -= OnGotFocus;
            box.LostFocus -= OnLostFocus;
            box.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
            box.RemoveHandler(InputElement.PointerMovedEvent, OnPointerMoved);
            box.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
            if (e.NewValue is not true)
                return;

            box.GotFocus += OnGotFocus;
            box.LostFocus += OnLostFocus;
            // Tunnel: before the clicked cell's TextBox takes the focus
            box.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            box.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
            box.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
        });
    }

    private static void OnGotFocus(object? sender, FocusChangedEventArgs e) => _editing = sender as TextBox;

    private static void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(_editing, sender))
            _editing = null;
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (TryOpenLink(sender, e))
            return;

        if (sender is not TextBox { DataContext: TableCellViewModel clicked } clickedBox
            || _editing is not { DataContext: TableCellViewModel editing } box
            || ReferenceEquals(clickedBox, box)
            || !e.GetCurrentPoint(clickedBox).Properties.IsLeftButtonPressed
            || !editing.IsInSameTable(clicked)
            || !TableCellViewModel.AcceptsReference(box.Text ?? "", box.CaretIndex))
            return;

        e.Handled = true; // the formula's cell keeps the focus
        var name = clicked.Name;
        var start = box.CaretIndex;
        Insert(box, start, 0, name);
        _picking = (box, clicked, start, name.Length);
        e.Pointer.Capture(clickedBox); // follow the drag for a range
    }

    private static void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_picking is not var (box, from, start, length) || sender is not Visual source
            || TopLevel.GetTopLevel(source) is not { } top)
            return;

        // The cell under the pointer (the pointer is captured by the cell where the drag started)
        var hit = top.InputHitTest(e.GetPosition(top)) as Visual;
        if (hit?.FindAncestorOfType<TextBox>(includeSelf: true) is not { DataContext: TableCellViewModel over } || !from.IsInSameTable(over))
            return;

        var reference = ReferenceEquals(over, from) ? from.Name : $"{from.Name}:{over.Name}";
        if (reference.Length == length && (box.Text ?? "").Substring(start, length) == reference)
            return;

        Insert(box, start, length, reference);
        _picking = (box, from, start, reference.Length);
        e.Handled = true;
    }

    private static void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_picking is null)
            return;

        _picking = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    // A cell showing a link (not being edited): a click on the link opens it
    private static bool TryOpenLink(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TextBox { DataContext: TableCellViewModel { IsFormatted: true } cell, IsFocused: false } box
            || box.Parent is not Panel panel
            // The formatted text is in the cell's overlay (only cells that have one): inside a ContentControl next to the TextBox
            || panel.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains("cellFormatted")) is not { IsVisible: true } shown
            || !e.GetCurrentPoint(box).Properties.IsLeftButtonPressed)
            return false;

        var point = e.GetPosition(shown) - new Point(shown.Padding.Left, shown.Padding.Top);
        var hit = shown.TextLayout.HitTestPoint(point);
        if (!hit.IsInside || !cell.OpenLinkAtShown(hit.TextPosition))
            return false;

        e.Handled = true;
        return true;
    }

    private static void Insert(TextBox box, int start, int length, string text)
    {
        var current = box.Text ?? "";
        box.Text = current[..start] + text + current[(start + length)..];
        box.CaretIndex = start + text.Length;
    }
}
