using Avalonia.Media;
using NetNote.Settings;

namespace NetNote.Tests;

public class ThemePaletteTests
{
    [Fact]
    public void EveryPresetAndAccent_DefinesTheSameKeys_InLightAndDark()
    {
        var keys = ThemePalette.Build(ThemePreset.Default, AccentColor.Indigo, dark: false).Keys.Order().ToList();
        foreach (var preset in Enum.GetValues<ThemePreset>())
            foreach (var accent in Enum.GetValues<AccentColor>())
                foreach (var dark in new[] { false, true })
                    Assert.Equal(keys, ThemePalette.Build(preset, accent, dark).Keys.Order());
    }

    [Fact]
    public void TheAccent_ColoursCheckboxesSelectionAndFocus()
    {
        var colors = ThemePalette.Build(ThemePreset.Paper, AccentColor.Rose, dark: false);
        var rose = Color.Parse("#E11D48");
        Assert.All(["AccentBrush", "CheckBoxCheckBackgroundFillChecked", "TreeViewItemSelectionIndicatorFill", "TextControlBorderBrushFocused"],
            key => Assert.Equal(rose, colors[key]));
        Assert.Equal(Color.Parse("#FBF8F1"), colors["PageBackgroundBrush"]); // Paper's page
    }

    [Fact]
    public void DarkMode_HasDarkPages_AndLightText()
    {
        foreach (var preset in Enum.GetValues<ThemePreset>())
        {
            var colors = ThemePalette.Build(preset, AccentColor.Indigo, dark: true);
            Assert.True(Luminance(colors["PageBackgroundBrush"]) < 0.25, $"{preset} page");
            Assert.True(Luminance(colors["TextFillColorPrimaryBrush"]) > 0.75, $"{preset} text");
        }
    }

    [Fact]
    public void Mix_BlendsBetweenTwoColours()
    {
        Assert.Equal(Colors.Black, ThemePalette.Mix(Colors.Black, Colors.White, 0));
        Assert.Equal(Color.FromRgb(128, 128, 128), ThemePalette.Mix(Colors.Black, Colors.White, 0.5));
    }

    [Fact]
    public void EditorSizes_KeepTheirProportions()
    {
        Assert.Equal((15, 28, 22, 18, 13, 28), ThemePalette.EditorSizes(15));
        var big = ThemePalette.EditorSizes(20);
        Assert.True(big.H1 > big.H2 && big.H2 > big.H3 && big.H3 > big.Body && big.Body > big.Code);
    }

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
}
