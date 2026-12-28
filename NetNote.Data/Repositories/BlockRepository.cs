using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;
using NetNote.Data.TypeHandlers;

namespace NetNote.Data.Repositories;

public sealed class BlockRepository(ISqliteConnectionFactory connectionFactory) : IBlockRepository
{
    private const string Entity = "block";

    // Dapper builds the Block record through its constructor, matching columns to parameters
    // BY POSITION: these aliases must stay in the exact order of Block's constructor.
    // type is stored as text ("Paragraph"); Dapper parses it back into BlockType.
    // props is JSON text; the BlockProps type handler converts it.
    private const string SelectColumns = """
        id AS Id, page_id AS PageId, parent_block_id AS ParentBlockId, type AS Type,
        content AS Content, props AS Props, sort_key AS SortKey, device_id AS DeviceId,
        created_at AS CreatedAt, updated_at AS UpdatedAt, deleted_at AS DeletedAt
        """;

    // ---------- Reads ----------

    public async Task<Block?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        return await GetByIdAsync(connection, null, id, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Block>> GetByPageAsync(Guid pageId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var blocks = await connection.QueryAsync<Block>(
            $"""
            SELECT {SelectColumns}
            FROM blocks
            WHERE page_id = @PageId
              AND deleted_at IS NULL
            ORDER BY sort_key
            """,
            new { PageId = pageId, ct }).ConfigureAwait(false);

        return blocks.AsList();
    }

    public async Task<IReadOnlyList<TaskItem>> GetTasksAsync(DateTimeOffset doneSince, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var rows = await connection.QueryAsync<TaskRow>(
            """
            SELECT b.id AS Id, b.page_id AS PageId, b.parent_block_id AS ParentBlockId, b.type AS Type,
                   b.content AS Content, b.props AS Props, b.sort_key AS SortKey, b.device_id AS DeviceId,
                   b.created_at AS CreatedAt, b.updated_at AS UpdatedAt, b.deleted_at AS DeletedAt,
                   p.title AS PageTitle, p.icon AS PageIcon
            FROM blocks b JOIN pages p ON p.id = b.page_id
            WHERE b.type = 'Todo' AND b.deleted_at IS NULL AND p.deleted_at IS NULL
              AND (coalesce(json_extract(b.props, '$.checked'), 0) = 0 OR b.updated_at >= @DoneSince)
            ORDER BY p.title COLLATE NOCASE, b.sort_key
            """,
            new { DoneSince = doneSince, ct }).ConfigureAwait(false);

        return rows.Select(r => new TaskItem(
            new Block(r.Id, r.PageId, r.ParentBlockId, r.Type, r.Content, r.Props, r.SortKey, r.DeviceId,
                r.CreatedAt, r.UpdatedAt, r.DeletedAt),
            r.PageTitle, r.PageIcon)).ToList();
    }

    public async Task<IReadOnlyList<TaskItem>> GetTasksInTreeAsync(Guid pageId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var rows = await connection.QueryAsync<TaskRow>(
            """
            WITH RECURSIVE tree(id) AS (
                SELECT id FROM pages WHERE id = @Id AND deleted_at IS NULL
                UNION ALL
                SELECT p.id FROM pages p JOIN tree t ON p.parent_id = t.id WHERE p.deleted_at IS NULL
            )
            SELECT b.id AS Id, b.page_id AS PageId, b.parent_block_id AS ParentBlockId, b.type AS Type,
                   b.content AS Content, b.props AS Props, b.sort_key AS SortKey, b.device_id AS DeviceId,
                   b.created_at AS CreatedAt, b.updated_at AS UpdatedAt, b.deleted_at AS DeletedAt,
                   p.title AS PageTitle, p.icon AS PageIcon
            FROM blocks b JOIN pages p ON p.id = b.page_id
            WHERE b.type = 'Todo' AND b.deleted_at IS NULL AND b.page_id IN (SELECT id FROM tree)
            ORDER BY p.title COLLATE NOCASE, b.sort_key
            """,
            new { Id = pageId, ct }).ConfigureAwait(false);

        return rows.Select(r => new TaskItem(
            new Block(r.Id, r.PageId, r.ParentBlockId, r.Type, r.Content, r.Props, r.SortKey, r.DeviceId,
                r.CreatedAt, r.UpdatedAt, r.DeletedAt),
            r.PageTitle, r.PageIcon)).ToList();
    }

    // Internal, not private: Dapper.AOT generates code that needs to see it
    internal sealed class TaskRow
    {
        public Guid Id { get; init; }
        public Guid PageId { get; init; }
        public Guid? ParentBlockId { get; init; }
        public NetNote.Core.Enums.BlockType Type { get; init; }
        public string Content { get; init; } = "";
        public BlockProps Props { get; init; } = BlockProps.Empty;
        public string SortKey { get; init; } = "";
        public string DeviceId { get; init; } = "";
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }
        public DateTimeOffset? DeletedAt { get; init; }
        public string PageTitle { get; init; } = "";
        public string? PageIcon { get; init; }
    }

