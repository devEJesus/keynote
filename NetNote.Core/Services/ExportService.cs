using NetNote.Core.Abstractions;
using NetNote.Core.Export;
using NetNote.Core.Models;

namespace NetNote.Core.Services;

/// <summary>
/// Exports pages as Markdown files, so notes can be read and kept without NetNote.
/// Layout: one .md per page; a page's subpages go in a folder named like the page;
/// images are copied into a "files" folder at the top of the export.
/// </summary>
public sealed class ExportService(PageService pages, BlockService blocks, IClock clock)
{
    private const string FilesFolder = "files";
    private const int MaxFileNameLength = 80;

    /// <summary>
    /// Exports one page with its subpages, or every page when <paramref name="pageId"/> is null,
    /// into a new folder inside <paramref name="targetFolder"/>. Returns the new folder's path.
    /// </summary>
    public async Task<string> ExportAsync(Guid? pageId, string targetFolder, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFolder);

        // A new folder each time: an export never overwrites files that are already there
        var stamp = clock.UtcNow.ToLocalTime().ToString("yyyy-MM-dd HHmmss");
        var root = Path.Combine(targetFolder, $"NetNote export {stamp}");
        Directory.CreateDirectory(root);

        IReadOnlyList<Page> start = pageId is { } id
            ? [await GetPageAsync(id, ct)]
            : await pages.GetChildrenAsync(null, ct);

        await ExportPagesAsync(start, root, root, ct);
        return root;
    }

    private async Task ExportPagesAsync(IReadOnlyList<Page> level, string folder, string root, CancellationToken ct)
    {
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // Windows names ignore case

        foreach (var page in level)
        {
            var name = UniqueName(FileName(page.Title), usedNames);
            await ExportPageAsync(page, Path.Combine(folder, name + ".md"), root, ct);

            var subpages = await pages.GetChildrenAsync(page.Id, ct);
            if (subpages.Count > 0)
            {
                var subfolder = Path.Combine(folder, name);
                Directory.CreateDirectory(subfolder);
                await ExportPagesAsync(subpages, subfolder, root, ct);
            }
        }
    }

    private async Task ExportPageAsync(Page page, string path, string root, CancellationToken ct)
    {
        var pageBlocks = await blocks.GetByPageAsync(page.Id, ct);

        // Links are relative to the .md file, so the export folder can be moved or zipped as a whole
        var toRoot = Path.GetRelativePath(Path.GetDirectoryName(path)!, root).Replace('\\', '/');
        var markdown = MarkdownWriter.Write(page.Title, pageBlocks, source => toRoot == "."
            ? $"{FilesFolder}/{source}"
            : $"{toRoot}/{FilesFolder}/{source}");

        await File.WriteAllTextAsync(path, markdown, ct);

        foreach (var source in pageBlocks.Select(b => b.Props.Source).OfType<string>())
            CopyFile(blocks.GetFilePath(source), Path.Combine(root, FilesFolder, source));
    }

    private static void CopyFile(string from, string to)
    {
        if (!File.Exists(from) || File.Exists(to))
            return; // missing image: the link stays (better than failing the whole export); already copied

        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to);
    }

    private async Task<Page> GetPageAsync(Guid id, CancellationToken ct)
    {
        // The path ends with the page itself; its parent's children include it
        var path = await pages.GetPathAsync(id, ct);
        var parentId = path.Count > 1 ? path[^2] : (Guid?)null;
        var siblings = await pages.GetChildrenAsync(parentId, ct);
        return siblings.FirstOrDefault(p => p.Id == id)
               ?? throw new InvalidOperationException($"Page {id} does not exist.");
    }

    /// <summary>A page title turned into a safe file name (no reserved characters or names).</summary>
    internal static string FileName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var name = new string(title.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray());

        // Windows drops trailing dots and spaces, and reserves names like CON and NUL
        name = name.Trim().TrimEnd('.');
        if (name.Length > MaxFileNameLength)
            name = name[..MaxFileNameLength].TrimEnd();
        if (name.Length == 0)
            name = "Untitled";
        if (IsReservedName(name))
            name += "_";

        return name;
    }

    private static bool IsReservedName(string name)
    {
        var stem = name.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
               || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsAsciiDigit(stem[3]));
    }

    // Two pages with the same title: "Notes", "Notes (2)", ...
    private static string UniqueName(string name, HashSet<string> used)
    {
        var candidate = name;
        for (var n = 2; !used.Add(candidate); n++)
            candidate = $"{name} ({n})";
        return candidate;
    }
}
