using NetNote.Core.Abstractions;

namespace NetNote.Core.Services;

/// <summary>
/// Automatic backups: one per day (the first start of the day makes it), the newest few kept.
/// Names sort by date ("netnote-2026-12-10_093000_000.db"), so the oldest are easy to find.
/// </summary>
public sealed class BackupService(IBackupStore store, IClock clock)
{
    public const int KeepCount = 7;

    private const string Prefix = "netnote-";
    private const string Extension = ".db";

    public string Folder => store.Folder;

    /// <summary>Makes today's backup if there isn't one yet. Returns true if it made one.</summary>
    public async Task<bool> BackUpIfDueAsync(CancellationToken ct = default)
    {
        var today = Prefix + Today().ToString("yyyy-MM-dd");
        if (Backups().Any(name => name.StartsWith(today, StringComparison.Ordinal)))
            return false;

        await BackUpNowAsync(ct);
        return true;
    }

    /// <summary>Makes a backup right away, then removes the oldest beyond <see cref="KeepCount"/>.</summary>
    public async Task<string> BackUpNowAsync(CancellationToken ct = default)
    {
        var name = $"{Prefix}{Today():yyyy-MM-dd_HHmmss_fff}{Extension}";
        await store.CreateAsync(name, ct);

        foreach (var old in Backups().OrderDescending(StringComparer.Ordinal).Skip(KeepCount))
            store.Delete(old);

        return name;
    }

    // Only our own files: anything else the user put in the folder is left alone
    private IEnumerable<string> Backups() =>
        store.List().Where(name => name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith(Extension, StringComparison.Ordinal));

    // Local time: "one backup per day" should follow the user's day, not UTC's
    private DateTimeOffset Today() => clock.UtcNow.ToLocalTime();
}
