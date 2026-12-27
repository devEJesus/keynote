using Dapper;
using Microsoft.Data.Sqlite;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;

namespace NetNote.Data.Repositories;

public sealed class TimeRepository(ISqliteConnectionFactory connectionFactory) : ITimeRepository
{
    private const string Entity = "time_entry";

    // Aliases in the order of TimeEntry's constructor
    private const string SelectColumns = """
        e.id AS Id, e.page_id AS PageId, e.started_at AS StartedAt, e.ended_at AS EndedAt, e.device_id AS DeviceId,
        e.created_at AS CreatedAt, e.updated_at AS UpdatedAt, e.deleted_at AS DeletedAt, e.note AS Note
        """;

    public async Task<TimeEntry?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<TimeEntry>(
            $"SELECT {SelectColumns} FROM time_entries e WHERE e.id = @Id", new { Id = id, ct }).ConfigureAwait(false);
    }

    public async Task<TimeEntry?> GetRunningAsync(CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // No parameters object: see PageRepository.GetDeletedAsync
        return await connection.QueryFirstOrDefaultAsync<TimeEntry>(
            $"SELECT {SelectColumns} FROM time_entries e WHERE e.ended_at IS NULL AND e.deleted_at IS NULL ORDER BY e.started_at DESC")
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TimeEntry>> GetForPageTreeAsync(Guid pageId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var entries = await connection.QueryAsync<TimeEntry>(
            $"""
            WITH RECURSIVE tree(id) AS (
                SELECT id FROM pages WHERE id = @Id
                UNION ALL
                SELECT p.id FROM pages p JOIN tree t ON p.parent_id = t.id WHERE p.deleted_at IS NULL
            )
            SELECT {SelectColumns} FROM time_entries e
            WHERE e.page_id IN (SELECT id FROM tree) AND e.deleted_at IS NULL
            ORDER BY e.started_at
            """,
            new { Id = pageId, ct }).ConfigureAwait(false);

        return entries.AsList();
    }

    public async Task<IReadOnlyList<(TimeEntry Entry, string Title, string? Icon)>> GetBetweenAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var rows = await connection.QueryAsync<EntryWithPage>(
            $"""
            SELECT {SelectColumns}, p.title AS Title, p.icon AS Icon
            FROM time_entries e JOIN pages p ON p.id = e.page_id
            WHERE e.deleted_at IS NULL AND e.started_at < @To AND (e.ended_at IS NULL OR e.ended_at > @From)
            ORDER BY e.started_at
            """,
            new { From = from, To = to, ct }).ConfigureAwait(false);

        return rows.Select(r => (new TimeEntry(r.Id, r.PageId, r.StartedAt, r.EndedAt, r.DeviceId, r.CreatedAt, r.UpdatedAt, r.DeletedAt, r.Note),
            r.Title, r.Icon)).ToList();
    }

    public async Task InsertAsync(TimeEntry entry, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        await connection.ExecuteAsync(
            """
            INSERT INTO time_entries (id, page_id, started_at, ended_at, created_at, updated_at, deleted_at, device_id, note)
            VALUES (@Id, @PageId, @StartedAt, @EndedAt, @CreatedAt, @UpdatedAt, @DeletedAt, @DeviceId, @Note)
            """,
            new
            {
                entry.Id, entry.PageId, entry.StartedAt, entry.EndedAt, entry.CreatedAt, entry.UpdatedAt,
                entry.DeletedAt, entry.DeviceId, entry.Note, ct
            },
            transaction).ConfigureAwait(false);

        var changes = new (string Field, object? Value)[]
        {
            ("page_id", entry.PageId),
            ("started_at", entry.StartedAt),
            ("ended_at", entry.EndedAt),
            ("created_at", entry.CreatedAt),
            ("deleted_at", entry.DeletedAt),
            ("note", entry.Note)
        };
        await ChangeLog.WriteAsync(connection, transaction, Entity, entry.Id, changes, entry.UpdatedAt, entry.DeviceId, ct)
            .ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task UpdateAsync(TimeEntry entry, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        var existing = await connection.QuerySingleOrDefaultAsync<TimeEntry>(
            $"SELECT {SelectColumns} FROM time_entries e WHERE e.id = @Id",
            new { entry.Id, ct }, transaction).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Time entry {entry.Id} does not exist.");

        var changes = new List<(string Field, object? Value)>();
        if (existing.StartedAt != entry.StartedAt) changes.Add(("started_at", entry.StartedAt));
        if (existing.EndedAt != entry.EndedAt) changes.Add(("ended_at", entry.EndedAt));
        if (existing.DeletedAt != entry.DeletedAt) changes.Add(("deleted_at", entry.DeletedAt));
        if (existing.Note != entry.Note) changes.Add(("note", entry.Note));
        if (changes.Count == 0)
            return;

        await connection.ExecuteAsync(
            """
            UPDATE time_entries
            SET started_at = @StartedAt, ended_at = @EndedAt, updated_at = @UpdatedAt, deleted_at = @DeletedAt, device_id = @DeviceId,
                note = @Note
            WHERE id = @Id
            """,
            new { entry.Id, entry.StartedAt, entry.EndedAt, entry.UpdatedAt, entry.DeletedAt, entry.DeviceId, entry.Note, ct },
            transaction).ConfigureAwait(false);

        await ChangeLog.WriteAsync(connection, transaction, Entity, entry.Id, changes, entry.UpdatedAt, entry.DeviceId, ct)
            .ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    // Internal, not private: Dapper.AOT generates code that needs to see it
    internal sealed class EntryWithPage
    {
        public Guid Id { get; init; }
        public Guid PageId { get; init; }
        public DateTimeOffset StartedAt { get; init; }
        public DateTimeOffset? EndedAt { get; init; }
        public string DeviceId { get; init; } = "";
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }
        public DateTimeOffset? DeletedAt { get; init; }
        public string? Note { get; init; }
        public string Title { get; init; } = "";
        public string? Icon { get; init; }
    }
}
