namespace NetNote.Data.Migrations;

/// <summary>
/// Schema changes, in order. Index + 1 = schema version.
/// Append only: never edit a migration that has already run; add a new one.
/// </summary>
internal static class Migrations
{
    public static readonly string[] All =
    [
        // 1: pages + change log
        """
        CREATE TABLE pages (
            id          TEXT    NOT NULL PRIMARY KEY,   -- Guid v7, "D" format
            parent_id   TEXT    NULL,                   -- null = top level
            title       TEXT    NOT NULL,
            sort_key    TEXT    NOT NULL,               -- fractional index, compared ordinally (BINARY collation)
            created_at  INTEGER NOT NULL,               -- Unix ms, UTC
            updated_at  INTEGER NOT NULL,
            deleted_at  INTEGER NULL,                   -- soft delete
            device_id   TEXT    NOT NULL
        ) STRICT;

        -- GetChildrenAsync (WHERE parent_id IS ? ORDER BY sort_key) and GetLastSortKeyAsync (MAX(sort_key))
        CREATE INDEX ix_pages_parent_sort ON pages (parent_id, sort_key);

        CREATE TABLE change_log (
            id          INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, -- never reused: usable as a sync cursor
            entity      TEXT    NOT NULL,               -- 'page'
            entity_id   TEXT    NOT NULL,
            field       TEXT    NOT NULL,               -- 'title', 'parent_id', ...
            value       TEXT    NULL,
            ts          INTEGER NOT NULL,               -- Unix ms
            device_id   TEXT    NOT NULL
        ) STRICT;

        CREATE INDEX ix_change_log_entity ON change_log (entity, entity_id);
        """
    ];
}