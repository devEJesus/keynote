namespace NetNote.Core.Models;

/// <summary>
/// Extra data that only some block types use. Stored as one JSON object per block,
/// so adding a field for a new block type doesn't need a database migration.
/// Which fields a type keeps is decided by BlockService.
/// </summary>
public sealed record BlockProps
{
    public static readonly BlockProps Empty = new();

    /// <summary>Todo: whether the item is done.</summary>
    public bool? Checked { get; init; }

    /// <summary>Heading: 1 (largest) to 3.</summary>
    public int? Level { get; init; }

    /// <summary>Image: stored file name (see IFileStore).</summary>
    public string? Source { get; init; }

    /// <summary>Table: cell texts, row by row. The first row is the header. Every row has the same length.</summary>
    public string[][]? Rows { get; init; }

    /// <summary>Code: the language, for highlighting ("csharp", "python"...); null = plain text.</summary>
    public string? Language { get; init; }

    /// <summary>To-do: when it's due ("2027-01-15"); null = no date.</summary>
    public string? Due { get; init; }

    /// <summary>Callout: its emoji.</summary>
    public string? Icon { get; init; }

    /// <summary>Callout: its colour (a name from ToneNames); null = the one that goes with its icon (see CalloutPresets).</summary>
    public string? Tone { get; init; }

    /// <summary>Toggle: true while its nested blocks are hidden.</summary>
    public bool? Collapsed { get; init; }

    /// <summary>Table: how the width is shared by the columns (each one's share of the whole), set by dragging; null = automatic.</summary>
    public double[]? Widths { get; init; }

    // Records compare arrays by reference (two identical tables would count as "different"),
    // so equality is written out to compare the cell texts.
    public bool Equals(BlockProps? other) =>
        other is not null
        && Checked == other.Checked
        && Level == other.Level
        && Source == other.Source
        && Icon == other.Icon
        && Tone == other.Tone
        && Collapsed == other.Collapsed
        && Language == other.Language
        && Due == other.Due
        && RowsEqual(Rows, other.Rows)
        && (Widths is null ? other.Widths is null : other.Widths is not null && Widths.AsSpan().SequenceEqual(other.Widths));

    public override int GetHashCode() => HashCode.Combine(HashCode.Combine(Checked, Level, Source, Icon), Collapsed, Language, Due, Rows?.Length, Tone, Widths?.Length);

    private static bool RowsEqual(string[][]? a, string[][]? b)
    {
        if (a is null || b is null)
            return a is null && b is null;

        return a.Length == b.Length && a.Zip(b).All(pair => pair.First.AsSpan().SequenceEqual(pair.Second));
    }
}
