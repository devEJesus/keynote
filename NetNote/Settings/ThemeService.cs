using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace NetNote.Settings;

/// <summary>
/// Applies the appearance settings to the running app: light/dark, the preset's colours, the accent,
/// and the editor's font, text size and page width. Everything that uses {DynamicResource} updates at once.
/// </summary>
public sealed class ThemeService : IThemeService
{
    // Ours, added after Theme/Palette.axaml so its keys win; replaced on every change
    private ResourceDictionary? _applied;

    public void Apply(AppSettings settings)
    {
        var app = Application.Current!;
        app.RequestedThemeVariant = settings.Theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default // follow the system
        };

        var resources = new ResourceDictionary();
        resources.ThemeDictionaries[ThemeVariant.Light] = Colors(settings, dark: false);
        resources.ThemeDictionaries[ThemeVariant.Dark] = Colors(settings, dark: true);

        // The editor: the same in light and dark
        var sizes = ThemePalette.EditorSizes(Math.Clamp(settings.TextSize, AppSettings.MinTextSize, AppSettings.MaxTextSize));
        resources["EditorFontSize"] = sizes.Body;
        resources["EditorH1Size"] = sizes.H1;
        resources["EditorH2Size"] = sizes.H2;
        resources["EditorH3Size"] = sizes.H3;
        resources["EditorCodeSize"] = sizes.Code;
        resources["EditorLineMinHeight"] = sizes.LineMinHeight;
        resources["EditorFontFamily"] = settings.Font == EditorFont.Sans
            ? FontFamily.Default // the app's own font (Inter)
            : new FontFamily(ThemePalette.FontFamilyOf(settings.Font));
        resources["PageMaxWidth"] = ThemePalette.MaxWidthOf(settings.Width);

        var merged = app.Resources.MergedDictionaries;
        if (_applied is not null)
            merged.Remove(_applied);
        merged.Add(resources);
        _applied = resources;
    }

    private static ResourceDictionary Colors(AppSettings settings, bool dark)
    {
        var dictionary = new ResourceDictionary();
        foreach (var (key, color) in ThemePalette.Build(settings.Preset, settings.Accent, dark))
            dictionary[key] = ThemePalette.IsColorKey(key) ? color : new SolidColorBrush(color);
        foreach (var (key, color) in ContentTones.Build(settings.Content, dark))
            dictionary[key] = new SolidColorBrush(color);
        foreach (var (key, brush) in CoverBrushes.Build(settings.Content, dark))
            dictionary[key] = brush;
        return dictionary;
    }
}
