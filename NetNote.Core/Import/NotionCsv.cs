using System.Text.RegularExpressions;
using NetNote.Core.Formatting;

namespace NetNote.Core.Import;

/// <summary>
/// Tidies the cells of a Notion database export so they read well in a table:
/// whitespace trimmed; relations ("Química Geral I (https://www.notion.so/…)") become the page's name, a link to
/// the page when it was imported; dates become ISO dates; checkbox columns ("Yes"/"No") become TRUE/FALSE.
/// </summary>
public static partial class NotionCsv
{
    /// <param name="rows">The table as read from the CSV: the header row, then the data rows.</param>
    /// <param name="pageFor">The imported page with a Notion id (32 hex digits), if there is one.</param>
    public static string[][] Clean(IReadOnlyList<string[]> rows, Func<string, Guid?> pageFor)
    {
        var cleaned = rows.Select((row, r) => row.Select(cell => r == 0 ? cell.Trim() : CleanCell(cell, pageFor)).ToArray()).ToArray();

        // Checkboxes are exported as "Yes" and "No"
        var columns = cleaned.Max(r => r.Length);
        for (var c = 0; c < columns; c++)
        {
            var values = cleaned.Skip(1).Where(r => c < r.Length && r[c].Length > 0).Select(r => r[c]).ToList();
            if (values.Count == 0 || !values.All(v => v is "Yes" or "No"))
                continue;

            foreach (var row in cleaned.Skip(1).Where(r => c < r.Length))
                row[c] = row[c] switch { "Yes" => "TRUE", "No" => "FALSE", var other => other };
        }

        return cleaned;
    }

    private static string CleanCell(string cell, Func<string, Guid?> pageFor)
    {
        var text = cell.Trim();
        if (text.Length == 0)
            return text;

        return NotionDates.TryConvert(text, out var date) ? date : Relations(text, pageFor);
    }

    /// <summary>"Quiz 1 (url), Final exam (url)": the names, as links when the pages were imported.</summary>
    private static string Relations(string text, Func<string, Guid?> pageFor)
    {
        var matches = NotionRelation().Matches(text);
        if (matches.Count == 0)
            return text;

        var items = new List<string>();
        var start = 0;
        foreach (Match match in matches)
        {
            // What's between the previous link and this one is this one's name (after the ", " that separates them)
            var title = text[start..match.Index];
            if (start > 0 && title.StartsWith(", ", StringComparison.Ordinal))
                title = title[2..];
            title = title.Trim();
            start = match.Index + match.Length;

            var page = NotionLinks.IdOf(match.Groups["url"].Value) is { } id ? pageFor(id) : null;
            items.Add(page is { } linked && title.Length > 0 ? PageLinks.Markdown(title, linked) : title);
        }

        var rest = text[start..].Trim(',', ' ');
        if (rest.Length > 0)
            items.Add(rest);

        return string.Join(", ", items.Where(i => i.Length > 0));
    }

    // " (https://www.notion.so/…)" after a page's name
    [GeneratedRegex(@" \((?<url>https?://(?:[\w-]+\.)?(?:notion\.so|notion\.com|notion\.site)/[^)\s]*)\)", RegexOptions.IgnoreCase)]
    private static partial Regex NotionRelation();
}
