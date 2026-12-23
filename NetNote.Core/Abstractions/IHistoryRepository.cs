using NetNote.Core.Models;

namespace NetNote.Core.Abstractions;

/// <summary>A page as it was at some moment, rebuilt from the change log.</summary>
/// <param name="Title">The page title then.</param>
/// <param name="Icon">The page icon then.</param>
/// <param name="Blocks">The blocks that existed then (DeletedAt as it was then).</param>
/// <param name="AllBlockIds">Every block that has ever been on the page, also ones created later.</param>
public sealed record PageSnapshot(string Title, string? Icon, IReadOnlyList<Block> Blocks, IReadOnlyList<Guid> AllBlockIds);

/// <summary>Reads past states of pages from the change log (see ChangeLog in the data layer).</summary>
public interface IHistoryRepository
{
    /// <summary>When the page or its blocks changed, oldest first (one entry per moment).</summary>
    Task<IReadOnlyList<DateTimeOffset>> GetChangeTimesAsync(Guid pageId, CancellationToken ct = default);

    /// <summary>The page as it was at <paramref name="at"/>, or null if it didn't exist yet.</summary>
    Task<PageSnapshot?> GetSnapshotAsync(Guid pageId, DateTimeOffset at, CancellationToken ct = default);
}
