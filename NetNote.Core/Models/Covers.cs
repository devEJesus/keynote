namespace NetNote.Core.Models;

/// <summary>A cover that is a gradient between two colour tones (see ToneNames): a name for it, and its two ends.</summary>
public sealed record CoverPreset(string Name, string From, string To);

/// <summary>
/// A page's cover: the banner over its title. It is kept as one text: <c>gradient:sunrise</c> (one of <see cref="Presets"/>) or
/// <c>image:&lt;stored file&gt;</c> (a picture, stored like an image block's). Null = no cover.
/// </summary>
public static class Covers
{
    public const string GradientPrefix = "gradient:";
    public const string ImagePrefix = "image:";

    public static readonly IReadOnlyList<CoverPreset> Presets =
    [
        new("indigo", "blue", "purple"),
        new("sunrise", "orange", "pink"),
        new("ocean", "blue", "green"),
        new("forest", "green", "yellow"),
        new("dusk", "purple", "pink"),
        new("rose", "pink", "red"),
        new("peach", "yellow", "orange"),
        new("slate", "gray", "blue"),
        new("mint", "green", "blue"),
        new("sand", "brown", "yellow")
    ];

    public static string Gradient(string name) => GradientPrefix + name;

    public static string Image(string storedName) => ImagePrefix + storedName;

    /// <summary>The preset a cover names, or null (not a gradient, or one that doesn't exist).</summary>
    public static CoverPreset? PresetOf(string? cover) =>
        cover is not null && cover.StartsWith(GradientPrefix, StringComparison.Ordinal)
            ? Presets.FirstOrDefault(p => p.Name == cover[GradientPrefix.Length..])
            : null;

    /// <summary>The stored file of an image cover, or null.</summary>
    public static string? ImageOf(string? cover) =>
        cover is not null && cover.StartsWith(ImagePrefix, StringComparison.Ordinal) && cover.Length > ImagePrefix.Length
            ? cover[ImagePrefix.Length..]
            : null;

    /// <summary>True for a cover the app can show: a known gradient, or an image file name (no folders in it).</summary>
    public static bool IsValid(string? cover) =>
        PresetOf(cover) is not null
        || (ImageOf(cover) is { } file && file.IndexOfAny(['/', '\\', ':']) < 0 && !file.Contains(".."));
}
