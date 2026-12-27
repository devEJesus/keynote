using NetNote.Core.Formatting;

namespace NetNote.Core.Models;

/// <summary>A kind of callout: an icon and a colour that go together.</summary>
public sealed record CalloutPreset(string Label, string Icon, string Tone);

public static class CalloutPresets
{
    public static readonly IReadOnlyList<CalloutPreset> All =
    [
        new("Tip", "\U0001F4A1", "yellow"),
        new("Info", "ℹ️", "blue"),
        new("Note", "\U0001F4CC", "gray"),
        new("Success", "✅", "green"),
        new("Warning", "⚠️", "orange"),
        new("Danger", "❗", "red")
    ];

    /// <summary>
    /// The tone a callout is shown in: the one chosen for it, or else the one that goes with its icon (so callouts made before
    /// colours, and ones imported from Notion, get one), or gray.
    /// </summary>
    public static string ToneFor(string? icon, string? tone) =>
        ToneNames.IsTone(tone) ? tone! : All.FirstOrDefault(p => p.Icon == icon)?.Tone ?? "gray";
}
