using Avalonia.Media;

namespace NetNote.Settings;

/// <summary>
/// The app's colours for a preset, an accent and light or dark: every key the views (and Fluent's controls)
/// look up. Plain data, worked out here so it can be tested; <see cref="ThemeService"/> puts it in the
/// application's resources, where {DynamicResource} picks it up.
/// </summary>
public static class ThemePalette
{
    /// <summary>Surfaces and text of one preset in light or dark.</summary>
    public sealed record Surfaces(
        string Page, string Sidebar, string Hover, string Selected, string Popup, string Soft,
        string Text, string TextSecondary, string TextTertiary, string Divider, string Stroke);

    public static Surfaces SurfacesOf(ThemePreset preset, bool dark) => (preset, dark) switch
    {
        (ThemePreset.Paper, false) => new("#FBF8F1", "#F3EEE3", "#EAE4D6", "#E3DCCB", "#FFFDF8", "#F2EDE2",
            "#3B342B", "#6F665A", "#A39A8C", "#E6DFD0", "#DCD4C3"),
        (ThemePreset.Paper, true) => new("#1E1B16", "#25211B", "#312C24", "#3A342B", "#2A2620", "#26221C",
            "#EDE6D8", "#B3AA9A", "#7D7466", "#39332A", "#4A4337"),
        (ThemePreset.Nord, false) => new("#F7F9FC", "#ECEFF4", "#E1E6EE", "#D8DEE9", "#FFFFFF", "#EEF1F6",
            "#2E3440", "#4C566A", "#8C96A8", "#DDE3EC", "#D0D7E2"),
        (ThemePreset.Nord, true) => new("#2E3440", "#2A2F3A", "#3B4252", "#434C5E", "#3B4252", "#353B48",
            "#ECEFF4", "#C0C8D6", "#8690A3", "#3B4252", "#4C566A"),
        (ThemePreset.HighContrast, false) => new("#FFFFFF", "#F2F2F2", "#E0E0E0", "#D0D0D0", "#FFFFFF", "#F0F0F0",
            "#000000", "#1F1F1F", "#4A4A4A", "#8A8A8A", "#5A5A5A"),
        (ThemePreset.HighContrast, true) => new("#000000", "#0A0A0A", "#262626", "#333333", "#111111", "#151515",
            "#FFFFFF", "#E6E6E6", "#B3B3B3", "#7A7A7A", "#A0A0A0"),
        (_, false) => new("#FFFFFF", "#F7F7F5", "#EDEDEB", "#E6E6E3", "#FFFFFF", "#F4F4F2",
            "#37352F", "#6F6E69", "#A3A29E", "#E9E9E7", "#E3E2E0"),
        (_, true) => new("#191919", "#202020", "#2C2C2C", "#333333", "#252525", "#222222",
            "#E6E6E4", "#A3A3A0", "#6E6E6B", "#2F2F2F", "#3A3A3A")
    };

    /// <summary>The accent in light mode (dark enough on white) and dark mode (light enough on black).</summary>
    public static (string Light, string Dark) AccentOf(AccentColor accent) => accent switch
    {
        AccentColor.Blue => ("#2563EB", "#60A5FA"),
        AccentColor.Green => ("#15803D", "#4ADE80"),
        AccentColor.Rose => ("#E11D48", "#FB7185"),
        AccentColor.Amber => ("#B45309", "#F59E0B"),
        AccentColor.Slate => ("#475569", "#94A3B8"),
        _ => ("#4F46E5", "#8B85F7")
    };

