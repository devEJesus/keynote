using System.Text.RegularExpressions;
using NetNote.Core.Formatting;

namespace NetNote.Core.Import;

/// <summary>
/// Links to Notion pages, as they appear in an export: <c>https://www.notion.so/Title-0123…</c>,
/// <c>https://app.notion.com/p/0123…?pvs=21</c>. When the page they point to was part of the export, they
/// become links between the imported pages; other pages stay links to Notion (without the tracking suffix).
/// </summary>
public static partial class NotionLinks
{
    /// <summary>True for a web address on one of Notion's sites.</summary>
    public static bool IsNotionUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https"
        && (HostIs(uri.Host, "notion.so") || HostIs(uri.Host, "notion.com") || HostIs(uri.Host, "notion.site"));

    private static bool HostIs(string host, string site) =>
        host.Equals(site, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The id of the page a Notion address points to (32 lower-case hex digits), or null: "…/Quiz-1-30ba…c3f?pvs=21",
    /// "…/p/30ba…c3f" and the dashed form all give the same id. Notion's help pages and the like have none.
    /// </summary>
    public static string? IdOf(string url)
    {
        if (!IsNotionUrl(url))
            return null;

        var segment = new Uri(url).AbsolutePath.TrimEnd('/').Split('/')[^1].Replace("-", "");
        return segment.Length >= 32 && HexId().IsMatch(segment[^32..]) ? segment[^32..].ToLowerInvariant() : null;
    }

    /// <summary>
    /// The id of the page a file of the export is (32 lower-case hex digits before ".md"): "Projetos/Março 32555ce8…a.md", also with
    /// the folder names URL-encoded ("Mar%C3%A7o%2032555ce8…a.md"). Null for anything else.
    /// </summary>
    public static string? IdOfFile(string path)
    {
        var match = FileId().Match(path.Trim());
        return match.Success ? match.Groups["id"].Value.ToLowerInvariant() : null;
    }

    /// <summary>
    /// The id in the path of a relation in a database's CSV: the page's file ("… 0123….md"), or, as some exports write it for
    /// the pages of a database, the database's file ("… 0123….csv"). Null for anything else.
    /// </summary>
    public static string? IdOfRelationPath(string path)
    {
        var match = RelationFileId().Match(path.Trim());
        return match.Success ? match.Groups["id"].Value.ToLowerInvariant() : null;
    }

    [GeneratedRegex(@"(?<id>[0-9a-fA-F]{32})\.(?:md|csv)$", RegexOptions.IgnoreCase)]
    private static partial Regex RelationFileId();

    /// <summary>The address without Notion's "?pvs=21" tracking parameter.</summary>
    public static string Tidy(string url) => PvsLast().Replace(PvsFirst().Replace(url, "?"), "");

    /// <summary>
    /// Notion links in Markdown text: to a page that was imported (<paramref name="pageFor"/> knows the id) they become
    /// page links; others lose the tracking suffix.
    /// </summary>
    public static string Rewrite(string markdown, Func<string, Guid?> pageFor) =>
        MarkdownLink().Replace(markdown, match =>
        {
            var url = match.Groups["url"].Value;
            if (!IsNotionUrl(url))
                return match.Value;

            return IdOf(url) is { } id && pageFor(id) is { } page
                ? $"]({PageLinks.UrlFor(page)})"
                : $"]({Tidy(url)})";
        });

    [GeneratedRegex(@"(?<id>[0-9a-fA-F]{32})\.md$", RegexOptions.IgnoreCase)]
    private static partial Regex FileId();

    [GeneratedRegex("^[0-9a-fA-F]{32}$")]
    private static partial Regex HexId();

    [GeneratedRegex(@"\?pvs=\d+&")]
    private static partial Regex PvsFirst();

    [GeneratedRegex(@"[?&]pvs=\d+(?=#|$)")]
    private static partial Regex PvsLast();

    [GeneratedRegex(@"\]\((?<url>https?://[^)\s]+)\)")]
    private static partial Regex MarkdownLink();
}
