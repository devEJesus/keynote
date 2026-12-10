using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Settings;

namespace NetNote.ViewModels;

/// <summary>The settings menu at the bottom of the sidebar (for now: the theme).</summary>
public partial class SettingsViewModel : ViewModelBase
{
    private readonly ISettingsStore _settings;
    private readonly IThemeService _theme;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystemTheme), nameof(IsLightTheme), nameof(IsDarkTheme))]
    public partial AppTheme Theme { get; private set; }

    // For the menu's check marks
    public bool IsSystemTheme => Theme == AppTheme.System;
    public bool IsLightTheme => Theme == AppTheme.Light;
    public bool IsDarkTheme => Theme == AppTheme.Dark;

    public SettingsViewModel(ISettingsStore settings, IThemeService theme)
    {
        _settings = settings;
        _theme = theme;
        Theme = settings.Current.Theme;
    }

    [RelayCommand]
    private async Task SetThemeAsync(AppTheme theme)
    {
        Theme = theme;
        _theme.Apply(theme); // switch right away; saving happens after
        await Task.Run(() => _settings.SaveAsync(_settings.Current with { Theme = theme }));
    }
}
