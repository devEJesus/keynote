using System.Text.RegularExpressions;
using NetNote.Core.Formatting;

namespace NetNote.Core.Import;

/// <summary>
/// Tidies the cells of a Notion database export so they read well in a table:
/// whitespace trimmed; relations ("Química Geral I (https://www.notion.so/…)", or "Março (Pasta/Março 0123….md)") become the page's
/// name, a link to the page when it was imported; dates become ISO dates; checkbox columns ("Yes"/"No") become TRUE/FALSE.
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

        // Numbers written with a decimal comma ("3,5") are numbers
        for (var c = 0; c < columns; c++)
        {
            var values = cleaned.Skip(1).Where(r => c < r.Length && r[c].Length > 0).Select(r => r[c]).ToList();
            if (values.Count == 0 || !values.All(v => DecimalComma().IsMatch(v)) || !values.Any(v => v.Contains(',')))
                continue;

            foreach (var row in cleaned.Skip(1).Where(r => c < r.Length))
                row[c] = row[c].Replace(',', '.');
        }

        return cleaned;
    }

    // "3,5", "-0,25", "12" (a column of these has decimal commas)
    [GeneratedRegex(@"^-?\d+(,\d+)?$")]
    private static partial Regex DecimalComma();

    private static string CleanCell(string cell, Func<string, Guid?> pageFor)
    {
        var text = cell.Trim();
        if (text.Length == 0)
            return text;

        if (NotionDates.TryConvert(text, out var date))
            return date;

        return TidyNumber(text) ?? Relations(text, pageFor);
    }

    /// <summary>
    /// A number with float noise ("14.850000000000001", "0.30000000000000004") as its 6-digit value ("14.85", "0.3"); null for
    /// anything else, and for numbers that are already short.
    /// </summary>
    public static string? TidyNumber(string text)
    {
        if (!Noise().IsMatch(text) || !double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
            return null;

        return Math.Round(value, 6).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
    }

    // A decimal number with seven or more digits after the point
    [GeneratedRegex(@"^-?\d+\.\d{7,}$")]
    private static partial Regex Noise();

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

            var url = match.Groups["url"].Value;
            var id = url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? NotionLinks.IdOf(url) : NotionLinks.IdOfRelationPath(url);
            var page = id is not null ? pageFor(id) : null;
            items.Add(page is { } linked && title.Length > 0 ? PageLinks.Markdown(title, linked) : title);
        }

        var rest = text[start..].Trim(',', ' ');
        if (rest.Length > 0)
            items.Add(rest);

        return string.Join(", ", items.Where(i => i.Length > 0));
    }

    // " (https://www.notion.so/…)" after a page's name; or, in the exports that use file names, " (Folder/Name 0123…cdef.md)"
    [GeneratedRegex(
        @" \((?<url>https?://(?:[\w-]+\.)?(?:notion\.so|notion\.com|notion\.site)/[^)\s]*|[^()

]*[0-9a-f]{32}\.(?:md|csv))\)",
        RegexOptions.IgnoreCase)]
    private static partial Regex NotionRelation();
}
