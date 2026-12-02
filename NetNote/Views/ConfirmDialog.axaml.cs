using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NetNote.Views;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog()
    {
        InitializeComponent();
    }

    // Closing a window with a result is a View-only job, so it stays in code-behind.
    // The result goes back to DialogService.ConfirmAsync (ShowDialog<bool>).
    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
