using NetNote.Core.Abstractions;
using NetNote.Core.Models;

namespace NetNote.Core.Services;

/// <summary>
/// Time tracking per page: a start/stop timer (one at a time; starting another stops the running one),
/// totals that add up subpages into their project, and a report of time per page in a period.
/// </summary>
public sealed class TimeService(ITimeRepository entries, IClock clock, IDeviceInfo device)
{
    public Task<TimeEntry?> GetRunningAsync(CancellationToken ct = default) => entries.GetRunningAsync(ct);

    /// <summary>Starts the timer on a page. A timer running elsewhere is stopped first. Returns the new entry.</summary>
    public async Task<TimeEntry> StartAsync(Guid pageId, CancellationToken ct = default)
    {
        if (await entries.GetRunningAsync(ct) is { } running)
        {
            if (running.PageId == pageId)
                return running; // already timing this page
            await StopAsync(ct);
        }

        var now = clock.UtcNow;
        var entry = new TimeEntry(Guid.CreateVersion7(), pageId, now, null, device.Id, now, now, null);
        await entries.InsertAsync(entry, ct);
        return entry;
    }

    /// <summary>Stops the running timer, if any. Returns the finished entry.</summary>
    public async Task<TimeEntry?> StopAsync(CancellationToken ct = default)
    {
        if (await entries.GetRunningAsync(ct) is not { } running)
            return null;

        var now = clock.UtcNow;
        var stopped = running with { EndedAt = now, UpdatedAt = now, DeviceId = device.Id };
        await entries.UpdateAsync(stopped, ct);
        return stopped;
    }

    /// <summary>Time spent on a page and all its subpages; a running timer counts up to now.</summary>
    public async Task<TimeSpan> GetTotalAsync(Guid pageId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        return (await entries.GetForPageTreeAsync(pageId, ct)).Aggregate(TimeSpan.Zero, (sum, e) => sum + e.Duration(now));
    }

    /// <summary>The entries of a page and its subpages, newest first (to review or remove one).</summary>
    public async Task<IReadOnlyList<TimeEntry>> GetEntriesAsync(Guid pageId, CancellationToken ct = default) =>
        (await entries.GetForPageTreeAsync(pageId, ct)).OrderByDescending(e => e.StartedAt).ToList();

    /// <summary>Removes an entry (e.g. a timer left running by mistake).</summary>
    public async Task DeleteEntryAsync(TimeEntry entry, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        await entries.UpdateAsync(entry with { DeletedAt = now, UpdatedAt = now, DeviceId = device.Id }, ct);
    }

    /// <summary>
    /// Time per page in [from, to), most first. Entries crossing the edges count only their part inside;
    /// a running timer counts up to now.
    /// </summary>
    public async Task<IReadOnlyList<PageTime>> GetReportAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var rows = await entries.GetBetweenAsync(from, to, ct);

        return rows
            .GroupBy(r => r.Entry.PageId)
            .Select(g =>
            {
                var time = g.Aggregate(TimeSpan.Zero, (sum, r) =>
                {
                    var start = r.Entry.StartedAt < from ? from : r.Entry.StartedAt;
                    var end = r.Entry.EndedAt ?? now;
                    if (end > to)
                        end = to;
                    return end > start ? sum + (end - start) : sum;
                });
                return new PageTime(g.Key, g.First().Title, g.First().Icon, time);
            })
            .Where(p => p.Time > TimeSpan.Zero)
            .OrderByDescending(p => p.Time)
            .ToList();
    }

    /// <summary>"2h 05m", "45m", "0m": how durations are shown.</summary>
    public static string Format(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours}h {time.Minutes:00}m" : $"{(int)time.TotalMinutes}m";

    /// <summary>"0:12:34": a running timer.</summary>
    public static string FormatClock(TimeSpan time) => $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}";
}
