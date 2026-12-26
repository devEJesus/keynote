using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Import;
using NetNote.Core.Models;

namespace NetNote.Core.Services;

/// <summary>
/// Imports a folder of Markdown files (e.g. from Obsidian, or NetNote's own export) or a Notion export (.zip)
/// as pages. Each .md file becomes a page; a folder named like a file holds that page's subpages; other folders
/// with Markdown inside become pages of their own. Images are stored like pasted ones, and links between the
/// imported files become links between the new pages.
/// <para>
/// Notion's export adds a few things on top: names end with Notion's id ("Meeting notes 1a2b…"), which is
/// removed; databases come as CSV files, which become tables (with each row's page as a subpage); callouts and
/// toggles are HTML, which the Markdown reader turns into callout and toggle blocks.
/// </para>
/// </summary>
public sealed partial class ImportService(PageService pages, BlockService blocks)
{
    private enum FileKind { Markdown, Csv }

    private sealed record ImportFile(string Path, Page Page, FileKind Kind, bool TitleFromHeading);

    /// <summary>Imports everything under a new top-level page named after the folder. Returns that page.</summary>
    public Task<Page> ImportFolderAsync(string folder, CancellationToken ct = default)
    {
        folder = Path.GetFullPath(folder);
        return ImportAsync(folder, CleanName(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar))), ct);
    }

    /// <summary>
    /// Imports a Notion export: the .zip from "Export → Markdown &amp; CSV" (Notion sometimes puts the export in
    /// zips inside the zip; those are opened too). Everything goes under a new top-level page.
    /// </summary>
    public async Task<Page> ImportNotionZipAsync(string zipPath, CancellationToken ct = default)
    {
        var folder = Path.Combine(Path.GetTempPath(), "netnote-import-" + Guid.NewGuid().ToString("N"));
        try
        {
            ExtractAll(zipPath, folder);
            var name = Path.GetFileNameWithoutExtension(zipPath);
            return await ImportAsync(folder, name.StartsWith("Export-", StringComparison.OrdinalIgnoreCase) ? "Notion import" : CleanName(name), ct);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private async Task<Page> ImportAsync(string folder, string title, CancellationToken ct)
    {
        var root = (await pages.CreateAsync(title, null))!;

        // Pages first, so links between files can point at pages that already exist
        var files = new List<ImportFile>();
        await CreatePagesAsync(folder, root.Id, files, ct);
        var pageByFile = files.ToDictionary(f => f.Path, f => f.Page.Id, StringComparer.OrdinalIgnoreCase);

        // Pages link to "Tasks.csv", but the rows were read from "Tasks_all.csv": both mean the same page
        foreach (var file in files.Where(f => f.Kind == FileKind.Csv && f.Path.EndsWith("_all.csv", StringComparison.OrdinalIgnoreCase)))
            pageByFile.TryAdd(file.Path[..^"_all.csv".Length] + ".csv", file.Page.Id);

        foreach (var file in files)
        {
            if (file.Kind == FileKind.Csv)
                await ImportTableAsync(file, ct);
            else
                await ImportBlocksAsync(file, pageByFile, ct);
        }

        return root;
    }

    private async Task CreatePagesAsync(string folder, Guid parentId, List<ImportFile> files, CancellationToken ct)
    {
        var subfolders = Directory.GetDirectories(folder).Where(ContainsPages).Order(StringComparer.OrdinalIgnoreCase).ToList();

        // Notion exports a database twice: "Tasks.csv" (the current view) and "Tasks_all.csv" (every row): take all
        var csvFiles = Directory.GetFiles(folder, "*.csv");
        var entries = Directory.GetFiles(folder, "*.md").Select(f => (Path: f, Kind: FileKind.Markdown))
            .Concat(csvFiles
                .Where(f => !csvFiles.Contains(Path.Combine(folder, Path.GetFileNameWithoutExtension(f) + "_all.csv"), StringComparer.OrdinalIgnoreCase))
                .Select(f => (Path: f, Kind: FileKind.Csv)))
            .OrderBy(e => CleanName(Stem(e.Path)), StringComparer.OrdinalIgnoreCase);

        foreach (var (file, kind) in entries)
        {
            var heading = kind == FileKind.Markdown ? await TitleHeadingAsync(file, ct) : null;
            var page = (await pages.CreateAsync(heading ?? CleanName(Stem(file)), parentId))!;
            files.Add(new ImportFile(file, page, kind, heading is not null));

            // "Projects.md" + "Projects/": the folder holds that page's subpages (for a database: its rows' pages)
            var own = subfolders.FirstOrDefault(d => string.Equals(Path.GetFileName(d), Stem(file), StringComparison.OrdinalIgnoreCase));
            if (own is not null)
            {
                subfolders.Remove(own);
                await CreatePagesAsync(own, page.Id, files, ct);
            }
        }

        // Folders without a page of their own become one
        foreach (var subfolder in subfolders)
        {
            var page = (await pages.CreateAsync(CleanName(Path.GetFileName(subfolder)), parentId))!;
            await CreatePagesAsync(subfolder, page.Id, files, ct);
        }
    }

    private async Task ImportBlocksAsync(ImportFile file, Dictionary<string, Guid> pageByFile, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(file.Path)!;
        var markdown = ImportedFileLink().Replace(await File.ReadAllTextAsync(file.Path, ct), match =>
            ResolveFile(folder, match.Groups["url"].Value) is { } target && pageByFile.TryGetValue(target, out var id)
                ? $"]({PageLinks.UrlFor(id)})"
                : match.Value);

        var parsed = MarkdownReader.Read(markdown).ToList();
        if (file.TitleFromHeading)
        {
            // The "# Title" line is the page title. The other headings were written one level down
            // under it (like NetNote's export does), so they move back up one level.
            parsed.RemoveAt(0);
            parsed = parsed.Select(b => b.Type == BlockType.Heading
                ? b with { Props = b.Props with { Level = Math.Max(1, (b.Props.Level ?? 2) - 1) } }
                : b).ToList();
        }

        if (parsed.Count > 0)
            await blocks.InsertParsedAsync(file.Page.Id, null, parsed, link => ResolveFile(folder, link), ct);
    }

    /// <summary>A database (CSV) becomes table blocks; tables are split to stay within the table size limits.</summary>
    private async Task ImportTableAsync(ImportFile file, CancellationToken ct)
    {
        var rows = ReadCsv(await File.ReadAllTextAsync(file.Path, ct));
        if (rows.Count == 0)
            return;

        var columns = Math.Min(rows.Max(r => r.Length), BlockService.MaxTableColumns);
        var cells = rows.Select(r => Enumerable.Range(0, columns).Select(c => c < r.Length ? r[c] : "").ToArray()).ToList();
        var header = cells[0];

        // Big databases become several tables; each repeats the header row, so every part reads on its own
        var tables = cells.Skip(1)
            .Chunk(BlockService.MaxTableRows - 1)
            .DefaultIfEmpty([]) // a database with no rows still shows its columns
            .Select(part => new ParsedBlock(BlockType.Table, "", new BlockProps { Rows = part.Prepend(header).ToArray() }, 0))
            .ToList();

        await blocks.InsertParsedAsync(file.Page.Id, null, tables, ct: ct);
    }

    // ---------- Names, files ----------

    /// <summary>A name without Notion's id at its end: "Meeting notes 0123456789abcdef0123456789abcdef" → "Meeting notes".</summary>
    public static string CleanName(string name)
    {
        var cleaned = name.EndsWith("_all", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        cleaned = NotionId().Replace(cleaned, "").Trim();
        return cleaned.Length == 0 ? name : cleaned;
    }

    private static string Stem(string path) => Path.GetFileNameWithoutExtension(path) is var stem
        && stem.EndsWith("_all", StringComparison.OrdinalIgnoreCase) ? stem[..^4] : Path.GetFileNameWithoutExtension(path);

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

    private static bool ContainsPages(string folder) =>
        Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories).Any()
        || Directory.EnumerateFiles(folder, "*.csv", SearchOption.AllDirectories).Any();

    /// <summary>Extracts a zip, and the zips inside it (Notion splits big exports into parts), into a folder.</summary>
    private static void ExtractAll(string zipPath, string folder)
    {
        // ExtractToDirectory refuses entries that would land outside the folder ("../" paths)
        ZipFile.ExtractToDirectory(zipPath, folder);

        // Each inner zip is extracted next to itself, then deleted; a limit stops a strange archive from looping
        for (var opened = 0; opened < 100; opened++)
        {
            var inner = Directory.EnumerateFiles(folder, "*.zip", SearchOption.AllDirectories).FirstOrDefault();
            if (inner is null)
                return;

            ZipFile.ExtractToDirectory(inner, Path.GetDirectoryName(inner)!, overwriteFiles: true);
            File.Delete(inner);
        }
    }

    /// <summary>CSV as Notion and spreadsheets write it: commas, quoted fields with "" for a quote, line breaks in quotes.</summary>
    internal static List<string[]> ReadCsv(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                row.Add(field.ToString());
                field.Clear();
                if (row.Any(f => f.Length > 0))
                    rows.Add([.. row]);
                row.Clear();
            }
            else if (c != '﻿') // the byte-order mark Notion puts at the start
            {
                field.Append(c);
            }
        }

        row.Add(field.ToString());
        if (row.Any(f => f.Length > 0))
            rows.Add([.. row]);
        return rows;
    }

    [GeneratedRegex(@"\]\((?<url>[^)\s]+\.(md|csv))\)", RegexOptions.IgnoreCase)]
    private static partial Regex ImportedFileLink();

    [GeneratedRegex(@"\s[0-9a-f]{32}$", RegexOptions.IgnoreCase)]
    private static partial Regex NotionId();
}
