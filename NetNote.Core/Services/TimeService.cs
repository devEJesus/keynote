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
        var csv = new System.Text.StringBuilder("Date,Page,Start,End,Hours\n");

        foreach (var (entry, title, _) in await entries.GetBetweenAsync(from, to, ct))
        {
            var start = entry.StartedAt.ToLocalTime();
            var end = (entry.EndedAt ?? now).ToLocalTime();
            csv.Append(start.ToString("yyyy-MM-dd", invariant)).Append(',')
               .Append(Quote(title)).Append(',')
               .Append(start.ToString("HH:mm", invariant)).Append(',')
               .Append(entry.EndedAt is null ? "running" : end.ToString("HH:mm", invariant)).Append(',')
               .Append((end - start).TotalHours.ToString("0.00", invariant)).Append('\n');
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
