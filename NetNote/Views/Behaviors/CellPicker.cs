using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NetNote.Core.Formatting;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// What a click does in a table cell that shows its text (the others are being edited, and have a text box):
/// on a link it opens the link; while a formula is typed elsewhere in the table and the caret is where a cell can go (after "=", "(",
/// ",", an operator...) it inserts the cell's name ("B3") instead of moving there, and dragging makes a range ("B3:B9", like in a
/// spreadsheet); otherwise it starts editing the cell, with the caret where the click was.
/// <para>
/// On the cell's border: <c>behaviors:CellPicker.IsTarget="True"</c>. On the cell's TextBox: <c>behaviors:CellPicker.IsEnabled="True"</c>,
/// which only notes which cell is being edited.
/// </para>
/// </summary>
public static class CellPicker
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("IsEnabled", typeof(CellPicker));

    public static bool GetIsEnabled(TextBox box) => box.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(TextBox box, bool value) => box.SetValue(IsEnabledProperty, value);

    public static readonly AttachedProperty<bool> IsTargetProperty =
        AvaloniaProperty.RegisterAttached<Border, bool>("IsTarget", typeof(CellPicker));

    public static bool GetIsTarget(Border cell) => cell.GetValue(IsTargetProperty);
    public static void SetIsTarget(Border cell, bool value) => cell.SetValue(IsTargetProperty, value);

    // The cell whose formula is being typed (its text box has the focus), and the reference being dragged out
    private static TextBox? _editing;
    private static (TextBox Box, TableCellViewModel From, int Start, int Length)? _picking;

    static CellPicker()
    {
        IsEnabledProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            box.GotFocus -= OnGotFocus;
            box.LostFocus -= OnLostFocus;
            if (e.NewValue is true)
            {
                box.GotFocus += OnGotFocus;
                box.LostFocus += OnLostFocus;
            }
        });

        IsTargetProperty.Changed.AddClassHandler<Border>((cell, e) =>
        {
            cell.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
            cell.RemoveHandler(InputElement.PointerMovedEvent, OnPointerMoved);
            cell.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
            if (e.NewValue is not true)
                return;

            // Tunnel: before anything inside the cell (a checkbox aside) takes the click
            cell.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            cell.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
            cell.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
        });
    }

    private static void OnGotFocus(object? sender, FocusChangedEventArgs e) => _editing = sender as TextBox;

    // A moment later, not at once: a press on another cell moves the focus first (the focus manager does it before any handler of ours
    // runs), and the press is what has to find out which cell's formula was being typed
    private static void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        var box = sender as TextBox;
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(_editing, box) && box is { IsFocused: false })
                _editing = null;
        }, DispatcherPriority.Background);
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // The cell being edited has a text box that deals with its own clicks; a checkbox inside a cell deals with its own too
        if (sender is not Border { DataContext: TableCellViewModel clicked } border || clicked.IsEditing
            || !e.GetCurrentPoint(border).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.FindAncestorOfType<CheckBox>(includeSelf: true) is not null)
            return;

        if (TryOpenLink(border, clicked, e))
            return;

        // A formula is being typed in another cell of this table, at a place a cell can go: this click picks the cell
        if (_editing is { DataContext: TableCellViewModel editing } box
            && editing.IsInSameTable(clicked)
            && TableCellViewModel.AcceptsReference(box.Text ?? "", box.CaretIndex))
        {
            e.Handled = true; // the formula's cell keeps the focus
            var name = clicked.Name;
            var start = box.CaretIndex;
            Insert(box, start, 0, name);
            Refocus(box);
            _picking = (box, clicked, start, name.Length);
            e.Pointer.Capture(border); // follow the drag for a range
            return;
        }

        // Otherwise: edit this cell, with the caret where the click was
        e.Handled = true;
        clicked.BeginEdit(CaretAt(border, clicked, e));
    }

    private static void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_picking is not var (box, from, start, length) || sender is not Visual source
            || TopLevel.GetTopLevel(source) is not { } top)
            return;

        // The cell under the pointer (the pointer is captured by the cell where the drag started)
        var hit = top.InputHitTest(e.GetPosition(top)) as Visual;
        if (CellOf(hit) is not { } over || !from.IsInSameTable(over))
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

    // The cell (its ViewModel) a visual belongs to: the nearest cell border above it
    private static TableCellViewModel? CellOf(Visual? visual)
    {
        for (var at = visual; at is not null; at = at.GetVisualParent())
        {
            if (at is Border { DataContext: TableCellViewModel cell } border && border.Classes.Contains("cell"))
                return cell;
        }

        return null;
    }

    // The text the cell shows: its plain text, or the formatted text of a cell with links and formatting
    private static TextBlock? ShownText(Border border) =>
        border.GetVisualDescendants().OfType<TextBlock>()
            .FirstOrDefault(t => t.IsEffectivelyVisible && (t.Classes.Contains("cellText") || t.Classes.Contains("cellFormatted")));

    // A cell showing a link: a click on the link opens it
    private static bool TryOpenLink(Border border, TableCellViewModel cell, PointerPressedEventArgs e)
    {
        if (!cell.IsFormatted || ShownText(border) is not { } shown)
            return false;

        var hit = shown.TextLayout.HitTestPoint(e.GetPosition(shown) - new Point(shown.Padding.Left, shown.Padding.Top));
        if (!hit.IsInside || !cell.OpenLinkAtShown(hit.TextPosition))
            return false;

        e.Handled = true;
        return true;
    }

    // Where in the cell's text a click landed (the end, for what shows something other than its text)
    private static int CaretAt(Border border, TableCellViewModel cell, PointerPressedEventArgs e)
    {
        if (cell.IsFormula || cell.ShowsLook || ShownText(border) is not { } shown)
            return cell.Text.Length;

        var hit = shown.TextLayout.HitTestPoint(e.GetPosition(shown) - new Point(shown.Padding.Left, shown.Padding.Top));
        var position = hit.TextPosition + (hit.IsTrailing ? 1 : 0);
        return cell.IsFormatted ? InlineMarkdown.ToMarkdownIndex(cell.Text, position) : position;
    }

    private static void Insert(TextBox box, int start, int length, string text)
    {
        var current = box.Text ?? "";
        box.Text = current[..start] + text + current[(start + length)..];
        box.CaretIndex = start + text.Length;
    }

    // The press moved the focus off the formula's text box; it goes back, with the caret after what was inserted
    private static void Refocus(TextBox box)
    {
        var caret = box.CaretIndex;
        if (!box.IsFocused)
            box.Focus();
        box.SelectionStart = box.SelectionEnd = caret;
        box.CaretIndex = caret;
    }
}
