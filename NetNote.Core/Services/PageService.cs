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