using NetNote.Core.Abstractions;

namespace NetNote.Data.Files;

/// <summary>Stores files in a local folder (next to the database), each under a new unique name.</summary>
public sealed class LocalFileStore : IFileStore
{
    private readonly string _directory;

    public LocalFileStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
    }

    public async Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_directory);

        // New Guid v7 per file: never collides with or overwrites an existing file
        var storedName = Guid.CreateVersion7().ToString("N") + extension.ToLowerInvariant();
        var targetPath = Path.Combine(_directory, storedName);

        await using var target = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write);
        await target.WriteAsync(content, ct).ConfigureAwait(false);

        return storedName;
    }

    public IReadOnlyList<(string Name, DateTimeOffset WrittenAt)> List() =>
        Directory.Exists(_directory)
            ? new DirectoryInfo(_directory).EnumerateFiles()
                .Select(f => (f.Name, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)))
                .ToList()
            : [];

    public void Delete(string storedName) => File.Delete(GetFullPath(storedName));

    // GetFileName strips any folder parts, so a stored name can never point outside the store
    public string GetFullPath(string storedName) => Path.Combine(_directory, Path.GetFileName(storedName));
}
