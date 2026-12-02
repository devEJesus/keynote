using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;

namespace NetNote.Data.Repositories;

public sealed class PageRepository(ISqliteConnectionFactory connectionFactory) : IPageRepository
{
    private const string Entity = "page";

    // Aliases match the Page record's constructor parameters (same names, same order)
    private const string SelectColumns = """
        id AS Id, parent_id AS ParentId, title AS Title, sort_key AS SortKey,
        device_id AS DeviceId, created_at AS CreatedAt, updated_at AS UpdatedAt,
        deleted_at AS DeletedAt
        """;

    // ---------- Reads ----------

    public async Task<Page?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        return await GetByIdAsync(connection, null, id, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Page>> GetChildrenAsync(Guid? parentId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var pages = await connection.QueryAsync<Page>(new CommandDefinition(
            $"""
            SELECT {SelectColumns}
            FROM pages
            WHERE parent_id IS @ParentId      -- IS, not =, so NULL (top level) matches
              AND deleted_at IS NULL
            ORDER BY sort_key
            """,
            new { ParentId = parentId }, cancellationToken: ct)).ConfigureAwait(false);

        return pages.AsList();
    }

    public async Task<string?> GetLastSortKeyAsync(Guid? parentId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // Deleted pages are included on purpose: if one is restored later,
        // its key must not collide with a new page's key.
        return await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT MAX(sort_key) FROM pages WHERE parent_id IS @ParentId",
            new { ParentId = parentId }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>True if <paramref name="candidateId"/> is <paramref name="ancestorId"/> or lives inside it.</summary>
    public async Task<bool> IsDescendantOrSelfAsync(Guid candidateId, Guid ancestorId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // Start at the candidate and keep following parent_id upwards.
        // If we pass through the ancestor, the candidate is inside it.
        var found = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            WITH RECURSIVE chain(id, parent_id) AS (
                SELECT id, parent_id FROM pages WHERE id = @CandidateId
                UNION ALL
                SELECT p.id, p.parent_id
                FROM pages p
                JOIN chain c ON p.id = c.parent_id
            )
            SELECT EXISTS (SELECT 1 FROM chain WHERE id = @AncestorId)
            """,
            new { CandidateId = candidateId, AncestorId = ancestorId }, cancellationToken: ct)).ConfigureAwait(false);

        return found != 0;
    }

    // ---------- Writes (always page + change log in one transaction) ----------

    public async Task InsertAsync(Page page, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO pages (id, parent_id, title, sort_key, created_at, updated_at, deleted_at, device_id)
            VALUES (@Id, @ParentId, @Title, @SortKey, @CreatedAt, @UpdatedAt, @DeletedAt, @DeviceId)
            """,
            page, transaction, cancellationToken: ct)).ConfigureAwait(false);

        // A new page: log every field so another device can rebuild it
        var changes = new (string Field, object? Value)[]
        {
            ("parent_id", page.ParentId),
            ("title", page.Title),
            ("sort_key", page.SortKey),
            ("created_at", page.CreatedAt),
            ("deleted_at", page.DeletedAt)
        };
        await LogChangesAsync(connection, transaction, page.Id, changes, page.UpdatedAt, page.DeviceId, ct).ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Page page, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        var existing = await GetByIdAsync(connection, transaction, page.Id, ct).ConfigureAwait(false)
                       ?? throw new InvalidOperationException($"Page {page.Id} does not exist.");

        // Only log what actually changed: this lets sync merge edits per field
        var changes = Diff(existing, page).ToList();
        if (changes.Count == 0)
            return; // nothing to do; disposing the transaction rolls back (nothing was written)

        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE pages
            SET parent_id = @ParentId, title = @Title, sort_key = @SortKey,
                updated_at = @UpdatedAt, deleted_at = @DeletedAt, device_id = @DeviceId
            WHERE id = @Id
            """,
            page, transaction, cancellationToken: ct)).ConfigureAwait(false);

        await LogChangesAsync(connection, transaction, page.Id, changes, page.UpdatedAt, page.DeviceId, ct).ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    // ---------- Helpers ----------

    private static async Task<Page?> GetByIdAsync(
        SqliteConnection connection, IDbTransaction? transaction, Guid id, CancellationToken ct)
    {
        return await connection.QuerySingleOrDefaultAsync<Page>(new CommandDefinition(
            $"SELECT {SelectColumns} FROM pages WHERE id = @Id",
            new { Id = id }, transaction, cancellationToken: ct)).ConfigureAwait(false);
    }

    private static IEnumerable<(string Field, object? Value)> Diff(Page before, Page after)
    {
        if (before.ParentId != after.ParentId)   yield return ("parent_id", after.ParentId);
        if (before.Title != after.Title)         yield return ("title", after.Title);
        if (before.SortKey != after.SortKey)     yield return ("sort_key", after.SortKey);
        if (before.DeletedAt != after.DeletedAt) yield return ("deleted_at", after.DeletedAt);
        // updated_at and device_id describe the change itself; they go in the log's ts/device_id
    }

    private static async Task LogChangesAsync(
        SqliteConnection connection, IDbTransaction transaction, Guid entityId,
        IEnumerable<(string Field, object? Value)> changes,
        DateTimeOffset timestamp, string deviceId, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO change_log (entity, entity_id, field, value, ts, device_id)
            VALUES (@Entity, @EntityId, @Field, @Value, @Ts, @DeviceId)
            """;

        foreach (var (field, value) in changes)
        {
            await connection.ExecuteAsync(new CommandDefinition(sql, new
            {
                Entity,
                EntityId = entityId,
                Field = field,
                Value = ToLogValue(value),
                Ts = timestamp,
                DeviceId = deviceId
            }, transaction, cancellationToken: ct)).ConfigureAwait(false);
        }
    }

    // Store every value as text, in the same format the pages table uses
    private static string? ToLogValue(object? value) => value switch
    {
        null => null,
        Guid g => g.ToString("D"),
        DateTimeOffset d => d.ToUnixTimeMilliseconds().ToString(),
        _ => value.ToString()
    };
}