using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using NetNote.ViewModels;
using NetNote.Views;

namespace NetNote.Dialogs;

public sealed class DialogService : IDialogService
{
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        // Dialogs are modal to the main window: it stays disabled until the dialog closes
        var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (owner is null)
            return false;

        var dialog = new ConfirmDialog
        {
            DataContext = new ConfirmDialogViewModel(title, message, confirmText)
        };

        // Closing with the window's X returns default(bool) = false, i.e. cancelled
        return await dialog.ShowDialog<bool>(owner);
    }
}
