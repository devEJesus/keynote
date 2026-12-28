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
        deleted_at AS DeletedAt, icon AS Icon, is_favorite AS IsFavorite, cover AS Cover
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

        var pages = await connection.QueryAsync<Page>(
            $"""
            SELECT {SelectColumns}
            FROM pages
            WHERE parent_id IS @ParentId      -- IS, not =, so NULL (top level) matches
              AND deleted_at IS NULL
            ORDER BY sort_key
            """,
            new { ParentId = parentId, ct }).ConfigureAwait(false);

        return pages.AsList();
    }

    public async Task<IReadOnlyList<Page>> SearchTitlesAsync(string text, int limit, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // instr() instead of LIKE: no need to escape % and _ in what the user typed
        var pages = await connection.QueryAsync<Page>(
            $"""
            SELECT {SelectColumns} FROM pages
            WHERE deleted_at IS NULL AND instr(lower(title), lower(@Text)) > 0
            ORDER BY title COLLATE NOCASE
            LIMIT @Limit
            """,
            new { Text = text, Limit = limit, ct }).ConfigureAwait(false);

        return pages.AsList();
    }

    public async Task<IReadOnlyList<Page>> GetPagesMentioningAsync(string url, Guid exceptPageId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var pages = await connection.QueryAsync<Page>(
            $"""
            SELECT {SelectColumns} FROM pages
            WHERE deleted_at IS NULL AND id <> @ExceptId
              AND id IN (SELECT page_id FROM blocks WHERE deleted_at IS NULL AND instr(content, @Url) > 0)
            ORDER BY title COLLATE NOCASE
            """,
            new { Url = url, ExceptId = exceptPageId, ct }).ConfigureAwait(false);

        return pages.AsList();
    }

    public async Task<IReadOnlyList<Page>> GetFavoritesAsync(CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // No parameters object: see GetDeletedAsync
        var pages = await connection.QueryAsync<Page>(
            $"SELECT {SelectColumns} FROM pages WHERE is_favorite = 1 AND deleted_at IS NULL ORDER BY title COLLATE NOCASE")
            .ConfigureAwait(false);

        return pages.AsList();
    }

    public async Task<Page?> FindChildByTitleAsync(Guid? parentId, string title, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        return await connection.QueryFirstOrDefaultAsync<Page>(
            $"""
            SELECT {SelectColumns} FROM pages
            WHERE parent_id IS @ParentId AND title = @Title AND deleted_at IS NULL
            ORDER BY sort_key
            """,
            new { ParentId = parentId, Title = title, ct }).ConfigureAwait(false);
    }

    public async Task<string?> GetLastSortKeyAsync(Guid? parentId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // Deleted pages are included on purpose: if one is restored later,
        // its key must not collide with a new page's key.
        return await connection.ExecuteScalarAsync<string?>(
            "SELECT MAX(sort_key) FROM pages WHERE parent_id IS @ParentId",
            new { ParentId = parentId, ct }).ConfigureAwait(false);
    }

    public async Task<string?> GetNextSortKeyAsync(Guid? parentId, string sortKey, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // Deleted pages included, same reason as GetLastSortKeyAsync
        return await connection.ExecuteScalarAsync<string?>(
            "SELECT MIN(sort_key) FROM pages WHERE parent_id IS @ParentId AND sort_key > @SortKey",
            new { ParentId = parentId, SortKey = sortKey, ct }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Guid>> GetPathAsync(Guid id, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // Walk up parent_id from the page; depth 0 = the page itself, so the highest depth is the root
        var ids = await connection.QueryAsync<Guid>(
            """
            WITH RECURSIVE chain(id, parent_id, depth) AS (
                SELECT id, parent_id, 0 FROM pages WHERE id = @Id
                UNION ALL
                SELECT p.id, p.parent_id, c.depth + 1
                FROM pages p
                JOIN chain c ON p.id = c.parent_id
            )
            SELECT id FROM chain ORDER BY depth DESC
            """,
            new { Id = id, ct }).ConfigureAwait(false);

        return ids.AsList();
    }

    public async Task<IReadOnlyList<Page>> GetDeletedAsync(CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // No parameters object: Dapper.AOT 1.1.0 generates broken code for one holding only the token,
        // so this short query isn't cancellable
        var pages = await connection.QueryAsync<Page>(
            $"SELECT {SelectColumns} FROM pages WHERE deleted_at IS NOT NULL ORDER BY deleted_at DESC").ConfigureAwait(false);

        return pages.AsList();
    }

    /// <summary>True if <paramref name="candidateId"/> is <paramref name="ancestorId"/> or lives inside it.</summary>
    public async Task<bool> IsDescendantOrSelfAsync(Guid candidateId, Guid ancestorId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // Start at the candidate and keep following parent_id upwards.
        // If we pass through the ancestor, the candidate is inside it.
        var found = await connection.ExecuteScalarAsync<long>(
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
            new { CandidateId = candidateId, AncestorId = ancestorId, ct }).ConfigureAwait(false);

        return found != 0;
    }

    public async Task PurgeAsync(Guid id, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        // The page and everything below it, once, in a temp table the deletes below can use
        await connection.ExecuteAsync(
            """
            CREATE TEMP TABLE purge_pages AS
            WITH RECURSIVE subtree(id) AS (
                SELECT id FROM pages WHERE id = @Id
                UNION ALL
                SELECT p.id FROM pages p JOIN subtree s ON p.parent_id = s.id
            )
            SELECT id FROM subtree;

            DELETE FROM change_log WHERE entity = 'block'
                AND entity_id IN (SELECT id FROM blocks WHERE page_id IN (SELECT id FROM purge_pages));
            DELETE FROM change_log WHERE entity = 'page' AND entity_id IN (SELECT id FROM purge_pages);
            DELETE FROM change_log WHERE entity = 'time_entry'
                AND entity_id IN (SELECT id FROM time_entries WHERE page_id IN (SELECT id FROM purge_pages));
            DELETE FROM time_entries WHERE page_id IN (SELECT id FROM purge_pages);
            DELETE FROM search WHERE page_id IN (SELECT id FROM purge_pages);
            DELETE FROM blocks WHERE page_id IN (SELECT id FROM purge_pages);
            DELETE FROM pages WHERE id IN (SELECT id FROM purge_pages);

            DROP TABLE purge_pages;
            """,
            new { Id = id, ct },
            transaction).ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    // ---------- Writes (always page + change log in one transaction) ----------

    public async Task InsertAsync(Page page, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        await connection.ExecuteAsync(
            """
            INSERT INTO pages (id, parent_id, title, sort_key, created_at, updated_at, deleted_at, device_id, icon, is_favorite, cover)
            VALUES (@Id, @ParentId, @Title, @SortKey, @CreatedAt, @UpdatedAt, @DeletedAt, @DeviceId, @Icon, @IsFavorite, @Cover)
            """,
            new
            {
                page.Id, page.ParentId, page.Title, page.SortKey, page.CreatedAt, page.UpdatedAt, page.DeletedAt, page.DeviceId,
                page.Icon, page.IsFavorite, page.Cover, ct
            },
            transaction).ConfigureAwait(false);

        // A new page: log every field so another device can rebuild it
        var changes = new (string Field, object? Value)[]
        {
            ("parent_id", page.ParentId),
            ("title", page.Title),
            ("sort_key", page.SortKey),
            ("created_at", page.CreatedAt),
            ("deleted_at", page.DeletedAt),
            ("icon", page.Icon),
            ("is_favorite", page.IsFavorite ? 1 : 0),
            ("cover", page.Cover)
        };
        await ChangeLog.WriteAsync(connection, transaction, Entity, page.Id, changes, page.UpdatedAt, page.DeviceId, ct).ConfigureAwait(false);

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

        await connection.ExecuteAsync(
            """
            UPDATE pages
            SET parent_id = @ParentId, title = @Title, sort_key = @SortKey,
                updated_at = @UpdatedAt, deleted_at = @DeletedAt, device_id = @DeviceId,
                icon = @Icon, is_favorite = @IsFavorite, cover = @Cover
            WHERE id = @Id
            """,
            new
            {
                page.Id, page.ParentId, page.Title, page.SortKey, page.CreatedAt, page.UpdatedAt, page.DeletedAt, page.DeviceId,
                page.Icon, page.IsFavorite, page.Cover, ct
            },
            transaction).ConfigureAwait(false);

        await ChangeLog.WriteAsync(connection, transaction, Entity, page.Id, changes, page.UpdatedAt, page.DeviceId, ct).ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    // ---------- Helpers ----------

    private static async Task<Page?> GetByIdAsync(
        SqliteConnection connection, IDbTransaction? transaction, Guid id, CancellationToken ct)
    {
        return await connection.QuerySingleOrDefaultAsync<Page>(
            $"SELECT {SelectColumns} FROM pages WHERE id = @Id",
            new { Id = id, ct },
            transaction).ConfigureAwait(false);
    }

    private static IEnumerable<(string Field, object? Value)> Diff(Page before, Page after)
    {
        if (before.ParentId != after.ParentId)   yield return ("parent_id", after.ParentId);
        if (before.Title != after.Title)         yield return ("title", after.Title);
        if (before.SortKey != after.SortKey)     yield return ("sort_key", after.SortKey);
        if (before.DeletedAt != after.DeletedAt) yield return ("deleted_at", after.DeletedAt);
        if (before.Icon != after.Icon)           yield return ("icon", after.Icon);
        if (before.IsFavorite != after.IsFavorite) yield return ("is_favorite", after.IsFavorite ? 1 : 0);
        if (before.Cover != after.Cover)         yield return ("cover", after.Cover);
        // updated_at and device_id describe the change itself; they go in the log's ts/device_id
    }
}
