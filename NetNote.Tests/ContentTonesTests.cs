using Avalonia.Media;
using NetNote.Settings;

namespace NetNote.Tests;

public class ContentTonesTests
{
    public static IEnumerable<object[]> Modes() =>
        from style in Enum.GetValues<ContentStyle>() from dark in new[] { false, true } select new object[] { style, dark };

    [Theory]
    [MemberData(nameof(Modes))]
    public void EveryTone_HasFillTextAndStrong(ContentStyle style, bool dark)
    {
        var colors = ContentTones.Build(style, dark);
        foreach (var tone in ContentTones.Names)
            foreach (var part in new[] { "Fill", "Text", "Strong", "Ink", "Mark" })
                Assert.True(colors.ContainsKey(ContentTones.Key(tone, part)), $"{tone} {part}");
        Assert.Equal(ContentTones.Names.Count * 5, colors.Count);
    }

    // The text of a tone has to read on its own tint (tags, highlights): WCAG AA for normal text is 4.5
    [Theory]
    [MemberData(nameof(Modes))]
    public void TheText_ReadsOnItsFill(ContentStyle style, bool dark)
    {
        var colors = ContentTones.Build(style, dark);
        foreach (var tone in ContentTones.Names)
        {
            var ratio = Contrast(colors[ContentTones.Key(tone, "Text")], colors[ContentTones.Key(tone, "Fill")]);
            Assert.True(ratio >= 4.5, $"{tone} ({style}, dark={dark}): {ratio:0.0}");
        }
    }

    // Coloured text sits on the page, highlighted text is the page's own ink on the highlight: both have to be readable,
    // whichever theme preset is in use
    [Theory]
    [MemberData(nameof(Modes))]
    public void ColouredText_ReadsOnThePage_AndNormalTextReadsOnAHighlight(ContentStyle style, bool dark)
    {
        var colors = ContentTones.Build(style, dark);
        foreach (var preset in Enum.GetValues<ThemePreset>())
        {
            var page = ThemePalette.Build(preset, AccentColor.Indigo, dark);
            foreach (var tone in ContentTones.Names)
            {
                var ink = Contrast(colors[ContentTones.Key(tone, "Ink")], page["PageBackgroundBrush"]);
                var onMark = Contrast(page["TextFillColorPrimaryBrush"], colors[ContentTones.Key(tone, "Mark")]);
                Assert.True(ink >= 4.0, $"{tone} ink on {preset} ({style}, dark={dark}): {ink:0.0}");
                Assert.True(onMark >= 4.5, $"{tone} highlight on {preset} ({style}, dark={dark}): {onMark:0.0}");
            }
        }
    }

    [Fact]
    public void Vivid_IsMoreSaturatedThanCalm()
    {
        var calm = ContentTones.Build(ContentStyle.Calm, dark: false)[ContentTones.Key("blue", "Fill")];
        var vivid = ContentTones.Build(ContentStyle.Vivid, dark: false)[ContentTones.Key("blue", "Fill")];
        Assert.True(Spread(vivid) > Spread(calm));
    }

    [Fact]
    public void Tones_AreDistinguishable_FromEachOther()
    {
        var colors = ContentTones.Build(ContentStyle.Calm, dark: false);
        var fills = ContentTones.Names.Select(t => colors[ContentTones.Key(t, "Fill")]).ToList();
        Assert.Equal(fills.Count, fills.Distinct().Count());
    }

    [Theory]
    [InlineData(0, 1, 0.5, 255, 0, 0)]
    [InlineData(120, 1, 0.5, 0, 255, 0)]
    [InlineData(240, 1, 0.5, 0, 0, 255)]
    [InlineData(0, 0, 1, 255, 255, 255)]
    public void FromHsl(double h, double s, double l, int r, int g, int b) =>
        Assert.Equal(Color.FromRgb((byte)r, (byte)g, (byte)b), ContentTones.FromHsl(h, s, l));

    private static int Spread(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));

    private static double Contrast(Color a, Color b)
    {
        var (hi, lo) = (Luminance(a), Luminance(b));
        if (hi < lo)
            (hi, lo) = (lo, hi);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
}
