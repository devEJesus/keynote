using System.Globalization;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;
using SortKey = NetNote.Core.Ordering.SortKey;

namespace NetNote.Core.Services;

public sealed class PageService(IPageRepository pages, IClock clock, IDeviceInfo device) : IPageRepository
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

    private static string NormalizeTitle(string title) => string.IsNullOrWhiteSpace(title) ? "Undefined" : title.Trim();
    public Task<Page?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        throw new NotImplementedException();
    }

    public Task<IReadOnlyList<Page>> GetChildrenAsync(Guid? parentId, CancellationToken ct = default)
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