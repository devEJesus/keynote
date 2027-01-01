using System.Text;
using System.Text.RegularExpressions;
using NetNote.Core.Enums;
using NetNote.Core.Models;

namespace NetNote.Core.Import;

/// <summary>A block read from Markdown, before it's saved. <see cref="Depth"/>: 0 = top level, 1 = nested once...</summary>
public sealed record ParsedBlock(BlockType Type, string Content, BlockProps Props, int Depth);

/// <summary>
/// Turns Markdown into blocks: the reverse of MarkdownWriter, for pasting and importing.
/// Handles headings, paragraphs, bulleted / numbered / task lists (nested by indentation), quotes,
/// fenced code, dividers, GitHub tables and images on their own line. Inline formatting stays as it is.
/// </summary>
public static partial class MarkdownReader
{
    public static IReadOnlyList<ParsedBlock> Read(string markdown)
    {
        // Notion's overlapping bold and underline are repaired line by line before anything reads the markers
        var lines = markdown.ReplaceLineEndings("\n").Split('\n').Select(InlineOverlaps.Fix).ToArray();
        var blocks = new List<ParsedBlock>();
        var listIndents = new List<int>(); // indentation of the open list levels, to turn indentation into depth

        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (trimmed.Length == 0)
            {
                i++;
                continue;
            }

            var indent = line.Length - line.TrimStart().Length;
            var depth = DepthFor(indent, listIndents);

            // <aside>💡 text</aside>: a callout (Notion writes callouts like this); a leading emoji is its icon
            if (trimmed.StartsWith("<aside", StringComparison.OrdinalIgnoreCase))
            {
                var html = TakeHtmlBlock(lines, ref i, "aside");
                var (icon, text) = SplitIcon(HtmlText(Inner(html, "aside")));
                blocks.Add(new ParsedBlock(BlockType.Callout, text,
                    new BlockProps { Icon = icon ?? Services.BlockService.DefaultCalloutIcon }, depth));
                continue;
            }

            // <details><summary>Title</summary> ... </details>: a toggle, with what's inside nested in it
            if (trimmed.StartsWith("<details", StringComparison.OrdinalIgnoreCase))
            {
                var html = TakeHtmlBlock(lines, ref i, "details");
                var inner = Inner(html, "details");
                var summary = SummaryTag().Match(inner);
                blocks.Add(new ParsedBlock(BlockType.Toggle, summary.Success ? HtmlText(summary.Groups[1].Value) : "",
                    BlockProps.Empty, depth));

                var content = summary.Success ? inner[(summary.Index + summary.Length)..] : inner;
                foreach (var child in Read(content))
                    blocks.Add(child with { Depth = child.Depth + depth + 1 });
                continue;
            }

            // Fenced code: everything up to the closing fence, as is
            if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
            {
                var fence = trimmed[..3];
                var language = trimmed.TrimStart(fence[0]).Trim();
                var code = new List<string>();
                for (i++; i < lines.Length && !lines[i].Trim().StartsWith(fence); i++)
                    code.Add(lines[i].Length >= indent ? lines[i][Math.Min(indent, LeadingSpaces(lines[i]))..] : lines[i]);
                i++; // the closing fence
                blocks.Add(new ParsedBlock(BlockType.Code, string.Join('\n', code),
                    new BlockProps { Language = language.Length > 0 ? language : null }, depth));
                continue;
            }

            if (Divider().IsMatch(trimmed))
            {
                blocks.Add(new ParsedBlock(BlockType.Divider, "", BlockProps.Empty, depth));
                i++;
                continue;
            }

            if (Heading().Match(trimmed) is { Success: true } heading)
            {
                var level = heading.Groups[1].Length; // kept as written (the service clamps it to 1-3 when saving)
                blocks.Add(new ParsedBlock(BlockType.Heading, heading.Groups[2].Value.Trim(), new BlockProps { Level = level }, depth));
                i++;
                continue;
            }

            if (Image().Match(trimmed) is { Success: true } image)
            {
                blocks.Add(new ParsedBlock(BlockType.Image, "", new BlockProps { Source = image.Groups[1].Value }, depth));
                i++;
                continue;
            }

            // Table: a header row, then a separator row like | --- | --- |
            if (trimmed.StartsWith('|') && i + 1 < lines.Length && TableSeparator().IsMatch(lines[i + 1].Trim()))
            {
                var rows = new List<string[]> { Cells(trimmed) };
                for (i += 2; i < lines.Length && lines[i].Trim().StartsWith('|'); i++)
                    rows.Add(Cells(lines[i].Trim()));
                var columns = rows.Max(r => r.Length);
                var table = rows.Select(r => r.Concat(Enumerable.Repeat("", columns - r.Length)).ToArray()).ToArray();
                blocks.Add(new ParsedBlock(BlockType.Table, "", new BlockProps { Rows = table }, depth));
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                var quote = new List<string>();
                for (; i < lines.Length && lines[i].Trim().StartsWith('>'); i++)
                    quote.Add(lines[i].Trim()[1..].TrimStart());
                blocks.Add(new ParsedBlock(BlockType.Quote, string.Join('\n', quote), BlockProps.Empty, depth));
                continue;
            }

            if (ListItem().Match(line) is { Success: true } item)
            {
                // A list item opens a level: lines indented more than its marker are nested in it
                TrimLevels(listIndents, indent);
                if (listIndents.Count == 0 || listIndents[^1] < indent)
                    listIndents.Add(indent);
                depth = listIndents.Count - 1;

                var marker = item.Groups["marker"].Value;
                var text = item.Groups["text"].Value;
                var (type, props) = marker switch
                {
                    _ when Task().Match(text) is { Success: true } task =>
                        (BlockType.Todo, new BlockProps { Checked = task.Groups[1].Value is "x" or "X" }),
                    _ when char.IsDigit(marker[0]) => (BlockType.NumberedList, BlockProps.Empty),
                    _ => (BlockType.BulletedList, BlockProps.Empty)
                };
                if (type == BlockType.Todo)
                    text = Task().Replace(text, "", 1);

                blocks.Add(new ParsedBlock(type, text.Trim(), props, depth));
                i++;
                continue;
            }

            // Paragraph: this line and the following plain lines
            var paragraph = new StringBuilder(trimmed);
            for (i++; i < lines.Length && IsParagraphContinuation(lines[i]); i++)
                paragraph.Append('\n').Append(lines[i].Trim());
            blocks.Add(new ParsedBlock(BlockType.Paragraph, paragraph.ToString(), BlockProps.Empty, depth));
        }

