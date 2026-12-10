using Avalonia;
using Avalonia.Styling;

namespace NetNote.Settings;

public sealed class ThemeService : IThemeService
{
    // Every {DynamicResource} brush (Fluent2's colors) updates by itself when this changes
    public void Apply(AppTheme theme) => Application.Current!.RequestedThemeVariant = theme switch
    {
        AppTheme.Light => ThemeVariant.Light,
        AppTheme.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default // follow the system
    };
}
