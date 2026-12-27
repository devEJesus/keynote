using NetNote.Core.Models;

namespace NetNote.Core.Abstractions;

public interface ITimeRepository
{
    /// <summary>One entry by id (including a deleted one); null if it doesn't exist.</summary>
    Task<TimeEntry?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>The entry whose timer is running, if any (there is at most one).</summary>
    Task<TimeEntry?> GetRunningAsync(CancellationToken ct = default);

    /// <summary>Non-deleted entries of a page and all its subpages (at any depth).</summary>
    Task<IReadOnlyList<TimeEntry>> GetForPageTreeAsync(Guid pageId, CancellationToken ct = default);

    /// <summary>Non-deleted entries that overlap [from, to), with their page's title and icon.</summary>
    Task<IReadOnlyList<(TimeEntry Entry, string Title, string? Icon)>> GetBetweenAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default);

    Task InsertAsync(TimeEntry entry, CancellationToken ct = default);

    Task UpdateAsync(TimeEntry entry, CancellationToken ct = default);
}
