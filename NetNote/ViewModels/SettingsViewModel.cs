using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Services;
using NetNote.Dialogs;
using NetNote.Settings;

namespace NetNote.ViewModels;

/// <summary>The settings menu at the bottom of the sidebar: theme, export, backups.</summary>
public partial class SettingsViewModel : ViewModelBase
{
    private readonly ISettingsStore _settings;
    private readonly IThemeService _theme;
    private readonly ExportService _export;
    private readonly BackupService _backup;
    private readonly IDialogService _dialogs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystemTheme), nameof(IsLightTheme), nameof(IsDarkTheme))]
    public partial AppTheme Theme { get; private set; }

    // For the menu's check marks
    public bool IsSystemTheme => Theme == AppTheme.System;
    public bool IsLightTheme => Theme == AppTheme.Light;
    public bool IsDarkTheme => Theme == AppTheme.Dark;

    public SettingsViewModel(
        ISettingsStore settings, IThemeService theme, ExportService export, BackupService backup, IDialogService dialogs)
    {
        _settings = settings;
        _theme = theme;
        _export = export;
        _backup = backup;
        _dialogs = dialogs;
        Theme = settings.Current.Theme;
    }

    [RelayCommand]
    private async Task SetThemeAsync(AppTheme theme)
    {
        Theme = theme;
        _theme.Apply(theme); // switch right away; saving happens after
        await Task.Run(() => _settings.SaveAsync(_settings.Current with { Theme = theme }));
    }

    // ---------- Export and backups ----------

    [RelayCommand]
    private async Task ExportAllAsync()
    {
        await SaveOpenPageAsync();
        await ExportFlow.RunAsync(_export, _dialogs, pageId: null);
    }

    /// <summary>Saves the open page's pending edits before exporting (set by the main window).</summary>
    public Func<Task> SaveOpenPageAsync { get; set; } = () => Task.CompletedTask;

    /// <summary>A backup on top of the automatic daily one, e.g. before a big reorganisation.</summary>
    [RelayCommand]
    private async Task BackUpNowAsync()
    {
        await Task.Run(() => _backup.BackUpNowAsync());
        await _dialogs.OpenFolderAsync(_backup.Folder);
    }

    [RelayCommand]
    private Task OpenBackupsFolderAsync()
    {
        Directory.CreateDirectory(_backup.Folder); // before the first backup it doesn't exist yet
        return _dialogs.OpenFolderAsync(_backup.Folder);
    }
}
