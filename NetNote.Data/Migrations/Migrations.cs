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
        """,

        // 2: blocks (page content)
        """
        CREATE TABLE blocks (
            id              TEXT    NOT NULL PRIMARY KEY,   -- Guid v7
            page_id         TEXT    NOT NULL,
            parent_block_id TEXT    NULL,                   -- null = top level of the page
            type            TEXT    NOT NULL,               -- BlockType name: 'Paragraph', 'Heading', ...
            content         TEXT    NOT NULL,
            sort_key        TEXT    NOT NULL,               -- fractional index among siblings
            created_at      INTEGER NOT NULL,               -- Unix ms, UTC
            updated_at      INTEGER NOT NULL,
            deleted_at      INTEGER NULL,                   -- soft delete
            device_id       TEXT    NOT NULL
        ) STRICT;

        -- GetByPageAsync (WHERE page_id = ?), GetLastSortKeyAsync / GetNextSortKeyAsync (siblings by sort_key)
        CREATE INDEX ix_blocks_page_parent_sort ON blocks (page_id, parent_block_id, sort_key);
        """,

        // 3: per-type block data (todo checked, heading level, image source) as JSON
        """
        ALTER TABLE blocks ADD COLUMN props TEXT NOT NULL DEFAULT '{}';
        """,

        // 4: full-text search over page titles and block text (FTS5), kept up to date by triggers
        """
        CREATE VIRTUAL TABLE search USING fts5(
            kind UNINDEXED,     -- 'page' or 'block'
            item_id UNINDEXED,  -- page id or block id
            page_id UNINDEXED,  -- the page to open
            text,
            tokenize = 'unicode61 remove_diacritics 2'  -- case- and accent-insensitive: "cafe" finds "Café"
        );

        -- The searchable text of a block: its content, or for tables every cell (the strings in props.rows)
        CREATE VIEW block_search_text AS
        SELECT b.id, b.page_id,
               CASE WHEN b.type = 'Table'
                    THEN (SELECT group_concat(value, ' ') FROM json_tree(b.props, '$.rows') WHERE type = 'text')
                    ELSE b.content END AS text
        FROM blocks b
        WHERE b.deleted_at IS NULL;

        -- Fill the index with what already exists
        INSERT INTO search (kind, item_id, page_id, text)
        SELECT 'page', id, id, title FROM pages WHERE deleted_at IS NULL;
        INSERT INTO search (kind, item_id, page_id, text)
        SELECT 'block', id, page_id, text FROM block_search_text WHERE text <> '';

        -- Keep it up to date: re-index a row whenever it's written (soft deletes just drop it)
        CREATE TRIGGER pages_search_insert AFTER INSERT ON pages BEGIN
            INSERT INTO search (kind, item_id, page_id, text)
            SELECT 'page', new.id, new.id, new.title WHERE new.deleted_at IS NULL;
        END;
        CREATE TRIGGER pages_search_update AFTER UPDATE ON pages BEGIN
            DELETE FROM search WHERE kind = 'page' AND item_id = old.id;
            INSERT INTO search (kind, item_id, page_id, text)
            SELECT 'page', new.id, new.id, new.title WHERE new.deleted_at IS NULL;
        END;
        CREATE TRIGGER blocks_search_insert AFTER INSERT ON blocks BEGIN
            INSERT INTO search (kind, item_id, page_id, text)
            SELECT 'block', id, page_id, text FROM block_search_text WHERE id = new.id AND text <> '';
        END;
        CREATE TRIGGER blocks_search_update AFTER UPDATE ON blocks BEGIN
            DELETE FROM search WHERE kind = 'block' AND item_id = old.id;
            INSERT INTO search (kind, item_id, page_id, text)
            SELECT 'block', id, page_id, text FROM block_search_text WHERE id = new.id AND text <> '';
        END;
        """,

        // 5: page icon (an emoji) and favorites
        """
        ALTER TABLE pages ADD COLUMN icon TEXT;
        ALTER TABLE pages ADD COLUMN is_favorite INTEGER NOT NULL DEFAULT 0;
        CREATE INDEX ix_pages_favorite ON pages (is_favorite) WHERE is_favorite = 1;
        """,

        // 6: search the text as it reads: without Markdown markers, and without link URLs
        //    (before, "page" matched every block with a link to a page: netnote://page/...).
        //    plain_text() is a C# function registered on each connection (SqliteConnectionFactory).
        """
        DROP VIEW block_search_text;
        CREATE VIEW block_search_text AS
        SELECT b.id, b.page_id,
               CASE WHEN b.type = 'Table'
                    THEN (SELECT group_concat(value, ' ') FROM json_tree(b.props, '$.rows') WHERE type = 'text')
                    WHEN b.type = 'Code' THEN b.content
                    ELSE plain_text(b.content) END AS text
        FROM blocks b
        WHERE b.deleted_at IS NULL;

        DELETE FROM search WHERE kind = 'block';
        INSERT INTO search (kind, item_id, page_id, text)
        SELECT 'block', id, page_id, text FROM block_search_text WHERE text <> '';
        """,

        // 7: time tracking: each entry is one start/stop period of work on a page
        """
        CREATE TABLE time_entries (
            id          TEXT    NOT NULL PRIMARY KEY,
            page_id     TEXT    NOT NULL,
            started_at  INTEGER NOT NULL,   -- Unix ms
            ended_at    INTEGER NULL,       -- NULL while the timer runs
            created_at  INTEGER NOT NULL,
            updated_at  INTEGER NOT NULL,
            deleted_at  INTEGER NULL,
            device_id   TEXT    NOT NULL
        ) STRICT;

        CREATE INDEX ix_time_entries_page ON time_entries (page_id, started_at);
        CREATE INDEX ix_time_entries_started ON time_entries (started_at);
        """,

        // 8: projects: a page marked as one, with a status, a deadline and a time budget
        """
        CREATE TABLE projects (
            page_id         TEXT    NOT NULL PRIMARY KEY,
            status          TEXT    NOT NULL,   -- Planned, Active, OnHold, Done
            deadline        TEXT    NULL,       -- yyyy-MM-dd
            budget_minutes  INTEGER NULL,
            created_at      INTEGER NOT NULL,
            updated_at      INTEGER NOT NULL,
            deleted_at      INTEGER NULL,       -- set when the page stops being a project
            device_id       TEXT    NOT NULL
        ) STRICT;
        """,

        // 9: a note on a time entry: what was done in that period
        """
        ALTER TABLE time_entries ADD COLUMN note TEXT NULL;
        """,

        // 10: a page's cover: "gradient:<name>" or "image:<stored file>"
        """
        ALTER TABLE pages ADD COLUMN cover TEXT NULL;
        """
    ];
}