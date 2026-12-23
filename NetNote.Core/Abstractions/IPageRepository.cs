using NetNote.Core.Models;

namespace NetNote.Core.Abstractions;

public interface IPageRepository
{
    /// <summary>Gets a page by id, including deleted pages. Null if it doesn't exist.</summary>
    Task<Page?> GetByIdAsync(Guid id, CancellationToken ct = default);

    /// <summary>Lists the non-deleted children of a page, ordered by sort key.
    /// Pass null to get the top-level pages.</summary>
    Task<IReadOnlyList<Page>> GetChildrenAsync(Guid? parentId, CancellationToken ct = default);

    /// <summary>Non-deleted pages whose title contains <paramref name="text"/> (any case), by title.</summary>
    Task<IReadOnlyList<Page>> SearchTitlesAsync(string text, int limit, CancellationToken ct = default);

    /// <summary>Non-deleted pages (other than the page itself) with a block whose text contains <paramref name="url"/>.</summary>
    Task<IReadOnlyList<Page>> GetPagesMentioningAsync(string url, Guid exceptPageId, CancellationToken ct = default);

    /// <summary>Non-deleted favorite pages, by title.</summary>
    Task<IReadOnlyList<Page>> GetFavoritesAsync(CancellationToken ct = default);

    /// <summary>The first non-deleted child of a parent (null = top level) with exactly this title, if any.</summary>
    Task<Page?> FindChildByTitleAsync(Guid? parentId, string title, CancellationToken ct = default);

    /// <summary>The highest sort key under a parent (including deleted pages), or null if there are none.</summary>
    Task<string?> GetLastSortKeyAsync(Guid? parentId, CancellationToken ct = default);

    /// <summary>The smallest sort key after <paramref name="sortKey"/> under a parent (including deleted pages),
    /// or null if there is none. Pass "" to get the first key.</summary>
    Task<string?> GetNextSortKeyAsync(Guid? parentId, string sortKey, CancellationToken ct = default);

    /// <summary>Ids from the top-level ancestor down to the page itself (the page is last).</summary>
    Task<IReadOnlyList<Guid>> GetPathAsync(Guid id, CancellationToken ct = default);

    /// <summary>Deleted pages, most recently deleted first.</summary>
    Task<IReadOnlyList<Page>> GetDeletedAsync(CancellationToken ct = default);

    /// <summary>True if <paramref name="candidateId"/> is <paramref name="ancestorId"/> or is nested inside it.</summary>
    Task<bool> IsDescendantOrSelfAsync(Guid candidateId, Guid ancestorId, CancellationToken ct = default);

    /// <summary>
    /// Deletes a page for good: the page, its subpages, all their blocks, their history (change log)
    /// and search entries. Not undoable.
    /// </summary>
    Task PurgeAsync(Guid id, CancellationToken ct = default);

    /// <summary>Saves a new page and records the change.</summary>
    Task InsertAsync(Page page, CancellationToken ct = default);

    /// <summary>Saves changes to an existing page (including soft delete) and records what changed.</summary>
    Task UpdateAsync(Page page, CancellationToken ct = default);
}