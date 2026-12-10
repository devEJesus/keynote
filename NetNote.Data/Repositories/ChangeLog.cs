using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;

namespace NetNote.Data.Repositories;

/// <summary>
/// Writes field-level changes to the change_log table, for future sync.
/// Shared by all repositories so every entity is logged the same way.
/// </summary>
internal static class ChangeLog
{
    private const string InsertSql = """
        INSERT INTO change_log (entity, entity_id, field, value, ts, device_id)
        VALUES (@Entity, @EntityId, @Field, @Value, @Ts, @DeviceId)
        """;

    /// <summary>Logs each changed field. Must run in the same transaction as the write it describes.</summary>
    public static async Task WriteAsync(
        SqliteConnection connection, IDbTransaction transaction,
        string entity, Guid entityId,
        IEnumerable<(string Field, object? Value)> changes,
        DateTimeOffset timestamp, string deviceId, CancellationToken ct)
    {
        foreach (var (field, value) in changes)
        {
            await connection.ExecuteAsync(
                InsertSql,
                new
                {
                    Entity = entity,
                    EntityId = entityId,
                    Field = field,
                    Value = ToLogValue(value),
                    Ts = timestamp,
                    DeviceId = deviceId,
                    ct
                },
                transaction).ConfigureAwait(false);
        }
    }

    // Store every value as text, in the same format the entity tables use
    private static string? ToLogValue(object? value) => value switch
    {
        null => null,
        Guid g => g.ToString("D"),
        DateTimeOffset d => d.ToUnixTimeMilliseconds().ToString(),
        Enum e => e.ToString(), // by name, like the blocks.type column
        _ => value.ToString()
    };
}
