using NetNote.Core.Abstractions;

namespace NetNote.Core.Services;

/// <summary>A past version of a page: the end of an editing session.</summary>
public sealed record PageVersion(DateTimeOffset At, int Changes);

/// <summary>
/// Page history from the change log. Changes less than <see cref="SessionGap"/> apart count as one editing
/// session; each session's end is a version. Restoring a version writes the old values as new changes,
/// so nothing is lost: the version before the restore stays in the history too.
/// </summary>
public sealed class HistoryService(
    IHistoryRepository history, IBlockRepository blocks, PageService pages, IClock clock, IDeviceInfo device)
{
    public static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(2);

    /// <summary>Earlier versions, newest first (the current state isn't listed).</summary>
    public async Task<IReadOnlyList<PageVersion>> GetVersionsAsync(Guid pageId, CancellationToken ct = default)
    {
        var times = await history.GetChangeTimesAsync(pageId, ct);

        var versions = new List<PageVersion>();
        var count = 0;
        for (var i = 0; i < times.Count; i++)
        {
            count++;
            var sessionEnds = i == times.Count - 1 || times[i + 1] - times[i] > SessionGap;
            if (sessionEnds)
            {
                versions.Add(new PageVersion(times[i], count));
                count = 0;
            }
        }

        if (versions.Count > 0)
            versions.RemoveAt(versions.Count - 1); // the last session is what the page looks like now

        versions.Reverse();
        return versions;
    }

    /// <summary>Puts the page's title, icon and blocks back the way they were at <paramref name="at"/>.</summary>
    public async Task RestoreAsync(Guid pageId, DateTimeOffset at, CancellationToken ct = default)
    {
        var snapshot = await history.GetSnapshotAsync(pageId, at, ct)
                       ?? throw new InvalidOperationException("The page didn't exist at that time.");

        var page = await pages.GetByIdAsync(pageId, ct);
        if (page.Title != snapshot.Title)
            await pages.RenameAsync(pageId, snapshot.Title, ct);
        if (page.Icon != snapshot.Icon)
            await pages.SetIconAsync(pageId, snapshot.Icon, ct);

        var then = snapshot.Blocks.ToDictionary(b => b.Id);
        var now = clock.UtcNow;

        foreach (var id in snapshot.AllBlockIds)
        {
            if (await blocks.GetByIdAsync(id, ct) is not { } current)
                continue;

            // Blocks created after that moment are deleted; the others get their old fields back
            var target = then.TryGetValue(id, out var old)
                ? current with
                {
                    ParentBlockId = old.ParentBlockId,
                    Type = old.Type,
                    Content = old.Content,
                    Props = old.Props,
                    SortKey = old.SortKey,
                    DeletedAt = old.DeletedAt is null ? null : current.DeletedAt ?? now
                }
                : current with { DeletedAt = current.DeletedAt ?? now };

            if (target != current)
                await blocks.UpdateAsync(target with { UpdatedAt = now, DeviceId = device.Id }, ct);
        }
    }
}
