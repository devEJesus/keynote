namespace NetNote.Core.Abstractions;

/// <summary>
/// Files that belong to NetNote (e.g. images in pages), kept in the app's own folder
/// so they survive the original being moved or deleted, and can be synced later.
/// </summary>
public interface IFileStore
{
    /// <summary>Saves content as a new file and returns its stored name (unique; never overwrites).</summary>
    Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default);

    /// <summary>Full path of a stored file, from the name <see cref="SaveAsync"/> returned.</summary>
    string GetFullPath(string storedName);

    /// <summary>The stored files: name and when it was written.</summary>
    IReadOnlyList<(string Name, DateTimeOffset WrittenAt)> List();

    void Delete(string storedName);
}