    /// <summary>Every colour, by resource key; brushes and colours both (see <see cref="IsColorKey"/>).</summary>
    public static IReadOnlyDictionary<string, Color> Build(ThemePreset preset, AccentColor accentColor, bool dark)
    {
        var s = SurfacesOf(preset, dark);
        var accent = Color.Parse(dark ? AccentOf(accentColor).Dark : AccentOf(accentColor).Light);
        var page = Color.Parse(s.Page);
        var hover = Mix(accent, dark ? Colors.White : Colors.Black, 0.1);
        var pressed = Mix(accent, dark ? Colors.Black : Colors.White, 0.15);
        var soft = Mix(page, accent, dark ? 0.22 : 0.1);

        var colors = new Dictionary<string, Color>
        {
            // Surfaces
            ["PageBackgroundBrush"] = page,
            ["SidebarBackgroundBrush"] = Color.Parse(s.Sidebar),
            ["HoverFillBrush"] = Color.Parse(s.Hover),
            ["SelectedFillBrush"] = Color.Parse(s.Selected),
            ["PopupBackgroundBrush"] = Color.Parse(s.Popup),
            ["SoftFillBrush"] = Color.Parse(s.Soft),

            // Fluent's own keys, so its controls match
            ["TextFillColorPrimaryBrush"] = Color.Parse(s.Text),
            ["TextFillColorSecondaryBrush"] = Color.Parse(s.TextSecondary),
            ["TextFillColorTertiaryBrush"] = Color.Parse(s.TextTertiary),
            ["SolidBackgroundFillColorBaseBrush"] = page,
            ["SolidBackgroundFillColorSecondaryBrush"] = Color.Parse(s.Sidebar),
            ["SubtleFillColorSecondaryBrush"] = Color.Parse(s.Soft),
            ["SubtleFillColorTertiaryBrush"] = Color.Parse(s.Hover),
            ["DividerStrokeColorDefaultBrush"] = Color.Parse(s.Divider),
            ["ControlStrokeColorDefaultBrush"] = Color.Parse(s.Stroke),
            ["TreeViewItemBackgroundSelected"] = Color.Parse(s.Selected),
            ["TreeViewItemBackgroundSelectedPointerOver"] = Color.Parse(s.Hover),
            ["TreeViewItemBackgroundSelectedPressed"] = Color.Parse(s.Hover),

            // The accent
            ["AccentColor"] = accent,
            ["AccentBrush"] = accent,
            ["AccentSoftBrush"] = soft,
            ["AccentTextFillColorPrimaryBrush"] = accent,
            ["AccentFillColorDefaultBrush"] = accent,
            ["AccentFillColorSecondaryBrush"] = hover,
            ["AccentFillColorTertiaryBrush"] = pressed,
            ["SystemAccentColor"] = accent,
            ["SystemAccentColorDark1"] = Mix(accent, Colors.Black, 0.15),
            ["SystemAccentColorDark2"] = Mix(accent, Colors.Black, 0.3),
            ["SystemAccentColorDark3"] = Mix(accent, Colors.Black, 0.45),
            ["SystemAccentColorLight1"] = Mix(accent, Colors.White, 0.15),
            ["SystemAccentColorLight2"] = Mix(accent, Colors.White, 0.3),
            ["SystemAccentColorLight3"] = Mix(accent, Colors.White, 0.45),
            ["CheckBoxCheckBackgroundFillChecked"] = accent,
            ["CheckBoxCheckBackgroundFillCheckedPointerOver"] = hover,
            ["CheckBoxCheckBackgroundFillCheckedPressed"] = pressed,
            ["CheckBoxCheckBackgroundStrokeChecked"] = accent,
            ["CheckBoxCheckBackgroundStrokeCheckedPointerOver"] = hover,
            ["CheckBoxCheckBackgroundStrokeCheckedPressed"] = pressed,
            ["TreeViewItemSelectionIndicatorFill"] = accent,
            ["ListViewItemSelectionIndicatorFill"] = accent,
            ["TextControlBorderBrushFocused"] = accent,
            ["TextControlElevationBorderBrushFocused"] = accent,
            ["SliderTrackValueFill"] = accent,
            ["SliderTrackValueFillPointerOver"] = hover,
            ["SliderTrackValueFillPressed"] = pressed,
            ["SliderThumbBackground"] = accent,
            ["SliderThumbBackgroundPointerOver"] = hover,
            ["SliderThumbBackgroundPressed"] = pressed,
            ["CodeKeywordBrush"] = accent
        };
        return colors;
    }

    /// <summary>Keys that hold a Color (the rest hold a brush of that colour).</summary>
    public static bool IsColorKey(string key) => key is "AccentColor" || key.StartsWith("SystemAccentColor", StringComparison.Ordinal);

    /// <summary>Blends <paramref name="a"/> towards <paramref name="b"/>: 0 = a, 1 = b.</summary>
    public static Color Mix(Color a, Color b, double amount)
    {
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * amount);
        return Color.FromRgb(Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
    }

    /// <summary>The editor's sizes for a body text size: headings and code keep their proportions.</summary>
    public static (double Body, double H1, double H2, double H3, double Code, double LineMinHeight) EditorSizes(double body) =>
        (body, Math.Round(body * 28 / 15), Math.Round(body * 22 / 15), Math.Round(body * 18 / 15), Math.Round(body * 13 / 15, 1),
            Math.Round(body * 28 / 15));

    public static string FontFamilyOf(EditorFont font) => font switch
    {
        EditorFont.Serif => "Georgia, Cambria, Times New Roman, serif",
        EditorFont.Mono => "Cascadia Mono, Consolas, monospace",
        _ => "Inter, Segoe UI, sans-serif"
    };

    public static double MaxWidthOf(PageWidth width) => width switch
    {
        PageWidth.Narrow => 620,
        PageWidth.Wide => 980,
        PageWidth.Full => double.PositiveInfinity,
        _ => 740
    };
}
