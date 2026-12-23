using System.Text;

namespace NetNote.Core.Formatting;

[Flags]
public enum InlineStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Code = 4,
    Strike = 8,
    Link = 16
}

/// <summary>A run of text with one style. <see cref="Url"/> is set for links.</summary>
public sealed record InlineSpan(string Text, InlineStyle Style, string? Url = null);

/// <summary>
/// The inline Markdown that block text may contain: **bold**, *italic* or _italic_, `code`, ~~strike~~,
/// [text](url), and \ to escape a marker. Anything that doesn't form a complete pair stays plain text,
/// so half-typed formatting never hides characters.
/// </summary>
public static class InlineMarkdown
{
    /// <summary>Splits text into styled runs, without the markers.</summary>
    public static IReadOnlyList<InlineSpan> Parse(string text)
    {
        var spans = new List<InlineSpan>();
        Parse(text, InlineStyle.None, spans);
        return Merge(spans);
    }

    /// <summary>The text as it reads, without markers or link URLs (for search and previews).</summary>
    public static string ToPlainText(string text) =>
        text.Length == 0 ? text : string.Concat(Parse(text).Select(span => span.Text));

    /// <summary>
    /// Maps a position in the text as shown (<see cref="ToPlainText"/>) to the position in the Markdown.
    /// The shown text is the Markdown with markers and link URLs left out, so walking both in step finds it.
    /// </summary>
    public static int ToMarkdownIndex(string markdown, int shownIndex)
    {
        var shown = ToPlainText(markdown);
        if (shownIndex <= 0)
            return 0;
        if (shownIndex >= shown.Length)
            return markdown.Length;

        var m = 0;
        for (var s = 0; s < shownIndex && m < markdown.Length; m++)
        {
            if (markdown[m] == shown[s])
                s++;
        }

        return m;
    }

    /// <summary>True if the text contains any formatting (cheap check before rendering it styled).</summary>
    public static bool HasFormatting(string text)
    {
        // Most text has no marker characters at all: no need to parse it
        if (text.AsSpan().IndexOfAny("*_`~[\\") < 0)
            return false;

        var spans = Parse(text);
        return spans.Count != 1 || spans[0].Style != InlineStyle.None || spans[0].Text != text;
    }

    /// <summary>The URL of the link at a position in the raw text, if there is one there.</summary>
    public static string? LinkAt(string text, int index)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] == '[' && TryLink(text, i, out _, out var url, out var end))
            {
                if (index >= i && index <= end)
                    return url;
                i = end - 1;
            }
        }

        return null;
    }

    private static void Parse(string text, InlineStyle style, List<InlineSpan> spans)
    {
        var plain = new StringBuilder();

        void Flush()
        {
            if (plain.Length > 0)
                spans.Add(new InlineSpan(plain.ToString(), style));
            plain.Clear();
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];

            // \* shows a literal *
            if (c == '\\' && i + 1 < text.Length && IsMarkerChar(text[i + 1]))
            {
                plain.Append(text[i + 1]);
                i += 2;
                continue;
            }

            // `code`: nothing inside is parsed
            if (c == '`' && text.IndexOf('`', i + 1) is var codeEnd and > 0 && codeEnd > i + 1)
            {
                Flush();
                spans.Add(new InlineSpan(text[(i + 1)..codeEnd], style | InlineStyle.Code));
                i = codeEnd + 1;
                continue;
            }

            if (c == '[' && TryLink(text, i, out var linkText, out var url, out var linkEnd))
            {
                Flush();
                spans.Add(new InlineSpan(linkText, style | InlineStyle.Link, url));
                i = linkEnd;
                continue;
            }

            if (TryPair(text, i, "**", out var inner, out var end) || TryPair(text, i, "__", out inner, out end))
            {
                Flush();
                Parse(inner, style | InlineStyle.Bold, spans);
                i = end;
                continue;
            }

            if (TryPair(text, i, "~~", out inner, out end))
            {
                Flush();
                Parse(inner, style | InlineStyle.Strike, spans);
                i = end;
                continue;
            }

            if (TryPair(text, i, "*", out inner, out end) || TryPair(text, i, "_", out inner, out end))
            {
                Flush();
                Parse(inner, style | InlineStyle.Italic, spans);
                i = end;
                continue;
            }

            plain.Append(c);
            i++;
        }

        Flush();
    }

    /// <summary>
    /// A marker pair starting at <paramref name="start"/>: "**word**". Like Markdown, the text right inside
    /// the markers can't be a space ("2 * 3 * 4" stays as is), and "_" only counts at word edges (snake_case).
    /// </summary>
    private static bool TryPair(string text, int start, string marker, out string inner, out int end)
    {
        inner = "";
        end = 0;
        if (string.CompareOrdinal(text, start, marker, 0, marker.Length) != 0)
            return false;

        var contentStart = start + marker.Length;
        if (contentStart >= text.Length || char.IsWhiteSpace(text[contentStart]))
            return false;

        // A single * or _ must not be the start of a double one (that's bold)
        if (marker.Length == 1 && text[contentStart] == marker[0])
            return false;

        var underscore = marker[0] == '_';
        if (underscore && start > 0 && char.IsLetterOrDigit(text[start - 1]))
            return false;

        for (var close = text.IndexOf(marker, contentStart + 1, StringComparison.Ordinal);
             close > 0;
             close = text.IndexOf(marker, close + 1, StringComparison.Ordinal))
        {
            if (text[close - 1] == '\\' || char.IsWhiteSpace(text[close - 1]))
                continue;

            var after = close + marker.Length;
            if (marker.Length == 1 && after < text.Length && text[after] == marker[0])
                continue; // "*a**" : the closing * is part of a double marker
            if (underscore && after < text.Length && char.IsLetterOrDigit(text[after]))
                continue;

            inner = text[contentStart..close];
            end = after;
            return true;
        }

        return false;
    }

    // [text](url): text without brackets, url without spaces or closing parenthesis
    private static bool TryLink(string text, int start, out string linkText, out string url, out int end)
    {
        linkText = url = "";
        end = 0;

        var closeBracket = text.IndexOf("](", start + 1, StringComparison.Ordinal);
        if (closeBracket < 0 || text.IndexOf('[', start + 1, closeBracket - start - 1) >= 0)
            return false;

        var closeParen = text.IndexOf(')', closeBracket + 2);
        if (closeParen < 0)
            return false;

        url = text[(closeBracket + 2)..closeParen].Trim();
        if (url.Length == 0 || url.Any(char.IsWhiteSpace))
            return false;

        linkText = text[(start + 1)..closeBracket];
        if (linkText.Length == 0)
            linkText = url;
        end = closeParen + 1;
        return true;
    }

    private static bool IsMarkerChar(char c) => c is '*' or '_' or '`' or '~' or '[' or ']' or '\\';

    // Neighbouring runs with the same style become one (fewer elements to draw)
    private static List<InlineSpan> Merge(List<InlineSpan> spans)
    {
        var merged = new List<InlineSpan>(spans.Count);
        foreach (var span in spans)
        {
            if (merged.Count > 0 && merged[^1].Style == span.Style && merged[^1].Url == span.Url)
                merged[^1] = merged[^1] with { Text = merged[^1].Text + span.Text };
            else
                merged.Add(span);
        }

        return merged;
    }
}
