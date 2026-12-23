using Dapper;
using NetNote.Core.Abstractions;
using NetNote.Core.Enums;
using NetNote.Core.Models;
using NetNote.Data.TypeHandlers;

namespace NetNote.Data.Repositories;

/// <summary>
/// Rebuilds past states from change_log: every write logs the fields it changed (with their new value
/// as text), so a field's value at a moment is its last logged value at or before that moment.
/// </summary>
public sealed class HistoryRepository(ISqliteConnectionFactory connectionFactory) : IHistoryRepository
{
    // The page's own entries and those of every block that has ever been on it
    private const string PageEntries = """
        ((entity = 'page' AND entity_id = @Id)
         OR (entity = 'block' AND entity_id IN (SELECT id FROM blocks WHERE page_id = @Id)))
        """;

    public async Task<IReadOnlyList<DateTimeOffset>> GetChangeTimesAsync(Guid pageId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var times = await connection.QueryAsync<long>(
            $"SELECT DISTINCT ts FROM change_log WHERE {PageEntries} ORDER BY ts",
            new { Id = pageId, ct }).ConfigureAwait(false);

        return times.Select(DateTimeOffset.FromUnixTimeMilliseconds).ToList();
    }

    public async Task<PageSnapshot?> GetSnapshotAsync(Guid pageId, DateTimeOffset at, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        var rows = await connection.QueryAsync<ChangeRow>(
            $"""
            SELECT entity AS Entity, entity_id AS EntityId, field AS Field, value AS Value, ts AS Ts
            FROM change_log
            WHERE {PageEntries} AND ts <= @At
            ORDER BY id
            """,
            new { Id = pageId, At = at.ToUnixTimeMilliseconds(), ct }).ConfigureAwait(false);

        var allBlockIds = await connection.QueryAsync<string>(
            "SELECT id FROM blocks WHERE page_id = @Id",
            new { Id = pageId, ct }).ConfigureAwait(false);

        // Latest value of each field, per entity (rows are in write order, so later ones win)
        var fieldsById = new Dictionary<(string Entity, string Id), Dictionary<string, string?>>();
        foreach (var row in rows)
        {
            if (!fieldsById.TryGetValue((row.Entity, row.EntityId), out var fields))
                fieldsById[(row.Entity, row.EntityId)] = fields = [];
            fields[row.Field] = row.Value;
        }

        if (!fieldsById.TryGetValue(("page", pageId.ToString("D")), out var page))
            return null; // not created yet at that moment

        var blocks = fieldsById
            .Where(e => e.Key.Entity == "block" && e.Value.ContainsKey("created_at")) // created by then
            .Select(e => ToBlock(Guid.Parse(e.Key.Id), pageId, e.Value))
            .ToList();

        return new PageSnapshot(
            page.GetValueOrDefault("title") ?? "",
            page.GetValueOrDefault("icon"),
            blocks,
            allBlockIds.Select(Guid.Parse).ToList());
    }

    // Values are logged as text in the same format as the columns (see ChangeLog.ToLogValue)
    private static Block ToBlock(Guid id, Guid pageId, Dictionary<string, string?> fields)
    {
        static DateTimeOffset? Time(string? value) =>
            value is null ? null : DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(value));

        var created = Time(fields.GetValueOrDefault("created_at")) ?? DateTimeOffset.UnixEpoch;
        return new Block(
            Id: id,
            PageId: pageId,
            ParentBlockId: fields.GetValueOrDefault("parent_block_id") is { } parent ? Guid.Parse(parent) : null,
            Type: Enum.Parse<BlockType>(fields.GetValueOrDefault("type") ?? nameof(BlockType.Paragraph)),
            Content: fields.GetValueOrDefault("content") ?? "",
            Props: BlockPropsJson.Deserialize(fields.GetValueOrDefault("props")),
            SortKey: fields.GetValueOrDefault("sort_key") ?? "",
            DeviceId: "",
            CreatedAt: created,
            UpdatedAt: created,
            DeletedAt: Time(fields.GetValueOrDefault("deleted_at")));
    }

    // Internal, not private: Dapper.AOT generates code that needs to see it
    internal sealed class ChangeRow
    {
        public string Entity { get; init; } = "";
        public string EntityId { get; init; } = "";
        public string Field { get; init; } = "";
        public string? Value { get; init; }
        public long Ts { get; init; }
    }
}
