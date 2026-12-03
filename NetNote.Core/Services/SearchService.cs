using System.Text;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;

namespace NetNote.Core.Services;

/// <summary>Full-text search over page titles and block text.</summary>
public sealed class SearchService(ISearchRepository search)
{
    public const int DefaultLimit = 30;

    /// <summary>
    /// Finds pages and blocks containing every word of <paramref name="text"/>.
    /// Words match as prefixes while typing ("meet" finds "meeting"). Empty text returns nothing.
    /// </summary>
    public Task<IReadOnlyList<SearchResult>> SearchAsync(string? text, int limit = DefaultLimit, CancellationToken ct = default)
    {
        var query = ToFtsQuery(text);
        return query.Length == 0
            ? Task.FromResult<IReadOnlyList<SearchResult>>([])
            : search.SearchAsync(query, limit, ct);
    }

    /// <summary>
    /// Turns what the user typed into a safe FTS5 query: each word quoted (so characters like
    /// quotes, dashes or "OR" are searched literally instead of being query syntax) plus * for prefix matching.
    /// </summary>
    internal static string ToFtsQuery(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";

        var query = new StringBuilder();
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (query.Length > 0)
                query.Append(' '); // words next to each other = all must match

            query.Append('"').Append(word.Replace("\"", "\"\"")).Append("\"*");
        }

        return query.ToString();
    }
}
