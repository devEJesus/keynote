namespace NetNote.Core.Abstractions;

/// <summary>Copies of the whole database, kept in a backups folder.</summary>
public interface IBackupStore
{
    /// <summary>Where the backups are (to show it to the user).</summary>
    string Folder { get; }

    /// <summary>Writes a consistent copy of the database under this file name. Safe while the app is in use.</summary>
    Task CreateAsync(string name, CancellationToken ct = default);

    /// <summary>The file names of the existing backups.</summary>
    IReadOnlyList<string> List();

    void Delete(string name);

    /// <summary>
    /// The stored files (images) the backups refer to. Backups hold only the database, so these files
    /// must be kept for a restored backup to show its images.
    /// </summary>
    Task<IReadOnlySet<string>> GetReferencedFilesAsync(CancellationToken ct = default);
}
