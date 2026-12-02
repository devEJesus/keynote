using Microsoft.Data.Sqlite;

namespace NetNote.Data;

public interface ISqliteConnectionFactory
{
    Task<SqliteConnection> OpenAsync(CancellationToken ct = default);
}

public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private readonly string _connectionString;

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

    public async Task<SqliteConnection> OpenAsync(CancellationToken ct = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        // Settings applied to every connection:
        // - WAL: readers and writers don't block each other; faster writes.
        //   (Stored in the file, so after the first time this is a no-op.)
        // - synchronous=NORMAL: safe with WAL and much faster than FULL.
        // - busy_timeout: wait up to 5s instead of failing if the DB is briefly locked.
        await using var command = connection.CreateCommand();
        command.CommandText = """
                              PRAGMA journal_mode = WAL;
                              PRAGMA synchronous = NORMAL;
                              PRAGMA busy_timeout = 5000;
                              """;
        await command.ExecuteNonQueryAsync(ct);

        return connection;
    }
}