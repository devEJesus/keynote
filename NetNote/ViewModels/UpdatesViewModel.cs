using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Dialogs;
using NetNote.Updates;

namespace NetNote.ViewModels;

/// <summary>
/// New versions: checked in the background at startup and downloaded; then a "Restart to update" bar shows in
/// the sidebar. Ignored, the update is installed when the app closes.
/// </summary>
public partial class UpdatesViewModel(IUpdateService updates, IDialogService dialogs) : ViewModelBase
{
    /// <summary>Saves pending edits before the app restarts; set by the main window.</summary>
    public Func<Task> SaveAllAsync { get; set; } = () => Task.CompletedTask;

    /// <summary>The downloaded version, ready to install; null while there's none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateReady))]
    public partial string? ReadyVersion { get; private set; }

    public bool IsUpdateReady => ReadyVersion is not null;

    public string VersionText => updates.CurrentVersion is { } version ? $"NetNote {version}" : "NetNote (not installed)";

    /// <summary>At startup, quietly. From the menu (<paramref name="tellResult"/>), it says what it found.</summary>
    [RelayCommand]
    private async Task CheckAsync(bool tellResult)
    {
        ReadyVersion = await Task.Run(updates.DownloadNewerVersionAsync);

        if (tellResult && ReadyVersion is null)
            await dialogs.ShowErrorAsync("Updates", updates.CurrentVersion is null
                ? "This copy of NetNote isn't installed (it runs from a build folder), so it can't update itself."
                : $"{VersionText} is the newest version.");
    }

    [RelayCommand]
    private async Task RestartAsync()
    {
        await SaveAllAsync();
        updates.InstallAndRestart();
    }

    /// <summary>The app is closing: a downloaded update is installed after it has closed.</summary>
    public void OnAppClosing()
    {
        if (IsUpdateReady)
            updates.InstallOnExit();
    }
}
