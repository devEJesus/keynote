using System.Globalization;

namespace NetNote.Core.Formulas;

/// <summary>What a table column holds, as far as it can be told from what its cells show.</summary>
public enum ColumnKind
{
    Text,
    Number,    // numbers, money, percentages: aligned right
    Checkbox,  // TRUE / FALSE: shown as a checkbox
    Date,      // 2027-01-15 (and with a time, or a range): shown as a date
    Tag        // a few words that repeat (a status, a subject): shown as coloured tags
}

/// <summary>
/// Works out the kind of each column from the cells' shown values, so a table can look like data (checkboxes, dates, tags)
/// without the person setting up column types. Nothing is stored: the text stays what it is, only its look changes.
/// </summary>
public static partial class ColumnKinds
{
    /// <summary>The tones tags take, by turn (see <see cref="ToneOf"/>).</summary>
    public static readonly IReadOnlyList<string> TagTones = ["blue", "green", "orange", "purple", "pink", "yellow", "red", "brown"];

    private const int MaxTagLength = 28;
    private const int MaxDistinctTags = 12;
    private const int MinRowsForTags = 3;

    /// <param name="shown">What every cell shows (formulas worked out); the first row is the header.</param>
    public static ColumnKind[] Detect(string[][] shown)
    {
        var columns = shown.Length == 0 ? 0 : shown.Max(r => r.Length);
        var kinds = new ColumnKind[columns];
        for (var c = 0; c < columns; c++)
        {
            var values = shown.Skip(1).Where(r => c < r.Length).Select(r => r[c].Trim()).Where(v => v.Length > 0).ToList();
            kinds[c] = KindOf(values, canBeTags: c > 0); // the first column names the rows: never tags
        }

        return kinds;
    }

    private static ColumnKind KindOf(List<string> values, bool canBeTags)
    {
        if (values.Count == 0)
            return ColumnKind.Text;
        if (values.All(IsCheck))
            return ColumnKind.Checkbox;
        if (values.All(v => DateLabel(v) is not null))
            return ColumnKind.Date;
        if (values.All(v => FormulaEngine.TryValue(v, out _)))
            return ColumnKind.Number;

        if (canBeTags && values.Count >= MinRowsForTags && values.All(IsTagText))
        {
            var distinct = values.Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (distinct * 2 <= values.Count && distinct <= MaxDistinctTags)
                return ColumnKind.Tag;
        }

        return ColumnKind.Text;
    }

    /// <summary>
    /// How much of the table's width each column should get, by what it holds: a checkbox needs little, the column that
    /// names the rows (the first) and long text need the most.
    /// </summary>
    public static double[] Weights(IReadOnlyList<ColumnKind> kinds) =>
        kinds.Select((kind, i) => kind switch
        {
            ColumnKind.Checkbox => 0.65,
            ColumnKind.Number => 0.9,
            ColumnKind.Tag => 1.15,
            ColumnKind.Date => 1.25,
            _ => i == 0 ? 2.2 : 1.8
        }).ToArray();

    /// <summary>
    /// The least width (in device-independent pixels, roughly) each column needs so its header's longest word and what it
    /// shows (a date chip, the longest tag) fit without breaking: a column narrower than this would wrap one letter per line.
    /// </summary>
    public static double[] MinWidths(string[][] shown, IReadOnlyList<ColumnKind> kinds)
    {
        const double perChar = 7.8, padding = 22, glyph = 22;
        var widths = new double[kinds.Count];
        for (var c = 0; c < kinds.Count; c++)
        {
            var header = shown.Length > 0 && c < shown[0].Length ? shown[0][c] : "";
            var longestWord = header.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length).DefaultIfEmpty(0).Max();
            var hasGlyph = kinds[c] is ColumnKind.Checkbox or ColumnKind.Date or ColumnKind.Tag;
            var forHeader = longestWord * perChar + padding + (hasGlyph ? glyph : 0);

            var data = shown.Skip(1).Where(r => c < r.Length).Select(r => r[c].Trim()).Where(v => v.Length > 0).ToList();
            var forData = kinds[c] switch
            {
                ColumnKind.Checkbox => 44.0,
                ColumnKind.Date => data.Any(v => v.Contains(':') || v.Contains('→')) ? 160 : 114,
                ColumnKind.Tag => Math.Min(170, data.Select(v => v.Length).DefaultIfEmpty(0).Max() * 7.2 + 34),
                ColumnKind.Number => Math.Min(150, Math.Max(56, data.Select(v => v.Length).DefaultIfEmpty(0).Max() * perChar + padding)),
                _ => Math.Max(64.0, LongestWord(data) * perChar + padding) // text: no word is broken in two
            };

            widths[c] = Math.Min(190, Math.Max(forHeader, forData));
        }

        return widths;
    }

    // The longest word a column shows, in characters (a link shows its name; a very long word, like an address, may break)
    private static int LongestWord(IEnumerable<string> values) =>
        values.SelectMany(v => LinkMarkdown().Replace(v, "$1").Split([' ', '\n', ','], StringSplitOptions.RemoveEmptyEntries))
            .Select(w => Math.Min(w.Length, 22))
            .DefaultIfEmpty(0).Max();

    [System.Text.RegularExpressions.GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial System.Text.RegularExpressions.Regex LinkMarkdown();

    public static bool IsCheck(string value) =>
        value.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || value.Equals("FALSE", StringComparison.OrdinalIgnoreCase);

    private static bool IsTagText(string value) =>
        value.Length <= MaxTagLength && !value.Contains('\n') && !value.Contains("](", StringComparison.Ordinal);

    /// <summary>The tone a tag with this text takes: always the same for the same text (any case), whatever the row order.</summary>
    public static string ToneOf(string value)
    {
        var hash = 2166136261u; // FNV-1a
        foreach (var c in value.Trim().ToLowerInvariant())
            hash = (hash ^ c) * 16777619u;
        return TagTones[(int)(hash % (uint)TagTones.Count)];
    }

    /// <summary>
    /// A date as shown in a cell: "2027-01-15" → "Jan 15, 2027"; with a time "2027-01-15 09:30" → "Jan 15, 2027 09:30";
    /// a range "a → b" shows both. Null when the text isn't a date (or dates).
    /// </summary>
    public static string? DateLabel(string value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var parts = value.Trim().Split(" → ");
        if (parts.Length > 2)
            return null;

        var labels = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (DateOnly.TryParseExact(part, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                labels.Add(date.ToString("MMM d, yyyy", culture));
            else if (DateTime.TryParseExact(part, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                labels.Add(at.ToString("MMM d, yyyy HH:mm", culture));
            else
                return null;
        }

        return string.Join(" → ", labels);
    }
}
