using NetNote.Core.Models;

namespace NetNote.Core.Abstractions;

public interface IBlockRepository
{
    /// <summary>Gets a block by id, including deleted blocks. Null if it doesn't exist.</summary>
    Task<Block?> GetByIdAsync(Guid id, CancellationToken ct = default);

    /// <summary>All non-deleted blocks of a page, ordered by sort key.
    /// Nested blocks are included; group them by <see cref="Block.ParentBlockId"/>.</summary>
    Task<IReadOnlyList<Block>> GetByPageAsync(Guid pageId, CancellationToken ct = default);

    /// <summary>
    /// Every stored file name a block refers to, now or in its history (deleted blocks and older versions
    /// count: undo, restore and page history can bring them back).
    /// </summary>
    Task<IReadOnlySet<string>> GetReferencedFilesAsync(CancellationToken ct = default);

    /// <summary>
    /// Where each non-deleted block of a page sits (parent and sort key), ordered by sort key. Much lighter
    /// than <see cref="GetByPageAsync"/>: no text or props to read.
    /// </summary>
    Task<IReadOnlyList<BlockPosition>> GetPositionsAsync(Guid pageId, CancellationToken ct = default);

    /// <summary>To-dos on non-deleted pages: the open ones, plus the ones done since <paramref name="doneSince"/>.</summary>
    Task<IReadOnlyList<TaskItem>> GetTasksAsync(DateTimeOffset doneSince, CancellationToken ct = default);

    /// <summary>Every to-do (done or not) of a page and its non-deleted subpages, at any depth.</summary>
    Task<IReadOnlyList<TaskItem>> GetTasksInTreeAsync(Guid pageId, CancellationToken ct = default);

    /// <summary>A block and everything nested in it, at any depth, including deleted blocks.</summary>
    Task<IReadOnlyList<Block>> GetSubtreeAsync(Guid id, CancellationToken ct = default);

    /// <summary>The highest sort key among the children of <paramref name="parentBlockId"/> in a page
    /// (null = top-level blocks), including deleted blocks. Null if there are none.</summary>
    Task<string?> GetLastSortKeyAsync(Guid pageId, Guid? parentBlockId, CancellationToken ct = default);

    /// <summary>The smallest sort key after <paramref name="sortKey"/> among the same siblings,
    /// including deleted blocks. Null if <paramref name="sortKey"/> is the last one. Pass "" to get the first key.</summary>
    Task<string?> GetNextSortKeyAsync(Guid pageId, Guid? parentBlockId, string sortKey, CancellationToken ct = default);

    /// <summary>Saves a new block and records the change.</summary>
    Task InsertAsync(Block block, CancellationToken ct = default);

    /// <summary>Saves changes to an existing block (including soft delete) and records what changed.</summary>
    Task UpdateAsync(Block block, CancellationToken ct = default);
}
