using System.IO.Compression;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Import;
using NetNote.Core.Services;

namespace NetNote.Tests;

public class NotionImportTests
{
    private const string Id1 = "0123456789abcdef0123456789abcdef";
    private const string Id2 = "fedcba9876543210fedcba9876543210";
    private const string Id3 = "11112222333344445555666677778888";
    private const string Id4 = "aaaabbbbccccddddeeeeffff00001111";

    // A small export laid out like Notion's "Markdown & CSV" export, zipped (inside a second zip, as Notion does)
    private static string MakeExport(TestDatabase db)
    {
        var folder = db.TempFile("notion");
        Directory.CreateDirectory(Path.Combine(folder, $"Projects {Id1}"));
        Directory.CreateDirectory(Path.Combine(folder, $"Tasks {Id3}"));

        File.WriteAllText(Path.Combine(folder, $"Projects {Id1}.md"), $"""
            # Projects

            <aside>
            💡 Remember the **deadline**
            </aside>

            <details>
            <summary>More details</summary>

            - hidden item

            </details>

            See [Plan](Projects%20{Id1}/Plan%20{Id2}.md) and the [tasks](Tasks%20{Id3}.csv).

            ![chart.png](Projects%20{Id1}/chart.png)
            """);
        File.WriteAllBytes(Path.Combine(folder, $"Projects {Id1}", "chart.png"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(folder, $"Projects {Id1}", $"Plan {Id2}.md"), "# Plan\n\nStep one\n");

        File.WriteAllText(Path.Combine(folder, $"Tasks {Id3}.csv"), "﻿Name,Status\nWrite,Done\n");
        File.WriteAllText(Path.Combine(folder, $"Tasks {Id3}_all.csv"), "﻿Name,Status\nWrite,Done\n\"Review, then ship\",\"In \"\"progress\"\"\"\n");
        File.WriteAllText(Path.Combine(folder, $"Tasks {Id3}", $"Write {Id4}.md"), "# Write\n\nStatus: Done\n\nDraft the text.\n");

        var inner = db.TempFile("Export-part-1.zip");
        ZipFile.CreateFromDirectory(folder, inner);
        var outerFolder = db.TempFile("outer");
        Directory.CreateDirectory(outerFolder);
        File.Move(inner, Path.Combine(outerFolder, "Export-part-1.zip"));
        var zip = db.TempFile("Export-1234.zip");
        ZipFile.CreateFromDirectory(outerFolder, zip);
        return zip;
    }

    [Fact]
    public async Task NotionExport_BecomesPagesWithCleanNames_CalloutsTogglesTablesAndLinks()
    {
        await using var db = await TestDatabase.CreateAsync();

        var root = await db.Import.ImportNotionZipAsync(MakeExport(db));

        Assert.Equal("Notion import", root.Title);
        var top = await db.Pages.GetChildrenAsync(root.Id);
        Assert.Equal(["Projects", "Tasks"], top.Select(p => p.Title));
        var plan = Assert.Single(await db.Pages.GetChildrenAsync(top[0].Id));
        Assert.Equal("Plan", plan.Title);

        var blocks = await db.Blocks.GetByPageAsync(top[0].Id);
        var callout = blocks.Single(b => b.Type == BlockType.Callout);
        Assert.Equal("💡", callout.Props.Icon);
        Assert.Equal("Remember the **deadline**", callout.Content);

        var toggle = blocks.Single(b => b.Type == BlockType.Toggle);
        Assert.Equal("More details", toggle.Content);
        Assert.Equal(toggle.Id, blocks.Single(b => b.Content == "hidden item").ParentBlockId);

        var links = blocks.Single(b => b.Content.StartsWith("See "));
        Assert.Contains(PageLinks.UrlFor(plan.Id), links.Content);
        Assert.Contains(PageLinks.UrlFor(top[1].Id), links.Content);
        Assert.NotNull(blocks.Single(b => b.Type == BlockType.Image).Props.Source);

        // The database: a table with every row (from the _all file), and the row's page as a subpage, linked from its title
        var table = Assert.Single(await db.Blocks.GetByPageAsync(top[1].Id));
        var write = Assert.Single(await db.Pages.GetChildrenAsync(top[1].Id));
        Assert.Equal("Write", write.Title);
        Assert.Equal([["Name", "Status"], [PageLinks.Markdown("Write", write.Id), "Done"], ["Review, then ship", "In \"progress\""]], table.Props.Rows);
    }

    [Fact]
    public async Task BigDatabase_IsSplitIntoTablesWithinTheLimits()
    {
        await using var db = await TestDatabase.CreateAsync();
        var folder = db.TempFile("big");
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder, $"Big {Id1}.csv"),
            new[] { "N" }.Concat(Enumerable.Range(1, 250).Select(i => i.ToString())));

        var root = await db.Import.ImportFolderAsync(folder);

        var tables = await db.Blocks.GetByPageAsync((await db.Pages.GetChildrenAsync(root.Id)).Single().Id);
        Assert.Equal([100, 100, 53], tables.Select(t => t.Props.Rows!.Length)); // header + 99, header + 99, header + 52
        Assert.All(tables, t => Assert.Equal("N", t.Props.Rows![0][0]));
    }

    [Theory]
    [InlineData($"Meeting notes {Id1}", "Meeting notes")]
    [InlineData($"Tasks {Id1}_all", "Tasks")]
    [InlineData("Plain name", "Plain name")]
    public void CleanName_RemovesNotionsId(string name, string expected)
    {
        Assert.Equal(expected, ImportService.CleanName(name));
    }

    [Fact]
    public void Reader_UnderstandsNotionCalloutsAndToggles()
    {
        var blocks = MarkdownReader.Read("<aside>⚠️ Careful<br>really</aside>\n\n<details><summary>Open</summary>\n\nInside\n</details>");

        Assert.Equal(["Callout:Careful\nreally:0", "Toggle:Open:0", "Paragraph:Inside:1"],
            blocks.Select(b => $"{b.Type}:{b.Content}:{b.Depth}"));
        Assert.Equal("⚠️", blocks[0].Props.Icon);
    }
}
