using NetNote.Core.Models;

namespace NetNote.Core.Services;

/// <summary>
/// Copies of pages: duplicating a page, and templates. Templates are ordinary pages inside a top-level
/// "Templates" page (found by title, like the Journal), so they can be edited like any page.
/// </summary>
public sealed class TemplateService(PageService pages, BlockService blocks)
{
    public const string TemplatesTitle = "Templates";

    /// <summary>The templates (the Templates page's subpages); empty if there's no Templates page.</summary>
    public async Task<IReadOnlyList<Page>> GetTemplatesAsync(CancellationToken ct = default) =>
        await FindTemplatesPageAsync(ct) is { } templates ? await pages.GetChildrenAsync(templates.Id, ct) : [];

    /// <summary>A new page with the template's title, icon and blocks, under <paramref name="parentId"/> (null = top level).</summary>
    public Task<Page> CreateFromTemplateAsync(Guid templateId, Guid? parentId, CancellationToken ct = default) =>
        CopyAsync(templateId, parentId, title: null, ct);

    /// <summary>Saves a copy of a page as a template (the Templates page is created when missing).</summary>
    public async Task<Page> SaveAsTemplateAsync(Guid pageId, CancellationToken ct = default)
    {
        var templates = await FindTemplatesPageAsync(ct) ?? (await pages.CreateAsync(TemplatesTitle, null))!;
        if (templates.Icon is null)
            await pages.SetIconAsync(templates.Id, "\U0001F4CB", ct); // clipboard

        return await CopyAsync(pageId, templates.Id, title: null, ct);
    }

    /// <summary>A copy of the page next to it (same parent), titled "… (copy)". Subpages aren't copied.</summary>
    public async Task<Page> DuplicateAsync(Guid pageId, CancellationToken ct = default)
    {
        var source = await pages.GetByIdAsync(pageId, ct);
        return await CopyAsync(pageId, source.ParentId, $"{source.Title} (copy)", ct);
    }

    private async Task<Page> CopyAsync(Guid sourceId, Guid? parentId, string? title, CancellationToken ct)
    {
        var source = await pages.GetByIdAsync(sourceId, ct);
        var copy = (await pages.CreateAsync(title ?? source.Title, parentId))!;
        if (source.Icon is not null)
            copy = await pages.SetIconAsync(copy.Id, source.Icon, ct);
        if (source.Cover is not null)
            copy = await pages.SetCoverAsync(copy.Id, source.Cover, ct); // the same picture file: files are never changed

        await blocks.CopyBlocksAsync(sourceId, copy.Id, ct);
        return copy;
    }

    private Task<Page?> FindTemplatesPageAsync(CancellationToken ct) => pages.FindTopLevelAsync(TemplatesTitle, ct);
}
