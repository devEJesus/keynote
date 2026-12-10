namespace NetNote.Settings;

/// <summary>Switches the app between light and dark. Keeps Avalonia's Application out of the ViewModels.</summary>
public interface IThemeService
{
    void Apply(AppTheme theme);
}