        return blocks;
    }

    // Lines indented under a list item belong to it; anything at the left edge ends the lists
    private static int DepthFor(int indent, List<int> listIndents)
    {
        TrimLevels(listIndents, indent);
        return listIndents.Count == 0 ? 0 : listIndents[^1] < indent ? listIndents.Count : listIndents.Count - 1;
    }

    private static void TrimLevels(List<int> listIndents, int indent)
    {
        while (listIndents.Count > 0 && listIndents[^1] > indent)
            listIndents.RemoveAt(listIndents.Count - 1);
    }

    private static bool IsParagraphContinuation(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length > 0
               && !trimmed.StartsWith('#') && !trimmed.StartsWith('>') && !trimmed.StartsWith('|')
               && !trimmed.StartsWith("```") && !trimmed.StartsWith("~~~")
               && !trimmed.StartsWith("<aside", StringComparison.OrdinalIgnoreCase)
               && !trimmed.StartsWith("<details", StringComparison.OrdinalIgnoreCase)
               && !Divider().IsMatch(trimmed) && !ListItem().IsMatch(line) && !Image().IsMatch(trimmed);
    }

    // The lines of an HTML element, up to its matching closing tag (elements of the same kind can nest)
    private static string TakeHtmlBlock(string[] lines, ref int i, string tag)
    {
        var text = new StringBuilder();
        var open = 0;
        for (; i < lines.Length; i++)
        {
            var line = lines[i];
            open += Regex.Count(line, $@"<{tag}[\s>]", RegexOptions.IgnoreCase);
            open -= Regex.Count(line, $"</{tag}>", RegexOptions.IgnoreCase);
            text.Append(line).Append('\n');
            if (open <= 0)
            {
                i++;
                break;
            }
        }

        return text.ToString();
    }

    // What's between <tag ...> and the last </tag>
    private static string Inner(string html, string tag)
    {
        var start = html.IndexOf('>', html.IndexOf("<" + tag, StringComparison.OrdinalIgnoreCase)) + 1;
        var end = html.LastIndexOf("</" + tag + ">", StringComparison.OrdinalIgnoreCase);
        return end > start ? html[start..end] : html[start..];
    }

    // HTML inside a callout or summary as plain text: line breaks kept, other tags dropped
    private static string HtmlText(string html) =>
        System.Net.WebUtility.HtmlDecode(AnyTag().Replace(LineBreakTag().Replace(html, "\n"), "")).Trim();

    // A callout's text starts with its icon in Notion exports: "💡 Remember..."
    private static (string? Icon, string Text) SplitIcon(string text)
    {
        if (text.Length == 0)
            return (null, text);

        var length = System.Globalization.StringInfo.GetNextTextElementLength(text);
        var first = text[..length];
        var isIcon = char.IsSurrogate(first[0])
                     || System.Globalization.CharUnicodeInfo.GetUnicodeCategory(first[0]) == System.Globalization.UnicodeCategory.OtherSymbol;
        return isIcon ? (first, text[length..].Trim()) : (null, text);
    }

    private static int LeadingSpaces(string line) => line.Length - line.TrimStart().Length;

    // "| a | b\|c |" -> ["a", "b|c"]
    private static string[] Cells(string row)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var body = row.Trim().Trim('|');
        for (var i = 0; i < body.Length; i++)
        {
            if (body[i] == '\\' && i + 1 < body.Length && body[i + 1] == '|')
            {
                cell.Append('|');
                i++;
            }
            else if (body[i] == '|')
            {
                cells.Add(cell.ToString().Trim().Replace("<br>", "\n"));
                cell.Clear();
            }
            else
            {
                cell.Append(body[i]);
            }
        }

        cells.Add(cell.ToString().Trim().Replace("<br>", "\n"));
        return cells.ToArray();
    }

    [GeneratedRegex(@"<summary>(.*?)</summary>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SummaryTag();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreakTag();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"^(#{1,6})\s+(.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(-{3,}|\*{3,}|_{3,})$")]
    private static partial Regex Divider();

    [GeneratedRegex(@"^!\[[^\]]*\]\(([^)\s]+)\)$")]
    private static partial Regex Image();

    [GeneratedRegex(@"^\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?$")]
    private static partial Regex TableSeparator();

    [GeneratedRegex(@"^\s*(?<marker>[-*+]|\d+[.)])\s+(?<text>.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^\[([ xX])\]\s*")]
    private static partial Regex Task();
}
