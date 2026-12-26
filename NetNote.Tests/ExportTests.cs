using NetNote.Core.Enums;
using NetNote.Core.Export;
using NetNote.Core.Services;

namespace NetNote.Tests;

public class ExportTests
{
    [Fact]
    public async Task MarkdownWriter_WritesEveryBlockType()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("My page", null))!;
        var pageId = page.Id;

        var h = await db.Blocks.CreateAsync(pageId, BlockType.Heading, "Section");
        await db.Blocks.SetHeadingLevelAsync(h.Id, 2);
        await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, "Some **bold** text\nsecond line");
        await db.Blocks.CreateAsync(pageId, BlockType.Paragraph, ""); // empty: skipped
        await db.Blocks.CreateAsync(pageId, BlockType.BulletedList, "one");
        await db.Blocks.CreateAsync(pageId, BlockType.BulletedList, "two");
        await db.Blocks.CreateAsync(pageId, BlockType.NumberedList, "first");
        await db.Blocks.CreateAsync(pageId, BlockType.NumberedList, "second");
        var todo = await db.Blocks.CreateAsync(pageId, BlockType.Todo, "done");
        await db.Blocks.SetCheckedAsync(todo.Id, true);
        await db.Blocks.CreateAsync(pageId, BlockType.Quote, "wise");
        await db.Blocks.CreateAsync(pageId, BlockType.Code, "var x = 1;");
        await db.Blocks.CreateAsync(pageId, BlockType.Divider);
        var table = await db.Blocks.CreateAsync(pageId, BlockType.Table);
        await db.Blocks.UpdateTableAsync(table.Id, [["A", "B|C"], ["1", "2"]]);

        var markdown = MarkdownWriter.Write(page.Title, await db.Blocks.GetByPageAsync(pageId), s => s);

        Assert.Equal(
            """
            # My page

            ### Section

            Some **bold** text
            second line

            - one
            - two

            1. first
            2. second

            - [x] done

            > wise

            ```
            var x = 1;
            ```

            ---

            | A | B\|C |
            | --- | --- |
            | 1 | 2 |

            """.ReplaceLineEndings("\n"),
            markdown);
    }

    [Fact]
    public async Task MarkdownWriter_IndentsNestedBlocksUnderTheirParent()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var parent = await db.Blocks.CreateAsync(page.Id, BlockType.NumberedList, "parent");
        await db.Blocks.CreateAsync(page.Id, BlockType.BulletedList, "child", parent.Id);

        var markdown = MarkdownWriter.Write(page.Title, await db.Blocks.GetByPageAsync(page.Id), s => s);

        Assert.Equal("# P\n\n1. parent\n   - child\n", markdown);
    }

    [Fact]
    public async Task Export_WritesPagesSubpagesAndImages()
    {
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Projects", null))!;
        var child = (await db.Pages.CreateAsync("Plan: v1?", parent.Id))!; // characters Windows refuses
        await db.Pages.CreateAsync("Projects", null);                       // same title as the first page

        var image = await db.Blocks.CreateAsync(child.Id, BlockType.Image);
        var picture = db.TempFile("photo.png");
        await File.WriteAllBytesAsync(picture, [1, 2, 3]);
        var stored = (await db.Blocks.SetImageAsync(image.Id, picture)).Props.Source!;

        var target = db.TempFile("export");
        var root = await db.Export.ExportAsync(pageId: null, target);

        Assert.True(File.Exists(Path.Combine(root, "Projects.md")));
        Assert.True(File.Exists(Path.Combine(root, "Projects (2).md")));
        var childFile = Path.Combine(root, "Projects", "Plan_ v1_.md");
        Assert.True(File.Exists(childFile));
        Assert.Contains($"![](../files/{stored})", await File.ReadAllTextAsync(childFile));
        Assert.True(File.Exists(Path.Combine(root, "files", stored)));
    }

    [Fact]
    public async Task Export_OnePage_IncludesOnlyItAndItsSubpages()
    {
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Parent", null))!;
        var child = (await db.Pages.CreateAsync("Child", parent.Id))!;
        await db.Pages.CreateAsync("Other", null);

        var root = await db.Export.ExportAsync(child.Id, db.TempFile("export"));

        Assert.Equal(["Child.md"], Directory.GetFiles(root).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Backup_OncePerDay_KeepsTheNewestSeven()
    {
        await using var db = await TestDatabase.CreateAsync();
        await db.Pages.CreateAsync("Keep me", null);

        Assert.True(await db.Backup.BackUpIfDueAsync());
        Assert.False(await db.Backup.BackUpIfDueAsync()); // today's exists already
        Assert.False(await db.Backup.BackUpIfDueAsync(everyDays: 7));

        for (var i = 0; i < 9; i++)
            await db.Backup.BackUpNowAsync();

        var backups = Directory.GetFiles(db.Backup.Folder);
        Assert.Equal(BackupService.KeepCount, backups.Length);

        // A backup is a working database with the data in it
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={backups[0]};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT title FROM pages";
        Assert.Equal("Keep me", await command.ExecuteScalarAsync());
    }
}
