using System.Text.RegularExpressions;
using NetNote.Core.Enums;
using NetNote.Core.Models;

namespace NetNote.Core.Import;

/// <summary>
/// A page that is a row of a Notion database starts with its properties as lines ("Estado: Em andamento"), which read as a
/// paragraph of loose lines. They become a block of their own: a bold name and its value on each line, a checkbox for the
/// "Yes"/"No" ones, and a divider that sets them apart from the page.
/// </summary>
public static partial class NotionProperties
{
    /// <summary>The blocks of a page (its title heading already removed), with the properties at the top made into their block.</summary>
    /// <param name="pageFor">The imported page with a Notion id, for a property that names pages (a relation): it becomes a link to them.</param>
    public static List<ParsedBlock> Lift(List<ParsedBlock> blocks, Func<string, Guid?>? pageFor = null)
    {
        if (blocks.Count == 0 || blocks[0] is not { Type: BlockType.Paragraph } first)
            return blocks;

        var lines = first.Content.Split('\n');
        var matches = lines.Select(line => Property().Match(line.Trim())).ToList();
        if (matches.Any(m => !m.Success))
            return blocks;

        var result = new List<ParsedBlock>(blocks.Count + lines.Length + 1);
        foreach (var match in matches)
        {
            var name = match.Groups["name"].Value.Trim();
            var value = match.Groups["value"].Value.Trim();
            if (pageFor is not null)
                value = NotionCsv.Relations(value, pageFor);
            result.Add(value is "Yes" or "No"
                ? new ParsedBlock(BlockType.Todo, name, new BlockProps { Checked = value == "Yes" }, first.Depth)
                : new ParsedBlock(BlockType.Paragraph, $"**{name}:** {value}", BlockProps.Empty, first.Depth));
        }

        if (blocks.Count > 1)
            result.Add(new ParsedBlock(BlockType.Divider, "", BlockProps.Empty, first.Depth));

        result.AddRange(blocks.Skip(1));
        return result;
    }

    // "Name: value": a short name (no sentence in it), then the value
    [GeneratedRegex(@"^(?<name>[^:.!?\[\]*`]{1,40}): (?<value>\S.*)$")]
    private static partial Regex Property();
}
