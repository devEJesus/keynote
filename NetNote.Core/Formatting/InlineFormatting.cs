namespace NetNote.Core.Formatting;

/// <summary>The result of a formatting shortcut: the new text and what to select in it.</summary>
public readonly record struct FormattedText(string Text, int SelectionStart, int SelectionEnd);

/// <summary>Ctrl+B and friends: wrap the selection in a marker, or unwrap it if it's already wrapped.</summary>
public static class InlineFormatting
{
    public const string Bold = "**";
    public const string Italic = "_"; // not "*": it would be ambiguous next to bold's "**"
    public const string Code = "`";
    public const string Strike = "~~";

    public static FormattedText Toggle(string text, int selectionStart, int selectionEnd, string marker)
    {
        var start = Math.Clamp(Math.Min(selectionStart, selectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(selectionStart, selectionEnd), 0, text.Length);
        var m = marker.Length;

        // Markers right around the selection: remove them
        if (start >= m && end + m <= text.Length
            && text.AsSpan(start - m, m).SequenceEqual(marker) && text.AsSpan(end, m).SequenceEqual(marker))
        {
            var unwrapped = text.Remove(end, m).Remove(start - m, m);
            return new FormattedText(unwrapped, start - m, end - m);
        }

        // The selection includes the markers: remove them
        if (end - start >= 2 * m
            && text.AsSpan(start, m).SequenceEqual(marker) && text.AsSpan(end - m, m).SequenceEqual(marker))
        {
            var unwrapped = text.Remove(end - m, m).Remove(start, m);
            return new FormattedText(unwrapped, start, end - 2 * m);
        }

        // Otherwise wrap; with nothing selected the caret lands between the markers, ready to type
        var wrapped = text.Insert(end, marker).Insert(start, marker);
        return new FormattedText(wrapped, start + m, end + m);
    }
}
