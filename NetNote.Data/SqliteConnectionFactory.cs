using Microsoft.Data.Sqlite;
using NetNote.Core.Formatting;

namespace NetNote.Data;

public interface ISqliteConnectionFactory
{
    Task<SqliteConnection> OpenAsync(CancellationToken ct = default);
}

public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private readonly string _connectionString;

    private int _walChecked;

    public SqliteConnectionFactory(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        // Make sure the folder exists (e.g. %LocalAppData%\NetNote)
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate, // create the file if missing
            Pooling = true,                        // opening connections stays cheap
            ForeignKeys = true                     // enforce FK constraints
        }.ToString();
    }

    // WAL (readers and writers don't block each other; faster writes) is a property of the file:
    // switching once per app run is enough, instead of a PRAGMA on every connection
    private async Task EnsureWalAsync(SqliteConnection connection, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _walChecked, 1) == 1)
            return;

        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode = WAL;";
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken ct = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);
        await EnsureWalAsync(connection, ct);

        // synchronous=NORMAL: safe with WAL and much faster than FULL (it's per connection).
        // WAL itself is stored in the file (set once, see EnsureWal); waiting when the database is briefly
        // locked is done by Microsoft.Data.Sqlite (DefaultTimeout).
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA synchronous = NORMAL;";
        await command.ExecuteNonQueryAsync(ct);

        // plain_text(content): block text without Markdown markers or link URLs, for the search index
        // (see migration 6). Registered on every connection, because the search triggers use it.
        connection.CreateFunction("plain_text", (string? text) => text is null ? null : InlineMarkdown.ToPlainText(text),
            isDeterministic: true);

        return connection;
    }
}