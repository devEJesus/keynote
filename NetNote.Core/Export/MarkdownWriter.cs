using System.Text;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Models;

namespace NetNote.Core.Export;

/// <summary>
/// Turns a page's blocks into Markdown (CommonMark + GitHub tables and task lists).
/// Block text is written as is: inline formatting is already stored as Markdown.
/// </summary>
public static class MarkdownWriter
{
    /// <param name="title">The page title, written as the top heading.</param>
    /// <param name="blocks">The page's blocks in order (nested ones are grouped by their parent).</param>
    /// <param name="imageLink">Turns an image block's stored file name into the link to write.</param>
    /// <param name="pageLink">The link for a linked page (see PageLinks); null keeps only the link text.</param>
    public static string Write(
        string title, IReadOnlyList<Block> blocks, Func<string, string> imageLink, Func<Guid, string?>? pageLink = null)
    {
        if (pageLink is not null)
            blocks = blocks.Select(b => b with { Content = PageLinks.Rewrite(b.Content, pageLink) }).ToList();

        // An exported page is read elsewhere: tables show their formulas' results. (Copying blocks inside
        // NetNote uses WriteBlocks, which keeps the formulas so they still work when pasted back.)
        blocks = blocks.Select(b => b is { Type: BlockType.Table, Props.Rows: { } rows }
            ? b with { Props = b.Props with { Rows = Formulas.FormulaEngine.Evaluate(rows) } }
            : b).ToList();

        var text = new StringBuilder();
        text.Append("# ").Append(OneLine(title)).Append("\n\n");

        var children = blocks.ToLookup(b => b.ParentBlockId);
        WriteBlocks(text, children, parentId: null, indent: "", imageLink);

        return text.ToString().TrimEnd() + "\n";
    }

    /// <summary>Just the blocks, no title (copying blocks). Blocks whose parent isn't included count as top level.</summary>
    public static string WriteBlocks(IReadOnlyList<Block> blocks, Func<string, string> imageLink)
    {
        var ids = blocks.Select(b => b.Id).ToHashSet();
        var children = blocks.ToLookup(b => b.ParentBlockId is { } parentId && ids.Contains(parentId) ? b.ParentBlockId : null);

        var text = new StringBuilder();
        WriteBlocks(text, children, parentId: null, indent: "", imageLink);
        return text.ToString().TrimEnd() + "\n";
    }

    private static void WriteBlocks(
        StringBuilder text, ILookup<Guid?, Block> children, Guid? parentId, string indent, Func<string, string> imageLink)
    {
        BlockType? previous = null;
        var number = 0;

        foreach (var block in children[parentId])
        {
            if (block.Type == BlockType.Paragraph && block.Content.Length == 0 && !children[block.Id].Any())
                continue; // empty lines in the editor are just spacing

            number = block.Type == BlockType.NumberedList ? number + 1 : 0;

            // Items of the same list stay together; everything else is separated by a blank line
            if (previous is not null && !(previous == block.Type && IsListItem(block.Type)))
                text.Append('\n');

            var marker = Marker(block, number);
            WriteBlock(text, block, indent, marker, imageLink);

            // Nested blocks: indented to where this block's text starts, which nests them under it
            if (children[block.Id].Any())
                WriteBlocks(text, children, block.Id, indent + new string(' ', Math.Max(marker.Length, 2)), imageLink);

            previous = block.Type;
        }
    }

    private static string Marker(Block block, int number) => block.Type switch
    {
        BlockType.BulletedList => "- ",
        BlockType.NumberedList => $"{number}. ",
        BlockType.Todo => block.Props.Checked == true ? "- [x] " : "- [ ] ",
        BlockType.Toggle => "- ", // a list item; its nested blocks follow indented under it
        _ => ""
    };

    private static void WriteBlock(StringBuilder text, Block block, string indent, string marker, Func<string, string> imageLink)
    {
        switch (block.Type)
        {
            case BlockType.Heading:
                // Page title is the "#"; block headings start one level below it
                var hashes = new string('#', Math.Clamp((block.Props.Level ?? 1) + 1, 2, 6));
                AppendLine(text, indent, $"{hashes} {OneLine(block.Content)}");
                break;

            case BlockType.Quote:
                foreach (var line in Lines(block.Content))
                    AppendLine(text, indent, line.Length == 0 ? ">" : "> " + line);
                break;

            case BlockType.Callout: // a quote that starts with the callout's icon
                var calloutLines = Lines(block.Content);
                calloutLines[0] = $"{block.Props.Icon} {calloutLines[0]}".TrimEnd();
                foreach (var line in calloutLines)
                    AppendLine(text, indent, line.Length == 0 ? ">" : "> " + line);
                break;

            case BlockType.Code:
                // A fence longer than any run of backticks inside the code
                var fence = new string('`', Math.Max(3, LongestRun(block.Content, '`') + 1));
                AppendLine(text, indent, fence + (block.Props.Language ?? ""));
                foreach (var line in Lines(block.Content))
                    AppendLine(text, indent, line);
                AppendLine(text, indent, fence);
                break;

            case BlockType.Divider:
                AppendLine(text, indent, "---");
                break;

            case BlockType.Image:
                if (block.Props.Source is { } source)
                    AppendLine(text, indent, $"![]({imageLink(source)})");
                break;

            case BlockType.Table:
                WriteTable(text, block.Props.Rows ?? [], indent);
                break;

            default: // paragraph and list items: the marker, then the text; further lines line up under it
                var lines = Lines(block.Content);
                AppendLine(text, indent, marker + lines[0]);
                var continuation = indent + new string(' ', marker.Length);
                foreach (var line in lines.Skip(1))
                    AppendLine(text, continuation, line);
                break;
        }
    }

    private static void WriteTable(StringBuilder text, string[][] rows, string indent)
    {
        if (rows.Length == 0)
            return;

        AppendLine(text, indent, Row(rows[0]));
        AppendLine(text, indent, "|" + string.Concat(rows[0].Select(_ => " --- |")));
        foreach (var row in rows.Skip(1))
            AppendLine(text, indent, Row(row));

        // A "|" inside a cell would start a new column; a line break would end the row
        static string Row(string[] cells) =>
            "|" + string.Concat(cells.Select(cell => " " + cell.Replace("|", "\\|").Replace("\r\n", "<br>").Replace("\n", "<br>") + " |"));
    }

    private static bool IsListItem(BlockType type) =>
        type is BlockType.BulletedList or BlockType.NumberedList or BlockType.Todo;

    private static void AppendLine(StringBuilder text, string indent, string line) =>
        text.Append(line.Length == 0 ? "" : indent).Append(line).Append('\n');

    private static string[] Lines(string content) => content.ReplaceLineEndings("\n").Split('\n');

    private static string OneLine(string content) => content.ReplaceLineEndings(" ").Trim();

    private static int LongestRun(string text, char c)
    {
        int longest = 0, current = 0;
        foreach (var ch in text)
        {
            current = ch == c ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }

        return longest;
    }
}
