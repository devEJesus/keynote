using System.Text.RegularExpressions;

namespace NetNote.Core.Formatting;

/// <summary>
/// Links between pages are ordinary Markdown links with NetNote's own URL scheme:
/// <c>[Meeting notes](netnote://page/0193a1b2-...)</c>. They render like any link, and the id keeps
/// them working when the target page is renamed or moved.
/// </summary>
public static partial class PageLinks
{
    public const string Scheme = "netnote";
    private const string Prefix = "netnote://page/";

    public static string UrlFor(Guid pageId) => Prefix + pageId.ToString("D");

    /// <summary>The Markdown for a link to a page. Brackets in the title would end the link text early.</summary>
    public static string Markdown(string title, Guid pageId) =>
        $"[{title.Replace("[", "(").Replace("]", ")")}]({UrlFor(pageId)})";

    public static bool TryParse(string url, out Guid pageId)
    {
        pageId = Guid.Empty;
        return url.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
               && Guid.TryParse(url.AsSpan(Prefix.Length), out pageId);
    }

    /// <summary>
    /// Rewrites every page link in <paramref name="text"/>: <paramref name="urlFor"/> returns the new URL,
    /// or null to keep only the link's text (e.g. the target isn't part of an export).
    /// </summary>
    public static string Rewrite(string text, Func<Guid, string?> urlFor) =>
        LinkPattern().Replace(text, match =>
        {
            var url = urlFor(Guid.Parse(match.Groups["id"].ValueSpan));
            return url is null ? match.Groups["text"].Value : $"[{match.Groups["text"].Value}]({url})";
        });

    [GeneratedRegex(@"\[(?<text>[^\[\]]*)\]\(netnote://page/(?<id>[0-9a-fA-F-]{36})\)")]
    private static partial Regex LinkPattern();
}
