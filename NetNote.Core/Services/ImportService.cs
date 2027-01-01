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
/// removed (and kept to turn Notion links and relations into links between the new pages); databases come as CSV
/// files, which become tables, tidied up (dates, checkboxes, relations); a database a page links to on a line of its own
/// is shown in that page, where Notion shows it; callouts and toggles are HTML, which the Markdown reader turns into
/// callout and toggle blocks. An export of one page is that page, not a page holding it.
/// </para>
/// </summary>
public sealed partial class ImportService(PageService pages, BlockService blocks)
{
    private enum FileKind { Markdown, Csv }

    private sealed record ImportFile(string Path, Page Page, FileKind Kind, bool TitleFromHeading);

    private sealed record Entry(string Path, FileKind Kind);

    /// <summary>The pages of one folder: files that become pages (with the folder holding their subpages), and folders without a file.</summary>
    private sealed record Level(List<(Entry Entry, string? OwnFolder)> Entries, List<string> LooseFolders);

    /// <summary>What one import knows while it runs, from finding the files to saving the last block.</summary>
    private sealed class Run(bool notion)
    {
        public bool Notion { get; } = notion;
        public List<ImportFile> Files { get; } = [];

        /// <summary>Notion's id of each imported page (32 lower-case hex digits), to resolve Notion links and relations.</summary>
        public Dictionary<string, Guid> NotionPages { get; } = [];

        /// <summary>Databases shown inside the page that links them (see <see cref="DatabaseKey"/>), not as pages of their own.</summary>
        public HashSet<string> Embedded { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Guid? PageWithNotionId(string id) => NotionPages.TryGetValue(id, out var page) ? page : null;
    }

