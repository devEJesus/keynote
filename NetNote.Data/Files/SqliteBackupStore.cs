using Dapper;
using Microsoft.Data.Sqlite;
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

    public async Task<IReadOnlySet<string>> GetReferencedFilesAsync(CancellationToken ct = default)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in List().Where(n => n.EndsWith(".db", StringComparison.OrdinalIgnoreCase)))
        {
            // Read-only, not pooled: the backup file must not stay open (it may be deleted next)
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(folder, name),
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);
            var sources = await connection.QueryAsync<string>(
                """
                SELECT json_extract(props, '$.source') FROM blocks WHERE json_extract(props, '$.source') IS NOT NULL
                UNION
                SELECT json_extract(value, '$.source') FROM change_log
                WHERE entity = 'block' AND field = 'props' AND json_valid(value) AND json_extract(value, '$.source') IS NOT NULL
                """).ConfigureAwait(false);
            names.UnionWith(sources);

            // Covers (pictures). A backup made before covers existed has no such column: nothing to find there
            var hasCovers = await connection.ExecuteScalarAsync<long>(
                "SELECT count(*) FROM pragma_table_info('pages') WHERE name = 'cover'").ConfigureAwait(false) > 0;
            if (hasCovers)
            {
                names.UnionWith(await connection.QueryAsync<string>(
                    """
                    SELECT substr(cover, 7) FROM pages WHERE cover LIKE 'image:%'
                    UNION
                    SELECT substr(value, 7) FROM change_log WHERE entity = 'page' AND field = 'cover' AND value LIKE 'image:%'
                    """).ConfigureAwait(false));
            }
        }

        return names;
    }
}
