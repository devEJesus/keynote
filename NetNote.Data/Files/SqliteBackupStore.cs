using Dapper;
using NetNote.Core.Abstractions;

namespace NetNote.Data.Files;

/// <summary>
/// Backups with SQLite's VACUUM INTO: it writes a compact, consistent copy of the database
/// from a normal connection, so the app keeps working while it runs (unlike copying the file,
/// which can catch it mid-write and misses what's still in the WAL file).
/// </summary>
public sealed class SqliteBackupStore(ISqliteConnectionFactory connectionFactory, string folder) : IBackupStore
{
    public string Folder => folder;

    public async Task CreateAsync(string name, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);

        // VACUUM INTO refuses to overwrite; write a temp file, then move it into place,
        // so a crash halfway never leaves a broken file under a real backup name
        var tempPath = path + ".tmp";
        File.Delete(tempPath);

        await using (var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false))
        {
            await connection.ExecuteAsync("VACUUM INTO @Path", new { Path = tempPath, ct }).ConfigureAwait(false);
        }

        File.Move(tempPath, path, overwrite: true);
    }

    public IReadOnlyList<string> List() =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>().ToList()
            : [];

    public void Delete(string name) => File.Delete(Path.Combine(folder, name));
}