    public async Task<IReadOnlyList<BlockPosition>> GetPositionsAsync(Guid pageId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var positions = await connection.QueryAsync<BlockPosition>(
            """
            SELECT id AS Id, parent_block_id AS ParentBlockId, sort_key AS SortKey
            FROM blocks
            WHERE page_id = @PageId AND deleted_at IS NULL
            ORDER BY sort_key
            """,
            new { PageId = pageId, ct }).ConfigureAwait(false);

        return positions.AsList();
    }

    public async Task<IReadOnlySet<string>> GetReferencedFilesAsync(CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // No parameters object: see PageRepository.GetDeletedAsync
        var names = await connection.QueryAsync<string>(
            """
            SELECT json_extract(props, '$.source') FROM blocks WHERE json_extract(props, '$.source') IS NOT NULL
            UNION
            SELECT json_extract(value, '$.source') FROM change_log
            WHERE entity = 'block' AND field = 'props' AND json_valid(value) AND json_extract(value, '$.source') IS NOT NULL
            UNION
            SELECT substr(cover, 7) FROM pages WHERE cover LIKE 'image:%'
            UNION
            SELECT substr(value, 7) FROM change_log WHERE entity = 'page' AND field = 'cover' AND value LIKE 'image:%'
            """).ConfigureAwait(false);

        return names.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<Block>> GetSubtreeAsync(Guid id, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // Recursive query: start at the block, then keep adding the children of what was found
        var blocks = await connection.QueryAsync<Block>(
            $"""
            WITH RECURSIVE subtree(id) AS (
                SELECT id FROM blocks WHERE id = @Id
                UNION ALL
                SELECT b.id FROM blocks b JOIN subtree s ON b.parent_block_id = s.id
            )
            SELECT {SelectColumns}
            FROM blocks
            WHERE id IN (SELECT id FROM subtree)
            ORDER BY sort_key
            """,
            new { Id = id, ct }).ConfigureAwait(false);

        return blocks.AsList();
    }

    public async Task<string?> GetLastSortKeyAsync(Guid pageId, Guid? parentBlockId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // Deleted blocks are included on purpose: if one is restored later,
        // its key must not collide with a new block's key.
        return await connection.ExecuteScalarAsync<string?>(
            """
            SELECT MAX(sort_key) FROM blocks
            WHERE page_id = @PageId AND parent_block_id IS @ParentBlockId  -- IS, not =, so NULL (top level) matches
            """,
            new { PageId = pageId, ParentBlockId = parentBlockId, ct }).ConfigureAwait(false);
    }

    public async Task<string?> GetNextSortKeyAsync(
        Guid pageId, Guid? parentBlockId, string sortKey, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // Deleted blocks included, same reason as above
        return await connection.ExecuteScalarAsync<string?>(
            """
            SELECT MIN(sort_key) FROM blocks
            WHERE page_id = @PageId AND parent_block_id IS @ParentBlockId
              AND sort_key > @SortKey
            """,
            new { PageId = pageId, ParentBlockId = parentBlockId, SortKey = sortKey, ct })
            .ConfigureAwait(false);
    }

    // ---------- Writes (always block + change log in one transaction) ----------

    public async Task InsertAsync(Block block, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        await connection.ExecuteAsync(
            """
            INSERT INTO blocks (id, page_id, parent_block_id, type, content, props, sort_key,
                                created_at, updated_at, deleted_at, device_id)
            VALUES (@Id, @PageId, @ParentBlockId, @Type, @Content, @Props, @SortKey,
                    @CreatedAt, @UpdatedAt, @DeletedAt, @DeviceId)
            """,
            new
            {
                block.Id,
                block.PageId,
                block.ParentBlockId,
                block.Type,     // stored by name (BlockTypeHandler)
                block.Content,
                block.Props,    // stored as JSON (BlockPropsHandler)
                block.SortKey,
                block.CreatedAt,
                block.UpdatedAt,
                block.DeletedAt,
                block.DeviceId,
                ct
            },
            transaction).ConfigureAwait(false);

        // A new block: log every field so another device can rebuild it
        var changes = new (string Field, object? Value)[]
        {
            ("page_id", block.PageId),
            ("parent_block_id", block.ParentBlockId),
            ("type", block.Type),
            ("content", block.Content),
            ("props", BlockPropsJson.Serialize(block.Props)),
            ("sort_key", block.SortKey),
            ("created_at", block.CreatedAt),
            ("deleted_at", block.DeletedAt)
        };
        await ChangeLog.WriteAsync(connection, transaction, Entity, block.Id, changes, block.UpdatedAt, block.DeviceId, ct)
            .ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Block block, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        var existing = await GetByIdAsync(connection, transaction, block.Id, ct).ConfigureAwait(false)
                       ?? throw new InvalidOperationException($"Block {block.Id} does not exist.");

        // Only log what actually changed: this lets sync merge edits per field
        var changes = Diff(existing, block).ToList();
        if (changes.Count == 0)
            return; // nothing to do; disposing the transaction rolls back (nothing was written)

        await connection.ExecuteAsync(
            """
            UPDATE blocks
            SET page_id = @PageId, parent_block_id = @ParentBlockId, type = @Type, content = @Content, props = @Props,
                sort_key = @SortKey, updated_at = @UpdatedAt, deleted_at = @DeletedAt, device_id = @DeviceId
            WHERE id = @Id
            """,
            new
            {
                block.Id,
                block.PageId,
                block.ParentBlockId,
                block.Type,     // stored by name (BlockTypeHandler)
                block.Content,
                block.Props,    // stored as JSON (BlockPropsHandler)
                block.SortKey,
                block.CreatedAt,
                block.UpdatedAt,
                block.DeletedAt,
                block.DeviceId,
                ct
            },
            transaction).ConfigureAwait(false);

        await ChangeLog.WriteAsync(connection, transaction, Entity, block.Id, changes, block.UpdatedAt, block.DeviceId, ct)
            .ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    // ---------- Helpers ----------

    private static async Task<Block?> GetByIdAsync(
        SqliteConnection connection, IDbTransaction? transaction, Guid id, CancellationToken ct)
    {
        return await connection.QuerySingleOrDefaultAsync<Block>(
            $"SELECT {SelectColumns} FROM blocks WHERE id = @Id",
            new { Id = id, ct },
            transaction).ConfigureAwait(false);
    }

    private static IEnumerable<(string Field, object? Value)> Diff(Block before, Block after)
    {
        if (before.PageId != after.PageId)               yield return ("page_id", after.PageId);
        if (before.ParentBlockId != after.ParentBlockId) yield return ("parent_block_id", after.ParentBlockId);
        if (before.Type != after.Type)                   yield return ("type", after.Type);
        if (before.Content != after.Content)             yield return ("content", after.Content);
        if (before.Props != after.Props)                 yield return ("props", BlockPropsJson.Serialize(after.Props));
        if (before.SortKey != after.SortKey)             yield return ("sort_key", after.SortKey);
        if (before.DeletedAt != after.DeletedAt)         yield return ("deleted_at", after.DeletedAt);
        // updated_at and device_id describe the change itself; they go in the log's ts/device_id
    }
}
