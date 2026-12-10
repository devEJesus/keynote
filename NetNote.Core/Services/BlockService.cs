using NetNote.Core.Abstractions;
using NetNote.Core.Enums;
using NetNote.Core.Models;
using SortKey = NetNote.Core.Ordering.SortKey;

namespace NetNote.Core.Services;

/// <summary>
/// Business rules for the blocks that make up a page's content:
/// ordering (sort keys), nesting within the same page, soft delete, what each block type may hold.
/// </summary>
public sealed class BlockService(
    IBlockRepository blocks, IFileStore files, IImageCompressor images, IClock clock, IDeviceInfo device)
{
    // Table size limits: keep a table something you can read on one screen-ish
    public const int MaxTableRows = 100;
    public const int MaxTableColumns = 20;

    // Formats the image block accepts (the ones the UI can display)
    private static readonly HashSet<string> ImageExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp" };

    /// <summary>All non-deleted blocks of a page, ordered by sort key.
    /// Nested blocks are included; group them by <see cref="Block.ParentBlockId"/>.</summary>
    public Task<IReadOnlyList<Block>> GetByPageAsync(Guid pageId, CancellationToken ct = default) =>
        blocks.GetByPageAsync(pageId, ct);

    /// <summary>Adds a block at the end of a page, or at the end of a parent block's children.</summary>
    public async Task<Block> CreateAsync(
        Guid pageId, BlockType type, string? content = null, Guid? parentBlockId = null, CancellationToken ct = default)
    {
        EnsureDefined(type);

        if (parentBlockId is { } parentId)
        {
            // A block can only be nested inside a block of the same page
            var parent = await GetExistingAsync(parentId, ct);
            if (parent.PageId != pageId)
                throw new InvalidOperationException($"Block {parentId} belongs to another page.");
        }

        var lastKey = await blocks.GetLastSortKeyAsync(pageId, parentBlockId, ct);

        var block = NewBlock(pageId, parentBlockId, type, content, SortKey.After(lastKey));
        await blocks.InsertAsync(block, ct);
        return block;
    }

    /// <summary>Adds a block right after an existing one, at the same level (e.g. pressing Enter in the editor).</summary>
    public async Task<Block> InsertAfterAsync(
        Guid afterBlockId, BlockType type, string? content = null, CancellationToken ct = default)
    {
        EnsureDefined(type);

        var after = await GetExistingAsync(afterBlockId, ct);
        var nextKey = await blocks.GetNextSortKeyAsync(after.PageId, after.ParentBlockId, after.SortKey, ct);

        // Between the block and its next sibling (or at the end if it's the last one)
        var block = NewBlock(after.PageId, after.ParentBlockId, type, content, SortKey.Between(after.SortKey, nextKey));
        await blocks.InsertAsync(block, ct);
        return block;
    }

    /// <summary>
    /// Moves a block among its siblings: right after <paramref name="afterBlockId"/>,
    /// or to the top when it's null. Returns the saved block.
    /// </summary>
    public async Task<Block> MoveAfterAsync(Guid id, Guid? afterBlockId, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        if (afterBlockId == id)
            return block;

        string? previousKey = null;
        if (afterBlockId is { } afterId)
        {
            var after = await GetExistingAsync(afterId, ct);
            if (after.PageId != block.PageId || after.ParentBlockId != block.ParentBlockId)
                throw new InvalidOperationException("Blocks can only be reordered among their siblings.");
            previousKey = after.SortKey;
        }

        // "" asks for the first key, so a null "after" means "before everything"
        var nextKey = await blocks.GetNextSortKeyAsync(block.PageId, block.ParentBlockId, previousKey ?? "", ct);
        if (nextKey == block.SortKey)
            return block; // already right there

        var moved = block with
        {
            SortKey = SortKey.Between(previousKey, nextKey),
            UpdatedAt = clock.UtcNow,
            DeviceId = device.Id
        };
        await blocks.UpdateAsync(moved, ct);
        return moved;
    }

    /// <summary>Replaces a block's text and returns the saved version.</summary>
    public async Task<Block> UpdateContentAsync(Guid id, string? content, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);

        // Text is stored as typed: no trimming, whitespace can be intentional
        var newContent = content ?? "";
        if (!HasText(block.Type) && newContent.Length > 0)
            throw new InvalidOperationException($"A {block.Type} block has no text.");

        if (block.Content == newContent)
            return block; // nothing changed: no write, no change log entry

        var updated = block with { Content = newContent, UpdatedAt = clock.UtcNow, DeviceId = device.Id };
        await blocks.UpdateAsync(updated, ct);
        return updated;
    }

    /// <summary>Changes a block's type (e.g. paragraph to heading) and returns the saved version.</summary>
    public async Task<Block> ChangeTypeAsync(Guid id, BlockType type, CancellationToken ct = default)
    {
        EnsureDefined(type);

        var block = await GetExistingAsync(id, ct);
        if (block.Type == type)
            return block;

        var updated = block with
        {
            Type = type,
            Content = HasText(type) ? block.Content : "", // dividers and tables have no text
            Props = NormalizeProps(type, block.Props), // keep what still applies, e.g. an image's source
            UpdatedAt = clock.UtcNow,
            DeviceId = device.Id
        };
        await blocks.UpdateAsync(updated, ct);
        return updated;
    }

    /// <summary>Checks or unchecks a todo block and returns the saved version.</summary>
    public async Task<Block> SetCheckedAsync(Guid id, bool isChecked, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Todo)
            throw new InvalidOperationException($"Block {id} is not a todo.");

        return await UpdatePropsAsync(block, block.Props with { Checked = isChecked }, ct);
    }

    /// <summary>Sets a heading's level (1 = largest, 3 = smallest) and returns the saved version.</summary>
    public async Task<Block> SetHeadingLevelAsync(Guid id, int level, CancellationToken ct = default)
    {
        if (level is < MinHeadingLevel or > MaxHeadingLevel)
            throw new ArgumentOutOfRangeException(nameof(level), level, $"Heading level must be {MinHeadingLevel}-{MaxHeadingLevel}.");

        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Heading)
            throw new InvalidOperationException($"Block {id} is not a heading.");

        return await UpdatePropsAsync(block, block.Props with { Level = level }, ct);
    }

    /// <summary>Soft-deletes a block (sets DeletedAt). Nested blocks are left as they are.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        var now = clock.UtcNow;

        var deleted = block with { DeletedAt = now, UpdatedAt = now, DeviceId = device.Id };
        await blocks.UpdateAsync(deleted, ct);
    }

    /// <summary>
    /// Brings a deleted block back with the same id, at its old place (deleted blocks keep their sort key,
    /// and new keys never reuse it). If the block it was nested in is gone, it comes back at the top level.
    /// Returns the saved block.
    /// </summary>
    public async Task<Block> RestoreAsync(Guid id, CancellationToken ct = default)
    {
        var block = await blocks.GetByIdAsync(id, ct)
                    ?? throw new InvalidOperationException($"Block {id} does not exist.");
        if (!block.IsDeleted)
            return block;

        var parentId = block.ParentBlockId;
        var sortKey = block.SortKey;
        if (parentId is { } pid && await blocks.GetByIdAsync(pid, ct) is not { IsDeleted: false })
        {
            parentId = null;
            sortKey = SortKey.After(await blocks.GetLastSortKeyAsync(block.PageId, null, ct));
        }

        var now = clock.UtcNow;
        var restored = block with
        {
            ParentBlockId = parentId,
            SortKey = sortKey,
            DeletedAt = null,
            UpdatedAt = now,
            DeviceId = device.Id
        };
        await blocks.UpdateAsync(restored, ct);
        return restored;
    }

    /// <summary>
    /// Sets an image block's picture: compresses the file (smaller size, efficient format) and saves
    /// the result in NetNote's file store, so the page keeps working if the original moves.
    /// Returns the saved block.
    /// </summary>
    public async Task<Block> SetImageAsync(Guid id, string sourceFilePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);

        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Image)
            throw new InvalidOperationException($"Block {id} is not an image.");

        if (!ImageExtensions.Contains(Path.GetExtension(sourceFilePath)))
            throw new InvalidOperationException($"Unsupported image format: {Path.GetFileName(sourceFilePath)}.");

        // The old file is kept: the change log (and a future undo/restore) may still point at it
        var image = await images.CompressAsync(sourceFilePath, ct);
        var storedName = await files.SaveAsync(image.Data, image.Extension, ct);
        return await UpdatePropsAsync(block, block.Props with { Source = storedName }, ct);
    }

    /// <summary>
    /// Replaces a table's cells and returns the saved block. The first row is the header.
    /// All rows must have the same number of cells.
    /// </summary>
    public async Task<Block> UpdateTableAsync(Guid id, string[][] rows, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rows);

        if (rows.Length is 0 or > MaxTableRows)
            throw new ArgumentOutOfRangeException(nameof(rows), $"A table has 1-{MaxTableRows} rows.");

        var columns = rows[0].Length;
        if (columns is 0 or > MaxTableColumns)
            throw new ArgumentOutOfRangeException(nameof(rows), $"A table has 1-{MaxTableColumns} columns.");

        if (rows.Any(row => row is null || row.Length != columns))
            throw new ArgumentException("All rows of a table must have the same number of cells.", nameof(rows));

        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Table)
            throw new InvalidOperationException($"Block {id} is not a table.");

        // Copy, so later changes to the caller's arrays can't change the saved block
        var copy = rows.Select(row => row.Select(cell => cell ?? "").ToArray()).ToArray();
        return await UpdatePropsAsync(block, block.Props with { Rows = copy }, ct);
    }

    /// <summary>Full path of a stored file, e.g. an image block's <see cref="BlockProps.Source"/>.</summary>
    public string GetFilePath(string storedName) => files.GetFullPath(storedName);

    // ---------- Helpers ----------

    private const int MinHeadingLevel = 1;
    private const int MaxHeadingLevel = 3;

    /// <summary>Keeps only the props that apply to <paramref name="type"/>, filling in defaults.</summary>
    private static BlockProps NormalizeProps(BlockType type, BlockProps? props) => type switch
    {
        BlockType.Heading => new BlockProps
        {
            Level = Math.Clamp(props?.Level ?? MinHeadingLevel, MinHeadingLevel, MaxHeadingLevel)
        },
        BlockType.Todo => new BlockProps { Checked = props?.Checked ?? false },
        BlockType.Image => new BlockProps { Source = props?.Source },
        BlockType.Table => new BlockProps { Rows = props?.Rows ?? NewTable(rows: 3, columns: 3) },
        _ => BlockProps.Empty
    };

    private static string[][] NewTable(int rows, int columns) =>
        Enumerable.Range(0, rows).Select(_ => Enumerable.Repeat("", columns).ToArray()).ToArray();

    /// <summary>Dividers and tables have no text of their own (a table's text is in its cells).</summary>
    private static bool HasText(BlockType type) => type is not (BlockType.Divider or BlockType.Table);

    private async Task<Block> UpdatePropsAsync(Block block, BlockProps props, CancellationToken ct)
    {
        if (block.Props == props) // compares values, table cells included (see BlockProps.Equals)
            return block;

        var updated = block with { Props = props, UpdatedAt = clock.UtcNow, DeviceId = device.Id };
        await blocks.UpdateAsync(updated, ct);
        return updated;
    }

    private Block NewBlock(Guid pageId, Guid? parentBlockId, BlockType type, string? content, string sortKey)
    {
        var now = clock.UtcNow;

        return new Block(
            Id: Guid.CreateVersion7(),
            PageId: pageId,
            ParentBlockId: parentBlockId,
            Type: type,
            Content: HasText(type) ? content ?? "" : "",
            Props: NormalizeProps(type, null),
            SortKey: sortKey,
            DeviceId: device.Id,
            CreatedAt: now,
            UpdatedAt: now,
            DeletedAt: null);
    }

    private async Task<Block> GetExistingAsync(Guid id, CancellationToken ct)
    {
        var block = await blocks.GetByIdAsync(id, ct);
        if (block is null || block.IsDeleted)
            throw new InvalidOperationException($"Block {id} does not exist.");

        return block;
    }

    // Enums accept any int via casts, e.g. (BlockType)42; refuse those before they reach the database
    private static void EnsureDefined(BlockType type)
    {
        if (!Enum.IsDefined(type))
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown block type.");
    }
}
