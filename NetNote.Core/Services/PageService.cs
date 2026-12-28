using System.Globalization;
using NetNote.Core.Abstractions;
using NetNote.Core.Formatting;
using NetNote.Core.Models;
using SortKey = NetNote.Core.Ordering.SortKey;

namespace NetNote.Core.Services;

public sealed class PageService(
    IPageRepository pages, IClock clock, IDeviceInfo device, IFileStore files, IImageCompressor images)
{
    public async Task<Page?> CreateAsync(string? title, Guid? parentId)
    {
        var now = clock.UtcNow;
        var lastKey = await pages.GetLastSortKeyAsync(parentId);

        var page = new Page(
            Id: Guid.CreateVersion7(),
            ParentId: parentId,
            Title: NormalizeTitle(title),
            SortKey: SortKey.After(lastKey),
            CreatedAt: now,
            UpdatedAt: now,
            DeletedAt: null,
            DeviceId: device.Id);

        await pages.InsertAsync(page);
        return page;
    }

    /// <summary>Non-deleted children of a page, ordered by sort key. Null = top-level pages.</summary>
    public Task<IReadOnlyList<Page>> GetChildrenAsync(Guid? parentId, CancellationToken ct = default) =>
        pages.GetChildrenAsync(parentId, ct);

    /// <summary>True if the page has at least one non-deleted child.</summary>
    public async Task<bool> HasChildrenAsync(Guid pageId, CancellationToken ct = default)
    {
        // Loads the children just to count them; a dedicated EXISTS query in the repository would be cheaper
        var children = await pages.GetChildrenAsync(pageId, ct);
        return children.Count > 0;
    }

    /// <summary>Renames a page and returns the saved version (with the normalized title).</summary>
    public async Task<Page> RenameAsync(Guid id, string? title, CancellationToken ct = default)
    {
        var page = await GetExistingAsync(id, ct);

        var renamed = page with
        {
            Title = NormalizeTitle(title),
            UpdatedAt = clock.UtcNow,
            DeviceId = device.Id
        };

        await pages.UpdateAsync(renamed, ct);
        return renamed;
    }

    /// <summary>Soft-deletes a page (sets DeletedAt). Its children are left as they are.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var page = await GetExistingAsync(id, ct);
        var now = clock.UtcNow;

        var deleted = page with
        {
            DeletedAt = now,
            UpdatedAt = now,
            DeviceId = device.Id
        };

        await pages.UpdateAsync(deleted, ct);
    }

    /// <summary>
    /// Moves a page under a new parent (null = top level), right after <paramref name="afterSiblingId"/>
    /// (null = as the first child). A page can't be moved into itself or into one of its own subpages.
    /// </summary>
    public async Task<Page> MoveAsync(Guid id, Guid? newParentId, Guid? afterSiblingId, CancellationToken ct = default)
    {
        var page = await GetExistingAsync(id, ct);

        if (newParentId is { } parentId)
        {
            await GetExistingAsync(parentId, ct);
            if (await pages.IsDescendantOrSelfAsync(parentId, id, ct))
                throw new InvalidOperationException("A page can't be moved into itself or its own subpages.");
        }

        string? previousKey = null;
        if (afterSiblingId is { } siblingId)
        {
            var sibling = await GetExistingAsync(siblingId, ct);
            if (sibling.ParentId != newParentId)
                throw new InvalidOperationException($"Page {siblingId} is not under the target parent.");
            if (siblingId == id)
                return page; // "after itself": already there

            previousKey = sibling.SortKey;
        }

        // "" asks for the first key, so a null sibling means "before everything"
        var nextKey = await pages.GetNextSortKeyAsync(newParentId, previousKey ?? "", ct);
        if (nextKey == page.SortKey && page.ParentId == newParentId)
            return page; // the next key is this page itself: it's already in that spot

        var moved = page with
        {
            ParentId = newParentId,
            SortKey = SortKey.Between(previousKey, nextKey),
            UpdatedAt = clock.UtcNow,
            DeviceId = device.Id
        };
        await pages.UpdateAsync(moved, ct);
        return moved;
    }

    /// <summary>Ids from the top-level ancestor down to the page (used to reveal a page in the tree).</summary>
    public Task<IReadOnlyList<Guid>> GetPathAsync(Guid id, CancellationToken ct = default) =>
        pages.GetPathAsync(id, ct);

    /// <summary>Pages in the trash (deleted), most recently deleted first.</summary>
    public Task<IReadOnlyList<Page>> GetTrashAsync(CancellationToken ct = default) =>
        pages.GetDeletedAsync(ct);

    /// <summary>
    /// Takes a page out of the trash; its subpages come back with it.
    /// If its parent is gone (deleted), it's restored at the top level instead.
    /// </summary>
    public async Task<Page> RestoreAsync(Guid id, CancellationToken ct = default)
    {
        var page = await pages.GetByIdAsync(id, ct)
                   ?? throw new InvalidOperationException($"Page {id} does not exist.");
        if (!page.IsDeleted)
            return page;

        var parentId = page.ParentId;
        var sortKey = page.SortKey;
        if (parentId is { } pid && await pages.GetByIdAsync(pid, ct) is not { IsDeleted: false })
        {
            parentId = null;
            sortKey = SortKey.After(await pages.GetLastSortKeyAsync(null, ct));
        }

        var restored = page with
        {
            ParentId = parentId,
            SortKey = sortKey,
            DeletedAt = null,
            UpdatedAt = clock.UtcNow,
            DeviceId = device.Id
        };
        await pages.UpdateAsync(restored, ct);
        return restored;
    }

    // ---------- Icon, favorites ----------

    /// <summary>Sets the page's icon (one emoji, or null to remove it) and returns the saved page.</summary>
    public async Task<Page> SetIconAsync(Guid id, string? icon, CancellationToken ct = default)
    {
        icon = string.IsNullOrWhiteSpace(icon) ? null : icon.Trim();
        if (icon is { Length: > MaxIconLength })
            throw new ArgumentException("An icon is a single emoji.", nameof(icon));

        var page = await GetExistingAsync(id, ct);
        return await SaveAsync(page, page with { Icon = icon }, ct);
    }

    // ---------- Cover ----------

    /// <summary>
    /// Sets the page's cover: a gradient (<see cref="Covers.Gradient"/>), an image already stored (<see cref="Covers.Image"/>), or
    /// null for none. Returns the saved page.
    /// </summary>
    public async Task<Page> SetCoverAsync(Guid id, string? cover, CancellationToken ct = default)
    {
        cover = string.IsNullOrWhiteSpace(cover) ? null : cover.Trim();
        if (cover is not null && !Covers.IsValid(cover))
            throw new ArgumentException("Not a cover this app can show.", nameof(cover));

        var page = await GetExistingAsync(id, ct);
        return await SaveAsync(page, page with { Cover = cover }, ct);
    }

    /// <summary>A picture from a file as the page's cover: compressed and stored like an image block's. Returns the saved page.</summary>
    public async Task<Page> SetCoverImageAsync(Guid id, string sourceFilePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);
        if (!BlockService.ImageExtensions.Contains(Path.GetExtension(sourceFilePath)))
            throw new InvalidOperationException($"Unsupported image format: {Path.GetFileName(sourceFilePath)}.");

        // The old picture is kept (the history may still refer to it); the cleanup removes it once nothing does
        var image = await images.CompressAsync(sourceFilePath, ct);
        var stored = await files.SaveAsync(image.Data, image.Extension, ct);
        return await SetCoverAsync(id, Covers.Image(stored), ct);
    }

    /// <summary>Full path of a stored cover picture.</summary>
    public string GetFilePath(string storedName) => files.GetFullPath(storedName);

    public async Task<Page> SetFavoriteAsync(Guid id, bool isFavorite, CancellationToken ct = default)
    {
        var page = await GetExistingAsync(id, ct);
        return await SaveAsync(page, page with { IsFavorite = isFavorite }, ct);
    }

    public Task<IReadOnlyList<Page>> GetFavoritesAsync(CancellationToken ct = default) =>
        pages.GetFavoritesAsync(ct);

    // ---------- Links between pages ----------

    /// <summary>Pages to offer when linking ("[[" in the editor): titles containing the text.</summary>
    public Task<IReadOnlyList<Page>> SearchTitlesAsync(string text, int limit = 10, CancellationToken ct = default) =>
        pages.SearchTitlesAsync(text.Trim(), limit, ct);

    /// <summary>Backlinks: the pages that link to this one.</summary>
    public Task<IReadOnlyList<Page>> GetBacklinksAsync(Guid pageId, CancellationToken ct = default) =>
        pages.GetPagesMentioningAsync(PageLinks.UrlFor(pageId), pageId, ct);

    /// <summary>Deletes a page in the trash for good, with its subpages and their blocks. Not undoable.</summary>
    public async Task DeleteForeverAsync(Guid id, CancellationToken ct = default)
    {
        var page = await pages.GetByIdAsync(id, ct);
        if (page is null)
            return;
        if (!page.IsDeleted)
            throw new InvalidOperationException("Only pages in the trash can be deleted for good.");

        await pages.PurgeAsync(id, ct);
    }

    /// <summary>Deletes every page in the trash for good.</summary>
    public async Task EmptyTrashAsync(CancellationToken ct = default)
    {
        foreach (var page in await pages.GetDeletedAsync(ct))
            await DeleteForeverAsync(page.Id, ct); // may already be gone, inside an earlier one
    }

    /// <summary>A non-deleted page; throws if it doesn't exist.</summary>
    public Task<Page> GetByIdAsync(Guid id, CancellationToken ct = default) => GetExistingAsync(id, ct);

    /// <summary>The first non-deleted top-level page with exactly this title, if any.</summary>
    public Task<Page?> FindTopLevelAsync(string title, CancellationToken ct = default) =>
        pages.FindChildByTitleAsync(null, title, ct);

    // ---------- Daily notes ----------

    public const string JournalTitle = "Journal";

    /// <summary>
    /// The page for a day ("2026-12-23") inside the top-level "Journal" page; both are created when missing.
    /// Pages are found by title, so renaming the Journal page starts a new one.
    /// </summary>
    public async Task<Page> GetOrCreateDailyNoteAsync(DateOnly date, CancellationToken ct = default)
    {
        var journal = await pages.FindChildByTitleAsync(null, JournalTitle, ct)
                      ?? (await CreateAsync(JournalTitle, null))!;
        if (journal.Icon is null)
            journal = await SetIconAsync(journal.Id, "\U0001F4D3", ct); // notebook

        var title = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return await pages.FindChildByTitleAsync(journal.Id, title, ct)
               ?? (await CreateAsync(title, journal.Id))!;
    }

    // An emoji can take several UTF-16 chars (skin tones, flags, joined emoji)
    private const int MaxIconLength = 16;

    private async Task<Page> SaveAsync(Page before, Page after, CancellationToken ct)
    {
        if (before == after)
            return before;

        var updated = after with { UpdatedAt = clock.UtcNow, DeviceId = device.Id };
        await pages.UpdateAsync(updated, ct);
        return updated;
    }

    private async Task<Page> GetExistingAsync(Guid id, CancellationToken ct)
    {
        var page = await pages.GetByIdAsync(id, ct);
        if (page is null || page.IsDeleted)
            throw new InvalidOperationException($"Page {id} does not exist.");

        return page;
    }

    private static string NormalizeTitle(string? title) => string.IsNullOrWhiteSpace(title) ? "Untitled" : title.Trim();
}
