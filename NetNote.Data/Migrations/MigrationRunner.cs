using Dapper;
using Microsoft.Data.Sqlite;

namespace NetNote.Data.Migrations;

/// <summary>Brings the database schema up to the latest version. Safe to run on every startup.</summary>
public sealed class MigrationRunner(ISqliteConnectionFactory connectionFactory)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var current = await connection.ExecuteScalarAsync<long>("PRAGMA user_version").ConfigureAwait(false);

        for (var version = (int)current + 1; version <= Migrations.All.Length; version++)
        {
            // Each migration and its version bump succeed or fail together
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            // No parameters (and so no token): Dapper.AOT 1.1.0 generates broken code for a parameters
            // object holding only the token. Migrations are short and run once at startup.
            await connection.ExecuteAsync(Migrations.All[version - 1], param: null, transaction).ConfigureAwait(false);

            // PRAGMA doesn't accept parameters; version is our own int, so this is safe
            await connection.ExecuteAsync($"PRAGMA user_version = {version}", param: null, transaction).ConfigureAwait(false);

            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }
    }
}