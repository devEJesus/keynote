using Dapper;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;

namespace NetNote.Data.Repositories;

/// <summary>
/// Queries the "search" FTS5 table. Triggers on pages and blocks keep it up to date
/// (see migration 4), so no other repository has to know it exists.
/// </summary>
public sealed class SearchRepository(ISqliteConnectionFactory connectionFactory) : ISearchRepository
{
    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string ftsQuery, int limit, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // snippet(): ~12 words around the match; bm25(): relevance (lower = better).
        // The join hides hits on deleted pages (their blocks stay in the index).
        var rows = await connection.QueryAsync<SearchRow>(new CommandDefinition(
            """
            SELECT s.page_id AS PageId,
                   CASE WHEN s.kind = 'block' THEN s.item_id END AS BlockId,
                   p.title AS PageTitle,
                   snippet(search, 3, '', '', '…', 12) AS Snippet
            FROM search s
            JOIN pages p ON p.id = s.page_id AND p.deleted_at IS NULL
            WHERE search MATCH @Query
            ORDER BY bm25(search)
            LIMIT @Limit
            """,
            new { Query = ftsQuery, Limit = limit }, cancellationToken: ct)).ConfigureAwait(false);

        return rows
            .Select(row => new SearchResult(
                Guid.Parse(row.PageId),
                row.BlockId is null ? null : Guid.Parse(row.BlockId),
                row.PageTitle,
                row.Snippet))
            .ToList();
    }

    // These columns are computed (FTS5 and expressions), so SQLite can't report their types when there are
    // no rows, and Dapper's constructor matching for SearchResult fails. Plain settable properties don't
    // have that problem, so rows are read into this class and converted above.
    private sealed class SearchRow
    {
        public string PageId { get; init; } = "";
        public string? BlockId { get; init; }
        public string PageTitle { get; init; } = "";
        public string Snippet { get; init; } = "";
    }
}
