using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using NetNote.ViewModels;
using NetNote.Views;

namespace NetNote.Dialogs;

public sealed class DialogService : IDialogService
{
    public Task<bool> ConfirmAsync(string title, string message, string confirmText) =>
        ShowAsync(new ConfirmDialogViewModel(title, message, confirmText, canCancel: true));

    public async Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> choices)
    {
        if (MainWindow is not { } owner)
            return -1;

        var dialog = new ChoiceDialog { DataContext = new ChoiceDialogViewModel(title, message, choices) };
        return await dialog.ShowDialog<int?>(owner) ?? -1; // the X and Esc give no answer
    }

    public Task ShowErrorAsync(string title, string message) =>
        ShowAsync(new ConfirmDialogViewModel(title, message, confirmText: "OK", canCancel: false));

    public async Task<string?> PickImageAsync()
    {
        if (MainWindow is not { } owner)
            return null;

        // The OS file dialog, through Avalonia's storage provider
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose an image",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.ImageAll]
        });

        // TryGetLocalPath: null for files that aren't on the local disk (can't be copied by path)
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFileAsync(string title, string kindName, string pattern)
    {
        if (MainWindow is not { } owner)
            return null;

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(kindName) { Patterns = [pattern] }]
        });

        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedName, string kindName, string pattern)
    {
        if (MainWindow is not { } owner)
            return null;

        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = Path.GetExtension(pattern),
            FileTypeChoices = [new FilePickerFileType(kindName) { Patterns = [pattern] }]
        });

        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        if (MainWindow is not { } owner)
            return null;

        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });

        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task OpenUrlAsync(Uri url)
    {
        if (MainWindow is { } owner)
            await owner.Launcher.LaunchUriAsync(url);
    }

    public async Task OpenFolderAsync(string path)
    {
        if (MainWindow is { } owner)
            await owner.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));
    }

    private static Window? MainWindow =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    private static async Task<bool> ShowAsync(ConfirmDialogViewModel viewModel)
    {
        // Dialogs are modal to the main window: it stays disabled until the dialog closes
        if (MainWindow is not { } owner)
            return false;

        var dialog = new ConfirmDialog { DataContext = viewModel };

        // Closing with the window's X returns default(bool) = false, i.e. cancelled
        return await dialog.ShowDialog<bool>(owner);
    }
}
