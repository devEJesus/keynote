using System.Text;

namespace NetNote.Core.Import;

/// <summary>
/// Notion writes formatting that overlaps when a bold phrase runs across two underlined ones:
/// <c>&lt;u&gt;**one&lt;/u&gt; &lt;u&gt;two&lt;/u&gt;**</c>. That isn't nested, so no reader can pair the markers, and the stars show up as text.
/// This closes what is open at each boundary and opens it again after it, the way a browser repairs overlapping tags:
/// <c>&lt;u&gt;**one**&lt;/u&gt; **&lt;u&gt;two&lt;/u&gt;**</c>. Reopening waits for the next letter: Markdown won't open bold before a space.
/// Text without an underline tag is left exactly as it is.
/// </summary>
public static class InlineOverlaps
{
    private const string UnderlineOpen = "<u>", UnderlineClose = "</u>";

    public static string Fix(string line)
    {
        if (!line.Contains(UnderlineOpen, StringComparison.Ordinal))
            return line;

        var open = new List<string>();    // the styles open in the result now, outermost first: "u", "**", "~~"
        var pending = new List<string>(); // styles that are still on in the text but were closed at a boundary: reopened at the next letter
        var result = new StringBuilder(line.Length + 8);

        static string Opener(string style) => style == "u" ? UnderlineOpen : style;
        static string Closer(string style) => style == "u" ? UnderlineClose : style;

        void Reopen()
        {
            foreach (var style in pending)
            {
                result.Append(Opener(style));
                open.Add(style);
            }

            pending.Clear();
        }

        void Close(string style)
        {
            // What was opened after it closes first, and comes back after the boundary
            var index = open.LastIndexOf(style);
            var above = open.Skip(index + 1).ToList();
            foreach (var inner in Enumerable.Reverse(above))
                result.Append(Closer(inner));
            result.Append(Closer(style));
            open.RemoveRange(index, open.Count - index);
            pending.InsertRange(0, above);
        }

        void Toggle(string style)
        {
            if (pending.Remove(style))
                return; // it was closed at a boundary and is now closed for real: nothing to write
            if (open.Contains(style))
            {
                Close(style);
                return;
            }

            Reopen(); // the order of nesting: what is waiting to come back goes first
            open.Add(style);
            result.Append(Opener(style));
        }

        for (var i = 0; i < line.Length;)
        {
            // `code` is left alone, and so is an escaped marker
            if (line[i] == '`' && line.IndexOf('`', i + 1) is var codeEnd and > 0)
            {
                Reopen();
                result.Append(line, i, codeEnd + 1 - i);
                i = codeEnd + 1;
                continue;
            }

            if (line[i] == '\\' && i + 1 < line.Length)
            {
                Reopen();
                result.Append(line, i, 2);
                i += 2;
                continue;
            }

            if (string.CompareOrdinal(line, i, UnderlineOpen, 0, UnderlineOpen.Length) == 0)
            {
                Toggle("u");
                i += UnderlineOpen.Length;
                continue;
            }

            if (string.CompareOrdinal(line, i, UnderlineClose, 0, UnderlineClose.Length) == 0)
            {
                if (open.Contains("u") || pending.Contains("u"))
                    Toggle("u");
                else
                    result.Append(UnderlineClose); // a closing tag with nothing open: it was text
                i += UnderlineClose.Length;
                continue;
            }

            if (string.CompareOrdinal(line, i, "**", 0, 2) == 0 || string.CompareOrdinal(line, i, "~~", 0, 2) == 0)
            {
                Toggle(line.Substring(i, 2));
                i += 2;
                continue;
            }

            if (!char.IsWhiteSpace(line[i]))
                Reopen();
            result.Append(line[i]);
            i++;
        }

        // Whatever is still open was never closed in the text either: leave it as it was written
        return result.ToString();
    }
}
