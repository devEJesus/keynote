using System.Text;
using System.Text.RegularExpressions;

namespace NetNote.Core.Formatting;

/// <summary>The result of a formatting shortcut: the new text and what to select in it.</summary>
public readonly record struct FormattedText(string Text, int SelectionStart, int SelectionEnd);

/// <summary>Ctrl+B and friends: wrap the selection in a marker, or unwrap it if it's already wrapped.</summary>
public static partial class InlineFormatting
{
    public const string Bold = "**";
    public const string Italic = "_"; // not "*": it would be ambiguous next to bold's "**"
    public const string Code = "`";
    public const string Strike = "~~";
    public const string UnderlineOpen = "<u>";
    public const string UnderlineClose = "</u>";

    public static FormattedText Toggle(string text, int selectionStart, int selectionEnd, string marker) =>
        Toggle(text, selectionStart, selectionEnd, marker, marker);

    /// <summary>The same with a different marker before and after (underline: "&lt;u&gt;" and "&lt;/u&gt;").</summary>
    public static FormattedText Toggle(string text, int selectionStart, int selectionEnd, string open, string close)
    {
        var start = Math.Clamp(Math.Min(selectionStart, selectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(selectionStart, selectionEnd), 0, text.Length);
        var o = open.Length;
        var c = close.Length;

        // Markers right around the selection: remove them
        if (start >= o && end + c <= text.Length
            && text.AsSpan(start - o, o).SequenceEqual(open) && text.AsSpan(end, c).SequenceEqual(close))
        {
            var unwrapped = text.Remove(end, c).Remove(start - o, o);
            return new FormattedText(unwrapped, start - o, end - o);
        }

        // The selection includes the markers: remove them
        if (end - start >= o + c
            && text.AsSpan(start, o).SequenceEqual(open) && text.AsSpan(end - c, c).SequenceEqual(close))
        {
            var unwrapped = text.Remove(end - c, c).Remove(start, o);
            return new FormattedText(unwrapped, start, end - o - c);
        }

        // Otherwise wrap; with nothing selected the caret lands between the markers, ready to type
        var wrapped = text.Insert(end, close).Insert(start, open);
        return new FormattedText(wrapped, start + o, end + o);
    }

    /// <summary>
    /// Colours the selected text (<paramref name="highlight"/> false) or highlights it (true) in a tone; null takes the colour off.
    /// Choosing the tone the whole selection already has takes it off too (like Bold). Colouring part of a coloured phrase splits
    /// that phrase; the tags are never left overlapping, so the text always reads back the same.
    /// </summary>
    public static FormattedText SetTone(string text, int selectionStart, int selectionEnd, bool highlight, string? tone)
    {
        var start = Math.Clamp(Math.Min(selectionStart, selectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(selectionStart, selectionEnd), 0, text.Length);
        if (start == end || (tone is not null && !ToneNames.IsTone(tone)))
            return new FormattedText(text, selectionStart, selectionEnd);

        var tag = highlight ? "mark" : "span";
        var other = highlight ? "span" : "mark";

        // The text without this kind of tags ("flat"), the tone of each of its characters, and where each one is in the raw text
        var flat = new StringBuilder();
        var tones = new List<string?>();
        var raw = new List<int>();

        void Take(int from, int to, string? toneOfThese)
        {
            for (var i = from; i < to; i++)
            {
                flat.Append(text[i]);
                tones.Add(toneOfThese);
                raw.Add(i);
            }
        }

        var position = 0;
        foreach (Match match in Wrapper(tag).Matches(text))
        {
            Take(position, match.Index, null);
            var inner = match.Groups["inner"];
            Take(inner.Index, inner.Index + inner.Length, match.Groups["tone"].Value);
            position = match.Index + match.Length;
        }

        Take(position, text.Length, null);

        // The selection in the flat text: the first character at or after each raw position
        int Flat(int rawPosition)
        {
            var index = raw.BinarySearch(rawPosition);
            return index >= 0 ? index : ~index;
        }

        var (from, to) = (Flat(start), Flat(end));

        // Tags of the other kind are walls: a wrapper never reaches across one, or the two kinds would overlap
        var flatText = flat.ToString();
        var wall = new bool[flatText.Length];
        foreach (Match match in OtherTag(other).Matches(flatText))
        {
            for (var i = match.Index; i < match.Index + match.Length; i++)
                wall[i] = true;
            if (from > match.Index && from < match.Index + match.Length)
                from = match.Index;
            if (to > match.Index && to < match.Index + match.Length)
                to = match.Index + match.Length;
        }

        if (from >= to)
            return new FormattedText(text, selectionStart, selectionEnd);

        // The same tone again: take it off
        var covered = Enumerable.Range(from, to - from).Where(i => !wall[i]).ToList();
        if (tone is not null && covered.Count > 0 && covered.All(i => tones[i] == tone))
            tone = null;
        foreach (var i in covered)
            tones[i] = tone;

        // Write it back: a wrapper around each run of characters with the same tone
        var result = new StringBuilder();
        int newStart = 0, newEnd = 0;
        var k = 0;
        while (k < flatText.Length)
        {
            var run = k;
            while (run < flatText.Length && !wall[run] && !wall[k] && tones[run] == tones[k])
                run++;
            if (run == k)
                run = k + 1; // a wall character: on its own

            var toned = !wall[k] ? tones[k] : null;
            if (toned is not null)
                result.Append($"<{tag} class=\"nn-{toned}\">");
            for (var i = k; i < run; i++)
            {
                if (i == from)
                    newStart = result.Length;
                result.Append(flatText[i]);
                if (i == to - 1)
                    newEnd = result.Length;
            }

            if (toned is not null)
                result.Append($"</{tag}>");
            k = run;
        }

        return new FormattedText(result.ToString(), newStart, newEnd);
    }

    private static Regex Wrapper(string tag) => tag == "mark" ? MarkWrapper() : SpanWrapper();

    private static Regex OtherTag(string tag) => tag == "mark" ? MarkTag() : SpanTag();

    [GeneratedRegex("<span class=\"nn-(?<tone>[a-z]+)\">(?<inner>.*?)</span>", RegexOptions.Singleline)]
    private static partial Regex SpanWrapper();

    [GeneratedRegex("<mark class=\"nn-(?<tone>[a-z]+)\">(?<inner>.*?)</mark>", RegexOptions.Singleline)]
    private static partial Regex MarkWrapper();

    // The tags a tone must not reach across: the other kind of tone tag, and underline's (its tags would overlap the tone's)
    [GeneratedRegex("</?(?:span( class=\"nn-[a-z]+\")?|u)>")]
    private static partial Regex SpanTag();

    [GeneratedRegex("</?(?:mark( class=\"nn-[a-z]+\")?|u)>")]
    private static partial Regex MarkTag();
}
