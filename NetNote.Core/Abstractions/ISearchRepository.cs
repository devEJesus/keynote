using NetNote.Core.Models;

namespace NetNote.Core.Abstractions;

public interface ISearchRepository
{
    /// <summary>
    /// Runs a full-text query (SQLite FTS5 syntax) over page titles and block text,
    /// best matches first. Deleted pages and blocks are never returned.
    /// </summary>
    Task<IReadOnlyList<SearchResult>> SearchAsync(string ftsQuery, int limit, CancellationToken ct = default);
}
