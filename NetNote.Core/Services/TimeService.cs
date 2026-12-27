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
            await StopAsync(ct: ct);
        }

        var now = clock.UtcNow;
        var entry = new TimeEntry(Guid.CreateVersion7(), pageId, now, null, device.Id, now, now, null);
        await entries.InsertAsync(entry, ct);
        return entry;
    }

    /// <summary>
    /// Stops the running timer, if any: now, or at <paramref name="at"/> (e.g. when you left the computer; never before
    /// it started, nor in the future). Returns the finished entry; null if there was none, or if it ended up empty
    /// (stopped where it started), in which case it's removed.
    /// </summary>
    public async Task<TimeEntry?> StopAsync(DateTimeOffset? at = null, CancellationToken ct = default)
    {
        if (await entries.GetRunningAsync(ct) is not { } running)
            return null;

        var now = clock.UtcNow;
        var end = at is { } chosen ? Clamp(chosen, running.StartedAt, now) : now;
        if (at is not null && end <= running.StartedAt)
        {
            await entries.UpdateAsync(running with { DeletedAt = now, UpdatedAt = now, DeviceId = device.Id }, ct);
            return null;
        }

        var stopped = running with { EndedAt = end, UpdatedAt = now, DeviceId = device.Id };
        await entries.UpdateAsync(stopped, ct);
        return stopped;
    }

    private static DateTimeOffset Clamp(DateTimeOffset value, DateTimeOffset min, DateTimeOffset max) =>
        value < min ? min : value > max ? max : value;

    /// <summary>
    /// Takes time out of the running entry (you were away from <paramref name="from"/> until <paramref name="until"/>):
    /// the entry ends where you left and the timer goes on from <paramref name="until"/> in a new entry on the same page.
    /// Returns the entry that ended (null if nothing was left of it) and the one that runs now; null if no timer ran.
    /// </summary>
    public async Task<(TimeEntry? Ended, TimeEntry Running)?> RemoveAwayTimeAsync(
        DateTimeOffset from, DateTimeOffset until, CancellationToken ct = default)
    {
        if (await entries.GetRunningAsync(ct) is not { } running)
            return null;

        var ended = await StopAsync(from, ct);
        var now = clock.UtcNow;
        var resumeAt = until > now ? now : until;
        var next = new TimeEntry(Guid.CreateVersion7(), running.PageId, resumeAt, null, device.Id, now, now, null);
        await entries.InsertAsync(next, ct);
        return (ended, next);
    }

    /// <summary>Saves what was done in these entries (a session can be several, around pauses); empty clears it.</summary>
    public async Task SetNoteAsync(IEnumerable<Guid> entryIds, string? note, CancellationToken ct = default)
    {
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var now = clock.UtcNow;
        foreach (var id in entryIds)
            if (await entries.GetAsync(id, ct) is { IsDeleted: false } entry)
                await entries.UpdateAsync(entry with { Note = text, UpdatedAt = now, DeviceId = device.Id }, ct);
    }

    /// <summary>Saves the note of one entry (the entries list).</summary>
    public Task SetNoteAsync(TimeEntry entry, string? note, CancellationToken ct = default) => SetNoteAsync([entry.Id], note, ct);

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

    /// <summary>Adds time worked without the timer (it was forgotten): a finished entry from start to end.</summary>
    public async Task<TimeEntry> AddEntryAsync(Guid pageId, DateTimeOffset start, DateTimeOffset end, CancellationToken ct = default)
    {
        if (end <= start)
            throw new ArgumentException("An entry must end after it starts.");

        var now = clock.UtcNow;
        var entry = new TimeEntry(Guid.CreateVersion7(), pageId, start, end, device.Id, now, now, null);
        await entries.InsertAsync(entry, ct);
        return entry;
    }

    /// <summary>Changes when an entry started and ended (e.g. the timer ran on by mistake).</summary>
    public async Task<TimeEntry> UpdateEntryAsync(TimeEntry entry, DateTimeOffset start, DateTimeOffset end, CancellationToken ct = default)
    {
        if (end <= start)
            throw new ArgumentException("An entry must end after it starts.");

        var updated = entry with { StartedAt = start, EndedAt = end, UpdatedAt = clock.UtcNow, DeviceId = device.Id };
        await entries.UpdateAsync(updated, ct);
        return updated;
    }

    /// <summary>
    /// A duration as people type it: "1h 30m", "1h", "45m", "90" (minutes), "1:30", "1.5h". Null if it isn't one.
    /// </summary>
    public static TimeSpan? ParseDuration(string text)
    {
        var t = text.Trim().ToLowerInvariant().Replace(" ", "");
        if (t.Length == 0)
            return null;

        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        if (t.Contains(':'))
        {
            var parts = t.Split(':');
            return parts.Length == 2 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m) && m < 60
                ? Positive(new TimeSpan(h, m, 0)) : null;
        }

        double hours = 0, minutes = 0;
        var match = System.Text.RegularExpressions.Regex.Match(t, @"^(?:(\d+(?:\.\d+)?)h)?(?:(\d+(?:\.\d+)?)m?)?$");
        if (!match.Success || (match.Groups[1].Length == 0 && match.Groups[2].Length == 0))
            return null;
        if (match.Groups[1].Length > 0)
            hours = double.Parse(match.Groups[1].Value, invariant);
        if (match.Groups[2].Length > 0)
            minutes = double.Parse(match.Groups[2].Value, invariant);

        return Positive(TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes));

        static TimeSpan? Positive(TimeSpan time) => time > TimeSpan.Zero ? time : null;
    }

    /// <summary>
    /// The entries of [from, to) as CSV (one line per entry: date, page, start, end, hours), for spreadsheets
    /// or invoices. Times are local; hours have two decimals with a dot.
    /// </summary>
    public async Task<string> ExportCsvAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var csv = new System.Text.StringBuilder("Date,Page,Start,End,Hours,Note\n");

        foreach (var (entry, title, _) in await entries.GetBetweenAsync(from, to, ct))
        {
            var start = entry.StartedAt.ToLocalTime();
            var end = (entry.EndedAt ?? now).ToLocalTime();
            csv.Append(start.ToString("yyyy-MM-dd", invariant)).Append(',')
               .Append(Quote(title)).Append(',')
               .Append(start.ToString("HH:mm", invariant)).Append(',')
               .Append(entry.EndedAt is null ? "running" : end.ToString("HH:mm", invariant)).Append(',')
               .Append((end - start).TotalHours.ToString("0.00", invariant)).Append(',')
               .Append(Quote(entry.Note ?? "")).Append('\n');
        }

        return csv.ToString();

        // A comma or quote in a page title would break the columns
        static string Quote(string text) =>
            text.IndexOfAny([',', '"', '\n']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>Writes <see cref="ExportCsvAsync"/> to a file (UTF-8 with a byte-order mark, so Excel reads accents).</summary>
    public async Task SaveCsvAsync(DateTimeOffset from, DateTimeOffset to, string path, CancellationToken ct = default) =>
        await File.WriteAllTextAsync(path, await ExportCsvAsync(from, to, ct), new System.Text.UTF8Encoding(true), ct);

    /// <summary>"2h 05m", "45m", "0m": how durations are shown.</summary>
    public static string Format(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours}h {time.Minutes:00}m" : $"{(int)time.TotalMinutes}m";

    /// <summary>"0:12:34": a running timer.</summary>
    public static string FormatClock(TimeSpan time) => $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}";
}
