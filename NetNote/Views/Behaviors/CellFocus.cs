using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Tells a table cell's ViewModel when its TextBox is being edited, so the table can show that cell in its
/// formula bar. (A TextBox's IsFocused can't be bound back to a ViewModel, so this listens for focus instead.)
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
            if (e.NewValue is true)
            {
                box.GotFocus += OnGotFocus;
                box.LostFocus += OnLostFocus;
            }
        });
    }

    private static void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: TableCellViewModel cell })
            cell.IsActive = true;
    }

    private static void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: TableCellViewModel cell })
            cell.IsActive = false;
    }
}
