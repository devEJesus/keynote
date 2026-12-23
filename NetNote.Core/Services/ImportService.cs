using System.Text.RegularExpressions;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Import;
using NetNote.Core.Models;

namespace NetNote.Core.Services;

/// <summary>
/// Imports a folder of Markdown files (e.g. from Obsidian, a Notion export, or NetNote's own export) as pages.
/// Each .md file becomes a page; a folder named like a file holds that page's subpages; other folders with
/// Markdown inside become pages of their own. Images are stored like pasted ones, and links between the
/// imported files become links between the new pages.
/// </summary>
public sealed partial class ImportService(PageService pages, BlockService blocks)
{
    /// <summary>Imports everything under a new top-level page named after the folder. Returns that page.</summary>
    public async Task<Page> ImportFolderAsync(string folder, CancellationToken ct = default)
    {
        folder = Path.GetFullPath(folder);
        var root = (await pages.CreateAsync(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)), null))!;

        // Pages first, so links between files can point at pages that already exist
        var files = new List<(string Path, Page Page, bool TitleFromHeading)>();
        await CreatePagesAsync(folder, root.Id, files, ct);
        var pageByFile = files.ToDictionary(f => f.Path, f => f.Page.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var (path, page, titleFromHeading) in files)
            await ImportBlocksAsync(path, page, titleFromHeading, pageByFile, ct);

        return root;
    }

    private async Task CreatePagesAsync(
        string folder, Guid parentId, List<(string, Page, bool)> files, CancellationToken ct)
    {
        var subfolders = Directory.GetDirectories(folder).Where(ContainsMarkdown).Order(StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var file in Directory.GetFiles(folder, "*.md").Order(StringComparer.OrdinalIgnoreCase))
        {
            var heading = await TitleHeadingAsync(file, ct);
            var page = (await pages.CreateAsync(heading ?? Path.GetFileNameWithoutExtension(file), parentId))!;
            files.Add((file, page, heading is not null));

            // "Projects.md" + "Projects/": the folder holds that page's subpages
            var own = subfolders.FirstOrDefault(d =>
                string.Equals(Path.GetFileName(d), Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase));
            if (own is not null)
            {
                subfolders.Remove(own);
                await CreatePagesAsync(own, page.Id, files, ct);
            }
        }

        // Folders without a page of their own become one
        foreach (var subfolder in subfolders)
        {
            var page = (await pages.CreateAsync(Path.GetFileName(subfolder), parentId))!;
            await CreatePagesAsync(subfolder, page.Id, files, ct);
        }
    }

    private async Task ImportBlocksAsync(
        string path, Page page, bool titleFromHeading, Dictionary<string, Guid> pageByFile, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(path)!;
        var markdown = MarkdownFileLink().Replace(await File.ReadAllTextAsync(path, ct), match =>
            ResolveFile(folder, match.Groups["url"].Value) is { } target && pageByFile.TryGetValue(target, out var id)
                ? $"]({PageLinks.UrlFor(id)})"
                : match.Value);

        var parsed = MarkdownReader.Read(markdown).ToList();
        if (titleFromHeading)
        {
            // The "# Title" line is the page title. The other headings were written one level down
            // under it (like NetNote's export does), so they move back up one level.
            parsed.RemoveAt(0);
            parsed = parsed.Select(b => b.Type == BlockType.Heading
                ? b with { Props = b.Props with { Level = Math.Max(1, (b.Props.Level ?? 2) - 1) } }
                : b).ToList();
        }

        if (parsed.Count > 0)
            await blocks.InsertParsedAsync(page.Id, null, parsed, link => ResolveFile(folder, link), ct);
    }

    // The page title, when the file starts with a "# " heading
    private static async Task<string?> TitleHeadingAsync(string file, CancellationToken ct)
    {
        foreach (var line in await File.ReadAllLinesAsync(file, ct))
        {
            if (line.Trim().Length == 0)
                continue;
            return line.StartsWith("# ") ? line[2..].Trim() : null;
        }

        return null;
    }

    // A link in a file, as a full path: relative to the file's folder, %20-style escapes undone
    private static string? ResolveFile(string folder, string link)
    {
        if (Uri.TryCreate(link, UriKind.Absolute, out var uri))
            return uri.IsFile ? uri.LocalPath : null; // web links aren't files

        try
        {
            return Path.GetFullPath(Path.Combine(folder, Uri.UnescapeDataString(link)));
        }
        catch (ArgumentException)
        {
            return null; // not a valid path
        }
    }

    private static bool ContainsMarkdown(string folder) =>
        Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories).Any();

    [GeneratedRegex(@"\]\((?<url>[^)\s]+\.md)\)", RegexOptions.IgnoreCase)]
    private static partial Regex MarkdownFileLink();
}
