using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using NetNote.ViewModels;
using NetNote.Views;

namespace NetNote.Dialogs;

public sealed class DialogService : IDialogService
{
    public Task<bool> ConfirmAsync(string title, string message, string confirmText) =>
        ShowAsync(new ConfirmDialogViewModel(title, message, confirmText, canCancel: true));

    public Task ShowErrorAsync(string title, string message) =>
        ShowAsync(new ConfirmDialogViewModel(title, message, confirmText: "OK", canCancel: false));

    private static async Task<bool> ShowAsync(ConfirmDialogViewModel viewModel)
    {
        // Dialogs are modal to the main window: it stays disabled until the dialog closes
        var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (owner is null)
            return false;

        var dialog = new ConfirmDialog { DataContext = viewModel };

        // Closing with the window's X returns default(bool) = false, i.e. cancelled
        return await dialog.ShowDialog<bool>(owner);
    }
}
