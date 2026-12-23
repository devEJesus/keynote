using NetNote.Core.Abstractions;

namespace NetNote.Core.Services;

/// <summary>
/// Removes stored files (images) that nothing refers to any more: not a block, not a deleted block, not an
/// older version in the history, not a backup. Files only become unused when their pages are deleted for good (or never
/// were used, e.g. an image picked and then replaced right away and its history purged).
/// </summary>
public sealed class FileCleanupService(IFileStore files, IBlockRepository blocks, IBackupStore backups, IClock clock)
{
    /// <summary>Newer files are kept: one may have just been saved for a block that isn't written yet.</summary>
    public static readonly TimeSpan MinimumAge = TimeSpan.FromDays(1);

    /// <summary>Deletes the unused files; returns how many.</summary>
    public async Task<int> DeleteUnusedAsync(CancellationToken ct = default)
    {
        var used = new HashSet<string>(await blocks.GetReferencedFilesAsync(ct), StringComparer.OrdinalIgnoreCase);
        used.UnionWith(await backups.GetReferencedFilesAsync(ct));
        var cutoff = clock.UtcNow - MinimumAge;

        var deleted = 0;
        foreach (var (name, writtenAt) in files.List())
        {
            if (used.Contains(name) || writtenAt > cutoff)
                continue;

            files.Delete(name);
            deleted++;
        }

        return deleted;
    }
}
