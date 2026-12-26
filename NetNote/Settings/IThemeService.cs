namespace NetNote.Settings;

/// <summary>Applies the appearance settings (theme, colours, editor font). Keeps Avalonia's Application out of the ViewModels.</summary>
public interface IThemeService
{
    void Apply(AppSettings settings);
}
