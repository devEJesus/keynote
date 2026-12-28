using NetNote.Core.Abstractions;
using NetNote.Core.Import;
using NetNote.Core.Models;

namespace NetNote.Core.Services;

/// <summary>
/// Quick capture: a line of text goes to the end of today's page in the Journal, without opening anything.
/// The text is read as Markdown, so "- [ ] call Ana" is a to-do, "# Ideas" a heading, and plain text a paragraph.
/// </summary>
public sealed class QuickCaptureService(PageService pages, BlockService blocks, IClock clock)
{
    /// <summary>Longest note taken in one go (a paste of a whole document is not a quick note).</summary>
    public const int MaxLength = 4000;

    /// <summary>Adds the text to today's page and returns that page; null when there was nothing to add.</summary>
    public async Task<Page?> AddToTodayAsync(string? text, CancellationToken ct = default)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        if (text.Length > MaxLength)
            text = text[..MaxLength];

        var today = DateOnly.FromDateTime(clock.UtcNow.ToLocalTime().DateTime);
        var page = await pages.GetOrCreateDailyNoteAsync(today, ct);

        var parsed = MarkdownReader.Read(text);
        if (parsed.Count == 0)
            return null;

        await blocks.InsertParsedAsync(page.Id, null, parsed, ct: ct);
        return page;
    }
}
