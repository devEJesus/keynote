namespace NetNote.Core.Formatting;

/// <summary>
/// The names of the colour tones documents can use (text colour, highlight, callouts, tags). The colours themselves belong to the
/// theme (the app turns a name into light/dark and calm/vivid colours); documents only keep the name.
/// </summary>
public static class ToneNames
{
    public static readonly IReadOnlyList<string> All = ["gray", "brown", "orange", "yellow", "green", "blue", "purple", "pink", "red"];

    public static bool IsTone(string? name) => name is not null && All.Contains(name);
}
