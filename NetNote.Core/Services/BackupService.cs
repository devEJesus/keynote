using NetNote.Core.Abstractions;

namespace NetNote.Core.Services;

/// <summary>
/// Automatic backups: one per day (the first start of the day makes it), the newest few kept.
/// Names sort by date ("netnote-2026-12-10_093000_000.db"), so the oldest are easy to find.
/// </summary>
public sealed class BackupService(IBackupStore store, IClock clock)
{
    /// <summary>How many backups are kept unless the settings say otherwise.</summary>
    public const int KeepCount = 7;

    private const string Prefix = "netnote-";
    private const string Extension = ".db";

    public string Folder => store.Folder;

    /// <summary>
    /// Makes a backup if the last one is <paramref name="everyDays"/> days old or more (1 = one a day, 7 = weekly).
    /// Returns true if it made one.
    /// </summary>
    public async Task<bool> BackUpIfDueAsync(int everyDays = 1, int keep = KeepCount, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(Today().Date);
        var last = Backups()
            .Select(name => DateOnly.TryParseExact(name.AsSpan(Prefix.Length, 10), "yyyy-MM-dd", out var day) ? day : (DateOnly?)null)
            .Max();
        if (last is { } lastDay && today.DayNumber - lastDay.DayNumber < Math.Max(1, everyDays))
            return false;

        await BackUpNowAsync(keep, ct);
        return true;
    }

    /// <summary>Makes a backup right away, then removes the oldest beyond <paramref name="keep"/>.</summary>
    public async Task<string> BackUpNowAsync(int keep = KeepCount, CancellationToken ct = default)
    {
        var name = $"{Prefix}{Today():yyyy-MM-dd_HHmmss_fff}{Extension}";
        await store.CreateAsync(name, ct);

        foreach (var old in Backups().OrderDescending(StringComparer.Ordinal).Skip(Math.Max(1, keep)))
            store.Delete(old);

        return name;
    }

    /// <summary>How many backups there are, and when the newest was made (local time), for the settings page.</summary>
    public (int Count, DateTimeOffset? Latest) Describe()
    {
        var names = Backups().Order(StringComparer.Ordinal).ToList();
        if (names.Count == 0)
            return (0, null);

        var stamp = names[^1].AsSpan(Prefix.Length, 17); // yyyy-MM-dd_HHmmss
        return DateTime.TryParseExact(stamp, "yyyy-MM-dd_HHmmss", null, System.Globalization.DateTimeStyles.AssumeLocal, out var at)
            ? (names.Count, new DateTimeOffset(at))
            : (names.Count, null);
    }

    // Only our own files: anything else the user put in the folder is left alone
    private IEnumerable<string> Backups() =>
        store.List().Where(name => name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith(Extension, StringComparison.Ordinal));

    // Local time: "one backup per day" should follow the user's day, not UTC's
    private DateTimeOffset Today() => clock.UtcNow.ToLocalTime();
}
