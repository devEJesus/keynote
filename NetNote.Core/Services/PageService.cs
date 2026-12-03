using System.Globalization;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;
using SortKey = NetNote.Core.Ordering.SortKey;

namespace NetNote.Core.Services;

public sealed class PageService(IPageRepository pages, IClock clock, IDeviceInfo device) 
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

    private async Task<Page> GetExistingAsync(Guid id, CancellationToken ct)
    {
        var page = await pages.GetByIdAsync(id, ct);
        if (page is null || page.IsDeleted)
            throw new InvalidOperationException($"Page {id} does not exist.");

        return page;
    }

    private static string NormalizeTitle(string? title) => string.IsNullOrWhiteSpace(title) ? "Undefined" : title.Trim();

    public Task<Page?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    public Task<string?> GetLastSortKeyAsync(Guid? parentId, CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    public Task<bool> IsDescendantOrSelfAsync(Guid candidateId, Guid ancestorId, CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    public Task InsertAsync(Page page, CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    public Task UpdateAsync(Page page, CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }
}