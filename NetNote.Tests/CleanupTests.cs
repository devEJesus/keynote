using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Abstractions;
using NetNote.Core.Enums;

namespace NetNote.Tests;

public class CleanupTests
{
    [Fact]
    public async Task DeleteForever_RemovesPageSubpagesBlocksHistoryAndSearch()
    {
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Gone", null))!;
        var child = (await db.Pages.CreateAsync("Gone child", parent.Id))!;
        await db.Blocks.CreateAsync(child.Id, BlockType.Paragraph, "searchable words");
        var keep = (await db.Pages.CreateAsync("Keep", null))!;
        await db.Pages.DeleteAsync(parent.Id);

        await db.Pages.EmptyTrashAsync();

        Assert.Null(await db.PageRepository.GetByIdAsync(parent.Id));
        Assert.Null(await db.PageRepository.GetByIdAsync(child.Id));
        Assert.Empty(await db.Pages.GetTrashAsync());
        Assert.Empty(await db.Search.SearchAsync("searchable"));
        Assert.Equal(["Keep"], (await db.Pages.GetChildrenAsync(null)).Select(p => p.Title));
        Assert.NotNull(await db.PageRepository.GetByIdAsync(keep.Id));
    }

    [Fact]
    public async Task DeleteForever_RefusesPagesNotInTheTrash()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Alive", null))!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Pages.DeleteForeverAsync(page.Id));
    }

    [Fact]
    public async Task UnusedFiles_AreDeleted_UsedOnesAndRecentOnesKept()
    {
        await using var db = await TestDatabase.CreateAsync();
        var files = db.Services.GetRequiredService<IFileStore>();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var image = await db.Blocks.CreateAsync(page.Id, BlockType.Image);
        var picture = db.TempFile("a.png");
        await File.WriteAllBytesAsync(picture, [1]);
        var used = (await db.Blocks.SetImageAsync(image.Id, picture)).Props.Source!;
        var replaced = used;
        used = (await db.Blocks.SetImageAsync(image.Id, picture)).Props.Source!; // the first file is now only in history
        var orphan = await files.SaveAsync([9], ".png");

        // Make every file old enough to be considered
        foreach (var (name, _) in files.List())
            File.SetLastWriteTimeUtc(files.GetFullPath(name), new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc)); // before the fake clock

        Assert.Equal(1, await db.FileCleanup.DeleteUnusedAsync());
        Assert.True(File.Exists(files.GetFullPath(used)));
        Assert.True(File.Exists(files.GetFullPath(replaced))); // the page history can still bring it back
        Assert.False(File.Exists(files.GetFullPath(orphan)));
    }

    [Fact]
    public async Task FileOnlyInABackup_IsKept()
    {
        await using var db = await TestDatabase.CreateAsync();
        var files = db.Services.GetRequiredService<IFileStore>();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var image = await db.Blocks.CreateAsync(page.Id, BlockType.Image);
        var picture = db.TempFile("a.png");
        await File.WriteAllBytesAsync(picture, [1]);
        var source = (await db.Blocks.SetImageAsync(image.Id, picture)).Props.Source!;

        await db.Backup.BackUpNowAsync();       // the backup refers to the image
        await db.Pages.DeleteAsync(page.Id);
        await db.Pages.EmptyTrashAsync();       // the database doesn't any more
        File.SetLastWriteTimeUtc(files.GetFullPath(source), new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(0, await db.FileCleanup.DeleteUnusedAsync());
        Assert.True(File.Exists(files.GetFullPath(source)));
    }
}
