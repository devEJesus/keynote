using Avalonia.Media;

namespace NetNote.Settings;

/// <summary>How much colour the content has: tags, callouts, highlights, covers.</summary>
public enum ContentStyle { Calm, Vivid }

/// <summary>
/// The named colours of content (the tags of a table, a callout's tint, text colours and highlights, covers).
/// Each tone has three colours: <c>Fill</c> (a soft tint to put under text), <c>Text</c> (ink that reads on that tint and on
/// the page) and <c>Strong</c> (a solid colour, for dots and covers). They are resources (<c>ToneBlueFill</c>...) that change
/// with light/dark and with the calm/vivid setting.
/// </summary>
public static class ContentTones
{
    /// <summary>Names as stored in documents (lower case) and shown to people.</summary>
    public static readonly IReadOnlyList<string> Names = ["gray", "brown", "orange", "yellow", "green", "blue", "purple", "pink", "red"];


    public static bool IsTone(string? name) => name is not null && Names.Contains(name);

    public static string Key(string tone, string part) => "Tone" + char.ToUpperInvariant(tone[0]) + tone[1..] + part;

    // Hue (degrees) and how much of the usual saturation a tone keeps
    private static (double Hue, double Saturation) Base(string tone) => tone switch
    {
        "gray" => (40, 0.12),
        "brown" => (22, 0.55),
        "orange" => (28, 1),
        "yellow" => (44, 1),
        "green" => (150, 1),
        "blue" => (212, 1),
        "purple" => (268, 1),
        "pink" => (330, 1),
        _ => (3, 1) // red
    };

    // (saturation, lightness) of fill, text and strong, by style and mode
    private static ((double S, double L) Fill, (double S, double L) Text, (double S, double L) Strong) Levels(ContentStyle style, bool dark) =>
        (style, dark) switch
        {
            (ContentStyle.Calm, false) => ((0.60, 0.935), (0.45, 0.31), (0.58, 0.56)),
            (ContentStyle.Vivid, false) => ((0.85, 0.87), (0.72, 0.26), (0.80, 0.50)),
            (ContentStyle.Calm, true) => ((0.30, 0.22), (0.50, 0.76), (0.50, 0.52)),
            _ => ((0.55, 0.27), (0.78, 0.80), (0.75, 0.58))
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
        }

        return colors;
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