    /// <summary>Imports everything under a new top-level page named after the folder. Returns that page.</summary>
    public Task<Page> ImportFolderAsync(string folder, CancellationToken ct = default)
    {
        folder = Path.GetFullPath(folder);
        return ImportAsync(folder, CleanName(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar))),
            new Run(notion: false), unwrapSingle: false, ct);
    }

    /// <summary>
    /// Imports a Notion export: the .zip from "Export → Markdown &amp; CSV" (Notion sometimes puts the export in
    /// zips inside the zip; those are opened too). Everything goes under a new top-level page, unless the export
    /// is a single page or database: that one becomes the top-level page. Returns the page to show.
    /// </summary>
    public async Task<Page> ImportNotionZipAsync(string zipPath, CancellationToken ct = default)
    {
        var folder = Path.Combine(Path.GetTempPath(), "netnote-import-" + Guid.NewGuid().ToString("N"));
        try
        {
            ExtractAll(zipPath, folder);
            var name = Path.GetFileNameWithoutExtension(zipPath);
            // "Export-<id>" and "ExportBlock-<id>" are names Notion makes up
            var title = GeneratedExportName().IsMatch(name) ? "Notion import" : CleanName(name);
            return await ImportAsync(folder, title, new Run(notion: true), unwrapSingle: true, ct);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private async Task<Page> ImportAsync(string folder, string title, Run run, bool unwrapSingle, CancellationToken ct)
    {
        if (run.Notion)
            FindEmbeddedDatabases(folder, run);

        // An export of one page (or one database) is that page, not a page that holds it
        var root = unwrapSingle && Plan(folder, run) is { } plan && plan.Entries.Count + plan.LooseFolders.Count == 1
            ? null
            : (await pages.CreateAsync(title, null))!;

        // Pages first, so links between files can point at pages that already exist
        var created = await CreatePagesAsync(folder, root?.Id, run, ct);
        var pageByFile = run.Files.ToDictionary(f => f.Path, f => f.Page.Id, StringComparer.OrdinalIgnoreCase);

        // Pages link to "Tasks.csv", but the rows were read from "Tasks_all.csv": both mean the same page
        foreach (var file in run.Files.Where(f => f.Kind == FileKind.Csv && f.Path.EndsWith("_all.csv", StringComparison.OrdinalIgnoreCase)))
            pageByFile.TryAdd(file.Path[..^"_all.csv".Length] + ".csv", file.Page.Id);

        foreach (var file in run.Files)
        {
            if (file.Kind == FileKind.Csv)
                await ImportTableAsync(file, run, ct);
            else
                await ImportBlocksAsync(file, pageByFile, run, ct);
        }

        // A page made to hold the import would be blank: say what came in
        if (root is not null)
        {
            var pageCount = run.Files.Count(f => f.Kind == FileKind.Markdown);
            var databaseCount = run.Files.Count(f => f.Kind == FileKind.Csv);
            var summary = $"Imported {pageCount} {(pageCount == 1 ? "page" : "pages")}"
                          + (databaseCount > 0 ? $" and {databaseCount} {(databaseCount == 1 ? "database" : "databases")}" : "")
                          + ". Open them from the list on the left.";
            await blocks.CreateAsync(root.Id, BlockType.Paragraph, summary, ct: ct);
        }

        return root ?? created[0];
    }

    private Level Plan(string folder, Run run)
    {
        var subfolders = Directory.GetDirectories(folder).Where(ContainsPages).Order(StringComparer.OrdinalIgnoreCase).ToList();

        // Notion exports a database twice: "Tasks.csv" (the current view) and "Tasks_all.csv" (every row): take all
        var csvFiles = Directory.GetFiles(folder, "*.csv");
        var found = Directory.GetFiles(folder, "*.md").Select(f => new Entry(f, FileKind.Markdown))
            .Concat(csvFiles
                .Where(f => !csvFiles.Contains(Path.Combine(folder, Path.GetFileNameWithoutExtension(f) + "_all.csv"), StringComparer.OrdinalIgnoreCase))
                .Where(f => !run.Embedded.Contains(DatabaseKey(f))) // shown in the page that links it
                .Select(f => new Entry(f, FileKind.Csv)))
            .OrderBy(e => CleanName(Stem(e.Path)), StringComparer.OrdinalIgnoreCase);

        // "Projects.md" + "Projects/": the folder holds that page's subpages (for a database: its rows' pages)
        var entries = new List<(Entry, string?)>();
        foreach (var entry in found)
        {
            var own = OwnFolder(subfolders, Stem(entry.Path));
            if (own is not null)
                subfolders.Remove(own);
            entries.Add((entry, own));
        }

        return new Level(entries, subfolders);
    }

    private async Task<List<Page>> CreatePagesAsync(string folder, Guid? parentId, Run run, CancellationToken ct)
    {
        var level = Plan(folder, run);
        var created = new List<Page>();

        foreach (var (entry, ownFolder) in level.Entries)
        {
            var heading = entry.Kind == FileKind.Markdown ? await TitleHeadingAsync(entry.Path, ct) : null;
            var page = (await pages.CreateAsync(heading ?? CleanName(Stem(entry.Path)), parentId))!;
            created.Add(page);
            run.Files.Add(new ImportFile(entry.Path, page, entry.Kind, heading is not null));
            RememberNotionId(run, Stem(entry.Path), page);

            if (ownFolder is not null)
                await CreatePagesAsync(ownFolder, page.Id, run, ct);
        }

        // Folders without a page of their own become one
        foreach (var subfolder in level.LooseFolders)
        {
            var page = (await pages.CreateAsync(CleanName(Path.GetFileName(subfolder)), parentId))!;
            created.Add(page);
            RememberNotionId(run, Path.GetFileName(subfolder), page);
            await CreatePagesAsync(subfolder, page.Id, run, ct);
        }

        return created;
    }

    // "Quiz 1 30ba…c3f" → the page for Notion links to "…/30ba…c3f"
    private static void RememberNotionId(Run run, string name, Page page)
    {
        if (run.Notion && NotionId().Match(name) is { Success: true } id)
            run.NotionPages.TryAdd(id.Value.Trim().ToLowerInvariant(), page.Id);
    }

    private async Task ImportBlocksAsync(ImportFile file, Dictionary<string, Guid> pageByFile, Run run, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(file.Path)!;
        var text = await File.ReadAllTextAsync(file.Path, ct);
        if (run.Notion)
            text = NotionLinks.Rewrite(text, run.PageWithNotionId);

        var markdown = ImportedFileLink().Replace(text, match =>
            ResolveFile(folder, match.Groups["url"].Value) is { } target && pageByFile.TryGetValue(target, out var id)
                ? $"]({PageLinks.UrlFor(id)})"
                : match.Value);

        var parsed = MarkdownReader.Read(markdown).ToList();
        if (file.TitleFromHeading)
        {
            // The "# Title" line is the page title
            parsed.RemoveAt(0);

            // NetNote's export (and notes that follow the same habit) writes the other headings one level down under
            // it, so they move back up one level. Notion writes them as they are: "##" is a heading 2.
            if (!run.Notion)
                parsed = parsed.Select(b => b.Type == BlockType.Heading
                    ? b with { Props = b.Props with { Level = Math.Max(1, (b.Props.Level ?? 2) - 1) } }
                    : b).ToList();
        }

        if (run.Notion)
        {
            if (file.TitleFromHeading)
                parsed = NotionProperties.Lift(parsed, run.PageWithNotionId);
            parsed = await EmbedDatabasesAsync(parsed, folder, run, ct);
        }

        if (parsed.Count > 0)
            await blocks.InsertParsedAsync(file.Page.Id, null, parsed, link => ResolveFile(folder, link), ct);
    }

    /// <summary>A database (CSV) becomes table blocks on its page; tables are split to stay within the table size limits.</summary>
    private async Task ImportTableAsync(ImportFile file, Run run, CancellationToken ct)
    {
        var tables = await TablesAsync(file.Path, run, 0, run.Notion ? RowPages(file.Path, run) : null, ct);
        if (tables.Count > 0)
            await blocks.InsertParsedAsync(file.Page.Id, null, tables, ct: ct);
    }

    private async Task<List<ParsedBlock>> TablesAsync(
        string csvPath, Run run, int depth, IReadOnlyDictionary<string, Guid>? rowPages, CancellationToken ct)
    {
        var rows = ReadCsv(await File.ReadAllTextAsync(csvPath, ct));
        if (rows.Count == 0)
            return [];

        var columns = Math.Min(rows.Max(r => r.Length), BlockService.MaxTableColumns);
        var cells = rows.Select(r => Enumerable.Range(0, columns).Select(c => c < r.Length ? r[c] : "").ToArray()).ToArray();
        if (run.Notion)
            cells = NotionCsv.Clean(cells, run.PageWithNotionId);

        // A row that has a page of its own links to it from its title
        if (rowPages is not null)
            foreach (var row in cells.Skip(1))
                if (rowPages.TryGetValue(row[0], out var page))
                    row[0] = PageLinks.Markdown(row[0], page);

        var header = cells[0];

        // Big databases become several tables; each repeats the header row, so every part reads on its own
        return cells.Skip(1)
            .Chunk(BlockService.MaxTableRows - 1)
            .DefaultIfEmpty([]) // a database with no rows still shows its columns
            .Select(part => new ParsedBlock(BlockType.Table, "", new BlockProps { Rows = part.Prepend(header).ToArray() }, depth))
            .ToList();
    }

    // The pages of a database's rows (the md files in its folder), by title; a title shared by two rows can't link
    private static Dictionary<string, Guid> RowPages(string csvPath, Run run)
    {
        var ownFolder = OwnFolder(Directory.GetDirectories(Path.GetDirectoryName(csvPath)!), Stem(csvPath));
        if (ownFolder is null)
            return [];

        return run.Files
            .Where(f => f.Kind == FileKind.Markdown && string.Equals(Path.GetDirectoryName(f.Path), ownFolder, StringComparison.OrdinalIgnoreCase))
            .GroupBy(f => f.Page.Title)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().Page.Id);
    }

    // ---------- Databases shown inside pages ----------

    // A line holding only a link to a database: Notion's way to write "this page shows that database here"
    private static void FindEmbeddedDatabases(string folder, Run run)
    {
        foreach (var md in Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories))
            foreach (Match link in LinkLineToDatabase().Matches(File.ReadAllText(md)))
            {
                if (ResolveFile(Path.GetDirectoryName(md)!, link.Groups["url"].Value) is not { } csv)
                    continue;

                // With pages for its rows, the database stays a page (those are its subpages)
                var key = DatabaseKey(csv);
                if (DataFile(key) is not null && !HasRowPages(key))
                    run.Embedded.Add(key);
            }
    }

    // What Notion calls a database view nobody named (no heading over its table)
    private static readonly HashSet<string> UntitledNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Untitled", "Sem título", "Sin título", "Sans titre", "Ohne Titel", "Senza titolo", "Naamloos"
    };

    private async Task<List<ParsedBlock>> EmbedDatabasesAsync(List<ParsedBlock> parsed, string folder, Run run, CancellationToken ct)
    {
        var result = new List<ParsedBlock>(parsed.Count);
        foreach (var block in parsed)
        {
            if (block.Type == BlockType.Paragraph && DatabaseLink().Match(block.Content) is { Success: true } link
                && ResolveFile(folder, link.Groups["url"].Value) is { } csv
                && run.Embedded.Contains(DatabaseKey(csv)) && DataFile(DatabaseKey(csv)) is { } data)
            {
                // Like Notion: the database's name over its table
                var name = link.Groups["name"].Value.Trim();
                if (name.Length > 0 && !UntitledNames.Contains(name))
                    result.Add(new ParsedBlock(BlockType.Heading, name, new BlockProps { Level = 3 }, block.Depth));
                result.AddRange(await TablesAsync(data, run, block.Depth, rowPages: null, ct));
            }
            else
            {
                result.Add(block);
            }
        }

        return result;
    }

    /// <summary>A database's CSV as one name for its "Tasks.csv" and "Tasks_all.csv" files.</summary>
    private static string DatabaseKey(string csvPath)
    {
        var full = Path.GetFullPath(csvPath);
        return full.EndsWith("_all.csv", StringComparison.OrdinalIgnoreCase) ? full[..^"_all.csv".Length] + ".csv" : full;
    }

    // The file with every row: "Tasks_all.csv" if there is one, else "Tasks.csv"
    private static string? DataFile(string key)
    {
        var all = key[..^".csv".Length] + "_all.csv";
        return File.Exists(all) ? all : File.Exists(key) ? key : null;
    }

    private static bool HasRowPages(string key) =>
        OwnFolder(Directory.GetDirectories(Path.GetDirectoryName(key)!), Path.GetFileNameWithoutExtension(key)) is { } rows
        && Directory.EnumerateFiles(rows, "*.md", SearchOption.AllDirectories).Any();

    /// <summary>
    /// The folder that holds the subpages of the page (or the row pages of the database) whose file is called <paramref name="stem"/>.
    /// Notion names it like the file ("Projetos 3255….md" and "Projetos 3255…/"), but some exports leave the id off the folder
    /// ("Projetos/"): then the folder with the same name without the id, when there is exactly one.
    /// </summary>
    private static string? OwnFolder(IEnumerable<string> folders, string stem)
    {
        var candidates = folders as IReadOnlyList<string> ?? folders.ToList();
        var exact = candidates.FirstOrDefault(d => string.Equals(Path.GetFileName(d), stem, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact;

        var name = CleanName(stem);
        if (name == stem)
            return null; // no id to leave off

        var same = candidates.Where(d => string.Equals(CleanName(Path.GetFileName(d)), name, StringComparison.OrdinalIgnoreCase)).ToList();
        return same.Count == 1 ? same[0] : null;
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

    // "[Tasks](Tasks%200123….csv)" alone on a line (in the file's text), and as the text of a block
    [GeneratedRegex(@"^[ \t]*\[(?<name>[^\]\r\n]*)\]\((?<url>[^)\s]+\.csv)\)[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex LinkLineToDatabase();

    [GeneratedRegex(@"^\[(?<name>[^\]]*)\]\((?<url>[^)\s]+\.csv)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex DatabaseLink();

    [GeneratedRegex(@"\s[0-9a-f]{32}$", RegexOptions.IgnoreCase)]
    private static partial Regex NotionId();

    // The names Notion gives its exports: "Export-<uuid>.zip", "ExportBlock-<uuid>.zip"
    [GeneratedRegex(@"^Export(Block)?-", RegexOptions.IgnoreCase)]
    private static partial Regex GeneratedExportName();
}
