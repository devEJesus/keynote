using NetNote.Core.Abstractions;
using NetNote.Core.Enums;
using NetNote.Core.Import;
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
    internal static readonly HashSet<string> ImageExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp" };

    /// <summary>All non-deleted blocks of a page, ordered by sort key.
    /// Nested blocks are included; group them by <see cref="Block.ParentBlockId"/>.</summary>
    public Task<IReadOnlyList<Block>> GetByPageAsync(Guid pageId, CancellationToken ct = default) =>
        blocks.GetByPageAsync(pageId, ct);

    /// <summary>Where each block of a page sits (parent, order); see IBlockRepository.GetPositionsAsync.</summary>
    public Task<IReadOnlyList<BlockPosition>> GetPositionsAsync(Guid pageId, CancellationToken ct = default) =>
        blocks.GetPositionsAsync(pageId, ct);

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

    /// <summary>Sets or removes (null) a to-do's due date and returns the saved version.</summary>
    public async Task<Block> SetDueAsync(Guid id, DateOnly? due, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Todo)
            throw new InvalidOperationException($"Block {id} is not a to-do.");

        return await UpdatePropsAsync(block, block.Props with { Due = due is { } date ? Formatting.DueDates.ToStorage(date) : null }, ct);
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

    /// <summary>
    /// Saves blocks read from Markdown (paste, import). Top-level ones go after <paramref name="afterBlockId"/>
    /// at its level, in order (or at the end of the page when it's null); deeper ones are nested in the block
    /// before them. <paramref name="imageFile"/> turns an image's link into a local file to store, or null to
    /// leave the image block empty. Returns the saved blocks in order.
    /// </summary>
    public async Task<IReadOnlyList<Block>> InsertParsedAsync(
        Guid pageId, Guid? afterBlockId, IReadOnlyList<ParsedBlock> parsed,
        Func<string, string?>? imageFile = null, CancellationToken ct = default)
    {
        var saved = new List<Block>(parsed.Count);
        var lastAtDepth = new List<Block>(); // the last block saved at each depth: the parent for deeper ones
        Block? previousTop = afterBlockId is { } afterId ? await GetExistingAsync(afterId, ct) : null;

        foreach (var item in parsed)
        {
            var depth = Math.Min(item.Depth, lastAtDepth.Count); // a level can't be skipped
            Block block;
            if (depth == 0)
            {
                block = previousTop is null
                    ? await CreateAsync(pageId, item.Type, item.Content, ct: ct)
                    : await InsertAfterAsync(previousTop.Id, item.Type, item.Content, ct);
                previousTop = block;
            }
            else
            {
                block = await CreateAsync(pageId, item.Type, item.Content, lastAtDepth[depth - 1].Id, ct);
            }

            // The type's props (heading level, checkbox, table cells...); NormalizeProps drops what doesn't apply
            if (item.Type != BlockType.Image)
                block = await UpdatePropsAsync(block, NormalizeProps(item.Type, item.Props), ct);
            else if (item.Props.Source is { } link && imageFile?.Invoke(link) is { } file && File.Exists(file))
                block = await SetImageAsync(block.Id, file, ct);

            lastAtDepth.RemoveRange(depth, lastAtDepth.Count - depth);
            lastAtDepth.Add(block);
            saved.Add(block);
        }

        return saved;
    }

    /// <summary>
    /// Copies every block of a page into another page (templates, duplicates): new ids, same order and nesting,
    /// same props. Images point at the same stored files (files are never changed, only added).
    /// </summary>
    public async Task CopyBlocksAsync(Guid fromPageId, Guid toPageId, CancellationToken ct = default)
    {
        var source = await blocks.GetByPageAsync(fromPageId, ct);
        var ids = source.Select(b => b.Id).ToHashSet();
        var children = source.ToLookup(b => b.ParentBlockId is { } p && ids.Contains(p) ? b.ParentBlockId : null);
        var newIds = new Dictionary<Guid, Guid>();
        var now = clock.UtcNow;

        // Parents before their children, so a copy's parent always exists when it's inserted
        async Task CopyLevelAsync(Guid? parentId)
        {
            foreach (var block in children[parentId])
            {
                var copy = block with
                {
                    Id = Guid.CreateVersion7(),
                    PageId = toPageId,
                    ParentBlockId = parentId is { } p ? newIds[p] : null,
                    DeviceId = device.Id,
                    CreatedAt = now,
                    UpdatedAt = now,
                    DeletedAt = null
                };
                newIds[block.Id] = copy.Id;
                await blocks.InsertAsync(copy, ct);
                await CopyLevelAsync(block.Id);
            }
        }

        await CopyLevelAsync(null);
    }

    /// <summary>
    /// Copies a block and everything nested in it, right after the block at the same level: new ids, same type, text and props
    /// (images point at the same stored file). Returns the copies, the copy of the block first and parents before their children.
    /// </summary>
    public async Task<IReadOnlyList<Block>> DuplicateAsync(Guid id, CancellationToken ct = default)
    {
        var source = await GetExistingAsync(id, ct);
        var subtree = await blocks.GetSubtreeAsync(id, ct);
        var children = subtree.ToLookup(b => b.ParentBlockId);
        var nextKey = await blocks.GetNextSortKeyAsync(source.PageId, source.ParentBlockId, source.SortKey, ct);
        var now = clock.UtcNow;
        var copies = new List<Block>();

        async Task CopyAsync(Block original, Guid? parentId, string sortKey)
        {
            var copy = original with
            {
                Id = Guid.CreateVersion7(),
                ParentBlockId = parentId,
                SortKey = sortKey,
                DeviceId = device.Id,
                CreatedAt = now,
                UpdatedAt = now,
                DeletedAt = null
            };
            copies.Add(copy);
            await blocks.InsertAsync(copy, ct);

            foreach (var child in children[original.Id])
                await CopyAsync(child, copy.Id, child.SortKey); // nested blocks keep their order among themselves
        }

        await CopyAsync(source, source.ParentBlockId, SortKey.Between(source.SortKey, nextKey));
        return copies;
    }

    /// <summary>Sets a code block's language (null = plain text) and returns the saved version.</summary>
    public async Task<Block> SetCodeLanguageAsync(Guid id, string? language, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Code)
            throw new InvalidOperationException($"Block {id} is not a code block.");

        language = string.IsNullOrWhiteSpace(language) ? null : language.Trim().ToLowerInvariant();
        return await UpdatePropsAsync(block, block.Props with { Language = language }, ct);
    }

    /// <summary>Sets a callout's emoji and returns the saved version.</summary>
    public async Task<Block> SetCalloutIconAsync(Guid id, string icon, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(icon);

        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Callout)
            throw new InvalidOperationException($"Block {id} is not a callout.");

        return await UpdatePropsAsync(block, block.Props with { Icon = icon.Trim() }, ct);
    }

    /// <summary>Sets a callout's emoji and colour together (a preset), or just its colour (null icon keeps it); returns the saved version.</summary>
    public async Task<Block> SetCalloutAsync(Guid id, string? icon, string? tone, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Callout)
            throw new InvalidOperationException($"Block {id} is not a callout.");

        var props = block.Props with
        {
            Icon = string.IsNullOrWhiteSpace(icon) ? block.Props.Icon : icon.Trim(),
            Tone = Formatting.ToneNames.IsTone(tone) ? tone : null
        };
        return await UpdatePropsAsync(block, props, ct);
    }

    /// <summary>Collapses or expands a toggle block and returns the saved version.</summary>
    public async Task<Block> SetCollapsedAsync(Guid id, bool collapsed, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Toggle)
            throw new InvalidOperationException($"Block {id} is not a toggle.");

        return await UpdatePropsAsync(block, block.Props with { Collapsed = collapsed }, ct);
    }

    /// <summary>
    /// Soft-deletes a block and everything nested in it (all get the same DeletedAt,
    /// which is how <see cref="RestoreAsync"/> knows what was deleted together).
    /// </summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await GetExistingAsync(id, ct);
        var now = clock.UtcNow;

        foreach (var block in await blocks.GetSubtreeAsync(id, ct))
        {
            if (!block.IsDeleted)
                await blocks.UpdateAsync(block with { DeletedAt = now, UpdatedAt = now, DeviceId = device.Id }, ct);
        }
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

        // Nested blocks deleted together with it come back too (ones deleted earlier on their own stay deleted)
        foreach (var nested in await blocks.GetSubtreeAsync(id, ct))
        {
            if (nested.Id != id && nested.DeletedAt == block.DeletedAt)
                await blocks.UpdateAsync(nested with { DeletedAt = null, UpdatedAt = now, DeviceId = device.Id }, ct);
        }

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

        // Widths set by dragging only fit while the columns are the same ones: adding or removing a column starts over
        var widths = block.Props.Widths is { } w && w.Length == columns ? w : null;
        return await UpdatePropsAsync(block, block.Props with { Rows = copy, Widths = widths }, ct);
    }

    /// <summary>The narrowest share of the table a column can be given by dragging.</summary>
    public const double MinColumnShare = 0.03;

    /// <summary>
    /// Sets how a table's width is shared by its columns (one number per column, any scale: only the proportions count), or null
    /// to go back to automatic widths. Returns the saved block.
    /// </summary>
    public async Task<Block> SetTableWidthsAsync(Guid id, IReadOnlyList<double>? widths, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        if (block.Type != BlockType.Table)
            throw new InvalidOperationException($"Block {id} is not a table.");

        double[]? shares = null;
        if (widths is not null)
        {
            var columns = block.Props.Rows?[0].Length ?? 0;
            if (widths.Count != columns)
                throw new ArgumentException($"The table has {columns} columns, not {widths.Count}.", nameof(widths));
            if (widths.Any(w => !double.IsFinite(w) || w <= 0))
                throw new ArgumentException("Each column needs a width above zero.", nameof(widths));

            var total = widths.Sum();
            shares = widths.Select(w => Math.Round(Math.Max(w / total, MinColumnShare), 4)).ToArray(); // never a sliver
        }

        return await UpdatePropsAsync(block, block.Props with { Widths = shares }, ct);
    }

    // ---------- Nesting ----------

    /// <summary>
    /// Tab: nests a block under the block right above it at the same level (as its last child).
    /// Its own nested blocks come along. Fails if there's no block above at the same level.
    /// </summary>
    public async Task<Block> IndentAsync(Guid id, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        var siblings = await SiblingsAsync(block, ct);
        var previous = siblings.LastOrDefault(b => string.CompareOrdinal(b.SortKey, block.SortKey) < 0)
                       ?? throw new InvalidOperationException("There is no block above to nest this one under.");

        var lastKey = await blocks.GetLastSortKeyAsync(block.PageId, previous.Id, ct);
        return await SetPositionAsync(block, previous.Id, SortKey.After(lastKey), ct);
    }

    /// <summary>
    /// Shift+Tab: moves a nested block one level up, right after the block it was in.
    /// The blocks that came after it at its old level become its children, so nothing changes place on screen.
    /// </summary>
    public async Task<Block> OutdentAsync(Guid id, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);
        if (block.ParentBlockId is not { } parentId)
            throw new InvalidOperationException("The block is not nested.");

        var parent = await GetExistingAsync(parentId, ct);
        var following = (await SiblingsAsync(block, ct))
            .Where(b => string.CompareOrdinal(b.SortKey, block.SortKey) > 0)
            .ToList();

        // The following siblings go after the block's own children, in their order
        var key = await blocks.GetLastSortKeyAsync(block.PageId, block.Id, ct);
        foreach (var sibling in following)
        {
            key = SortKey.After(key);
            await SetPositionAsync(sibling, block.Id, key, ct);
        }

        var nextKey = await blocks.GetNextSortKeyAsync(block.PageId, parent.ParentBlockId, parent.SortKey, ct);
        return await SetPositionAsync(block, parent.ParentBlockId, SortKey.Between(parent.SortKey, nextKey), ct);
    }

    /// <summary>
    /// Moves a block (with what's nested in it) under another parent (null = top level), right after
    /// <paramref name="afterBlockId"/> among that parent's children, or first when it's null.
    /// </summary>
    public async Task<Block> MoveAsync(Guid id, Guid? parentBlockId, Guid? afterBlockId, CancellationToken ct = default)
    {
        var block = await GetExistingAsync(id, ct);

        if (parentBlockId is { } parentId)
        {
            var parent = await GetExistingAsync(parentId, ct);
            if (parent.PageId != block.PageId)
                throw new InvalidOperationException("Blocks can only be moved within their page.");
            if ((await blocks.GetSubtreeAsync(id, ct)).Any(b => b.Id == parentId))
                throw new InvalidOperationException("A block can't be moved into itself.");
        }

        string? previousKey = null;
        if (afterBlockId is { } afterId)
        {
            var after = await GetExistingAsync(afterId, ct);
            if (after.PageId != block.PageId || after.ParentBlockId != parentBlockId)
                throw new InvalidOperationException("The block to insert after must be a child of the new parent.");
            previousKey = after.SortKey;
        }

        var nextKey = await blocks.GetNextSortKeyAsync(block.PageId, parentBlockId, previousKey ?? "", ct);
        if (nextKey == block.SortKey && block.ParentBlockId == parentBlockId)
            return block; // already right there

        return await SetPositionAsync(block, parentBlockId, SortKey.Between(previousKey, nextKey), ct);
    }

    /// <summary>Adds a block as the first child of another (Enter on a block that has nested blocks).</summary>
    public async Task<Block> InsertFirstChildAsync(
        Guid parentBlockId, BlockType type, string? content = null, CancellationToken ct = default)
    {
        EnsureDefined(type);

        var parent = await GetExistingAsync(parentBlockId, ct);
        var firstKey = await blocks.GetNextSortKeyAsync(parent.PageId, parent.Id, "", ct);

        var block = NewBlock(parent.PageId, parent.Id, type, content, SortKey.Before(firstKey));
        await blocks.InsertAsync(block, ct);
        return block;
    }

    /// <summary>
    /// Puts blocks back at positions they had before (undo/redo of nesting and moves).
    /// The positions must come from this page's own earlier state.
    /// </summary>
    public async Task SetPositionsAsync(IReadOnlyList<BlockPosition> positions, CancellationToken ct = default)
    {
        foreach (var position in positions)
            await SetPositionAsync(await GetExistingAsync(position.Id, ct), position.ParentBlockId, position.SortKey, ct);
    }

    private async Task<Block> SetPositionAsync(Block block, Guid? parentBlockId, string sortKey, CancellationToken ct)
    {
        if (block.ParentBlockId == parentBlockId && block.SortKey == sortKey)
            return block;

        var moved = block with
        {
            ParentBlockId = parentBlockId,
            SortKey = sortKey,
            UpdatedAt = clock.UtcNow,
            DeviceId = device.Id
        };
        await blocks.UpdateAsync(moved, ct);
        return moved;
    }

    // The non-deleted blocks at the same level, ordered
    private async Task<List<Block>> SiblingsAsync(Block block, CancellationToken ct) =>
        (await blocks.GetByPageAsync(block.PageId, ct))
            .Where(b => b.ParentBlockId == block.ParentBlockId && b.Id != block.Id)
            .ToList();

    /// <summary>Full path of a stored file, e.g. an image block's <see cref="BlockProps.Source"/>.</summary>
    public string GetFilePath(string storedName) => files.GetFullPath(storedName);

    // ---------- Helpers ----------

    public const string DefaultCalloutIcon = "\U0001F4A1"; // light bulb

    private const int MinHeadingLevel = 1;
    private const int MaxHeadingLevel = 3;

    /// <summary>Keeps only the props that apply to <paramref name="type"/>, filling in defaults.</summary>
    private static BlockProps NormalizeProps(BlockType type, BlockProps? props) => type switch
    {
        BlockType.Heading => new BlockProps
        {
            Level = Math.Clamp(props?.Level ?? MinHeadingLevel, MinHeadingLevel, MaxHeadingLevel)
        },
        BlockType.Todo => new BlockProps { Checked = props?.Checked ?? false, Due = props?.Due },
        BlockType.Image => new BlockProps { Source = props?.Source },
        BlockType.Table => TableProps(props),
        BlockType.Callout => new BlockProps
        {
            Icon = props?.Icon ?? DefaultCalloutIcon,
            Tone = Formatting.ToneNames.IsTone(props?.Tone) ? props!.Tone : null
        },
        BlockType.Code => new BlockProps { Language = props?.Language },
        BlockType.Toggle => new BlockProps { Collapsed = props?.Collapsed ?? false },
        _ => BlockProps.Empty
    };

    private static BlockProps TableProps(BlockProps? props)
    {
        var rows = props?.Rows ?? NewTable(rows: 3, columns: 3);
        var widths = props?.Widths is { } w && w.Length == rows[0].Length ? w : null;
        return new BlockProps { Rows = rows, Widths = widths };
    }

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
