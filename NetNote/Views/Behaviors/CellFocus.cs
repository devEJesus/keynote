using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Tells a table cell's ViewModel when its TextBox is being edited, so the table can show that cell in its formula bar (a TextBox's
/// IsFocused can't be bound back to a ViewModel, so this listens for focus instead), and that the cell is no longer edited when the
/// cursor leaves it: the text box then goes away (see TableCellViewModel.IsEditing).
/// </summary>
public static class CellFocus
{
    public static readonly AttachedProperty<bool> ReportProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("Report", typeof(CellFocus));

    public static bool GetReport(TextBox box) => box.GetValue(ReportProperty);
    public static void SetReport(TextBox box, bool value) => box.SetValue(ReportProperty, value);

    static CellFocus()
    {
        ReportProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            box.GotFocus -= OnGotFocus;
            box.LostFocus -= OnLostFocus;
            box.AttachedToVisualTree -= OnAttached;
            if (e.NewValue is true)
            {
                box.GotFocus += OnGotFocus;
                box.LostFocus += OnLostFocus;
                box.AttachedToVisualTree += OnAttached;
            }
        });
    }

    private static void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: TableCellViewModel cell })
        {
            cell.IsActive = true;
            cell.IsEditing = true;
        }
    }

    private static void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox { DataContext: TableCellViewModel cell } box)
            return;

        cell.IsActive = false;

        // The text box goes away (the cell shows its text again), but not at once: a click on another cell while a formula is typed
        // moves the focus first, and gives it back after inserting the cell's name (see CellPicker)
        Dispatcher.UIThread.Post(() =>
        {
            if (!box.IsFocused && ReferenceEquals(box.DataContext, cell))
                cell.IsEditing = false;
        }, DispatcherPriority.Background);
    }

    // A text box made for a cell that then never got the cursor (the row was reused, or the cell scrolled away first) must not stay
    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not TextBox box)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (box.DataContext is TableCellViewModel { FocusCaret: null, IsEditing: true } cell && !box.IsFocused)
                cell.IsEditing = false;
        }, DispatcherPriority.Background);
    }
}
