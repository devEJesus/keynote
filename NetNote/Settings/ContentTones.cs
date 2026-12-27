using Avalonia.Media;

namespace NetNote.Settings;

/// <summary>How much colour the content has: tags, callouts, highlights, covers.</summary>
public enum ContentStyle { Calm, Vivid }

/// <summary>
/// The named colours of content (the tags of a table, a callout's tint, text colours and highlights, covers).
/// Each tone has five colours: <c>Fill</c> (a soft tint to put under text), <c>Text</c> (ink that reads on that tint),
/// <c>Strong</c> (a solid colour, for dots and covers), <c>Ink</c> (coloured text on the page) and <c>Mark</c> (the background
/// of highlighted text). They are resources (<c>ToneBlueFill</c>...) that change
/// with light/dark and with the calm/vivid setting.
/// </summary>
public static class ContentTones
{
    /// <summary>Names as stored in documents (lower case) and shown to people.</summary>
    public static readonly IReadOnlyList<string> Names = NetNote.Core.Formatting.ToneNames.All;

    public static bool IsTone(string? name) => NetNote.Core.Formatting.ToneNames.IsTone(name);

    public static string Key(string tone, string part) => "Tone" + char.ToUpperInvariant(tone[0]) + tone[1..] + part;

    // Hue (degrees) and how much of the usual saturation a tone keeps
    private static (double Hue, double Saturation) Base(string tone) => tone switch
    {
        "gray" => (40, 0.12),
        "brown" => (22, 0.55),
        "orange" => (20, 1),
        "yellow" => (50, 1),
        "green" => (150, 1),
        "blue" => (212, 1),
        "purple" => (268, 1),
        "pink" => (330, 1),
        _ => (3, 1) // red
    };

    // (saturation, lightness) of each part, by style and mode:
    //   Fill: a soft tint under text (tags, callouts); Text: ink that reads on that tint; Strong: a solid colour (dots, covers);
    //   Ink: coloured text on the page itself; Mark: the background of highlighted text (stronger than Fill, so it shows)
    private sealed record Parts((double S, double L) Fill, (double S, double L) Text, (double S, double L) Strong,
        (double S, double L) Ink, (double S, double L) Mark);

    private static Parts Levels(ContentStyle style, bool dark) => (style, dark) switch
    {
        (ContentStyle.Calm, false) => new Parts((0.60, 0.935), (0.45, 0.31), (0.58, 0.56), (0.62, 0.40), (0.78, 0.86)),
        (ContentStyle.Vivid, false) => new Parts((0.85, 0.87), (0.72, 0.26), (0.80, 0.50), (0.85, 0.36), (0.95, 0.76)),
        (ContentStyle.Calm, true) => new Parts((0.30, 0.22), (0.50, 0.76), (0.50, 0.52), (0.65, 0.68), (0.40, 0.30)),
        _ => new Parts((0.55, 0.27), (0.78, 0.80), (0.75, 0.58), (0.85, 0.68), (0.65, 0.38))
    };

    /// <summary>Every tone colour for a style in light or dark, by resource key (<see cref="Key"/>).</summary>
    public static IReadOnlyDictionary<string, Color> Build(ContentStyle style, bool dark)
    {
        var levels = Levels(style, dark);
        var colors = new Dictionary<string, Color>();
        foreach (var tone in Names)
        {
            var (hue, keep) = Base(tone);
            colors[Key(tone, "Fill")] = FromHsl(hue, levels.Fill.S * keep, levels.Fill.L);
            colors[Key(tone, "Text")] = FromHsl(hue, levels.Text.S * keep, levels.Text.L);
            colors[Key(tone, "Strong")] = FromHsl(hue, levels.Strong.S * keep, levels.Strong.L);
            // Coloured text has to read on the page and normal text on a highlight, on every theme preset: a bright hue
            // (green, yellow) looks lighter than its lightness says, so the shade is nudged until the contrast is there
            colors[Key(tone, "Ink")] = Fit(hue, levels.Ink.S * keep, levels.Ink.L, lighten: dark,
                ok: c => Contrast(c, dark ? DarkestPageToRead : LightestPageToRead) >= InkContrast);
            colors[Key(tone, "Mark")] = Fit(hue, levels.Mark.S * keep, levels.Mark.L, lighten: !dark,
                ok: c => Contrast(dark ? WeakestTextOnDark : WeakestTextOnLight, c) >= MarkContrast);
        }

        return colors;
    }

    // The pages and text colours that make reading hardest, over all the theme presets (see ThemePalette): the page that is
    // nearest to the colour of text, and the text nearest to the colour of the page
    private static readonly Color LightestPageToRead = Color.Parse("#FBF8F1");   // Paper, light
    private static readonly Color DarkestPageToRead = Color.Parse("#2E3440");    // Nord, dark
    private static readonly Color WeakestTextOnLight = Color.Parse("#3B342B");   // Paper's text
    private static readonly Color WeakestTextOnDark = Color.Parse("#E6E6E4");    // the default dark text
    private const double InkContrast = 4.3;
    private const double MarkContrast = 4.8;

    // The preferred lightness, moved a step at a time (lighter or darker) until the colour is acceptable
    private static Color Fit(double hue, double saturation, double lightness, bool lighten, Func<Color, bool> ok)
    {
        for (var i = 0; i < 100; i++)
        {
            var color = FromHsl(hue, saturation, Math.Clamp(lightness, 0, 1));
            if (ok(color))
                return color;
            lightness += lighten ? 0.01 : -0.01;
        }

        return FromHsl(hue, saturation, Math.Clamp(lightness, 0, 1));
    }

    /// <summary>The WCAG contrast ratio of two colours (1 to 21).</summary>
    public static double Contrast(Color a, Color b)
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

    /// <summary>Hue 0-360, saturation and lightness 0-1.</summary>
    public static Color FromHsl(double hue, double saturation, double lightness)
    {
        var c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = lightness - c / 2;
        var (r, g, b) = (hue % 360) switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };
        byte Channel(double v) => (byte)Math.Round(Math.Clamp(v + m, 0, 1) * 255);
        return Color.FromRgb(Channel(r), Channel(g), Channel(b));
    }
}
