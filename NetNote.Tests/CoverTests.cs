using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;

namespace NetNote.Tests;

public class CoverTests
{
    [Fact]
    public void Covers_ParseAndValidate()
    {
        Assert.Equal("sunrise", Covers.PresetOf("gradient:sunrise")!.Name);
        Assert.Null(Covers.PresetOf("gradient:nope"));
        Assert.Null(Covers.PresetOf("image:a.png"));
        Assert.Equal("a.png", Covers.ImageOf("image:a.png"));
        Assert.Null(Covers.ImageOf("image:"));
        Assert.Null(Covers.ImageOf("gradient:sunrise"));

        Assert.True(Covers.IsValid("gradient:ocean"));
        Assert.True(Covers.IsValid("image:0193a1.jpg"));
        Assert.False(Covers.IsValid("image:../secret.txt")); // a stored file, never a path
        Assert.False(Covers.IsValid("image:C:\\x.png"));
        Assert.False(Covers.IsValid("red"));
        Assert.False(Covers.IsValid(null));
    }

    [Fact]
    public async Task EveryPreset_UsesKnownTones()
    {
        await Task.CompletedTask;
        Assert.All(Covers.Presets, p =>
        {
            Assert.Contains(p.From, NetNote.Core.Formatting.ToneNames.All);
            Assert.Contains(p.To, NetNote.Core.Formatting.ToneNames.All);
        });
        Assert.Equal(Covers.Presets.Count, Covers.Presets.Select(p => p.Name).Distinct().Count());
    }

    [Fact]
    public async Task SetCover_SavesAndClears_AndRefusesWhatItCantShow()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        Assert.Null(page.Cover);

        var saved = await db.Pages.SetCoverAsync(page.Id, Covers.Gradient("dusk"));
        Assert.Equal("gradient:dusk", saved.Cover);
        Assert.Equal("gradient:dusk", (await db.Pages.GetByIdAsync(page.Id))!.Cover);

        await Assert.ThrowsAsync<ArgumentException>(() => db.Pages.SetCoverAsync(page.Id, "image:../x.png"));
        await Assert.ThrowsAsync<ArgumentException>(() => db.Pages.SetCoverAsync(page.Id, "purple"));

        Assert.Null((await db.Pages.SetCoverAsync(page.Id, null)).Cover);
        Assert.Null((await db.Pages.SetCoverAsync(page.Id, "  ")).Cover);
    }

    [Fact]
    public async Task CoverImage_IsStored_AndRefusesOtherFiles()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var picture = db.TempFile("banner.png");
        await File.WriteAllBytesAsync(picture, [1, 2, 3]);

        var saved = await db.Pages.SetCoverImageAsync(page.Id, picture);

        var stored = Covers.ImageOf(saved.Cover)!;
        Assert.True(File.Exists(db.Pages.GetFilePath(stored)));
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(db.Pages.GetFilePath(stored)));

        var text = db.TempFile("notes.txt");
        await File.WriteAllTextAsync(text, "x");
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Pages.SetCoverImageAsync(page.Id, text));
    }

    [Fact]
    public async Task ACoverChange_IsInTheHistoryLog()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        await db.Pages.SetCoverAsync(page.Id, Covers.Gradient("rose"));

        await using var connection = await db.OpenAsync();
        var logged = await connection.QuerySingleAsync<string>(
            "SELECT value FROM change_log WHERE entity = 'page' AND field = 'cover' ORDER BY id DESC LIMIT 1");
        Assert.Equal("gradient:rose", logged);
    }

    [Fact]
    public async Task DuplicateAndTemplates_KeepTheCover()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        await db.Pages.SetCoverAsync(page.Id, Covers.Gradient("forest"));

        var copy = await db.Templates.DuplicateAsync(page.Id);

        Assert.Equal("gradient:forest", copy.Cover);
    }

    // ---------- The files in use ----------

    private static void AgeTheFile(TestDatabase db, string stored) =>
        File.SetLastWriteTimeUtc(db.Pages.GetFilePath(stored), new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task ACoverPicture_InUse_IsNotCleanedUp_ADroppedOneIsKeptForTheHistory_AnOrphanGoes()
    {
        await using var db = await TestDatabase.CreateAsync();
        var files = db.Services.GetRequiredService<IFileStore>();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var first = db.TempFile("a.png");
        var second = db.TempFile("b.png");
        await File.WriteAllBytesAsync(first, [1]);
        await File.WriteAllBytesAsync(second, [2]);

        var firstName = Covers.ImageOf((await db.Pages.SetCoverImageAsync(page.Id, first)).Cover)!;
        var secondName = Covers.ImageOf((await db.Pages.SetCoverImageAsync(page.Id, second)).Cover)!;
        var orphan = await files.SaveAsync([9], ".png");
        foreach (var name in new[] { firstName, secondName, orphan })
            AgeTheFile(db, name);

        Assert.Equal(1, await db.FileCleanup.DeleteUnusedAsync());

        Assert.True(File.Exists(files.GetFullPath(secondName)));  // the cover now
        Assert.True(File.Exists(files.GetFullPath(firstName)));   // the cover before: the history can bring it back
        Assert.False(File.Exists(files.GetFullPath(orphan)));
    }

    [Fact]
    public async Task ACoverPicture_OnlyInABackup_IsKept()
    {
        await using var db = await TestDatabase.CreateAsync();
        var files = db.Services.GetRequiredService<IFileStore>();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var picture = db.TempFile("a.png");
        await File.WriteAllBytesAsync(picture, [1]);
        var stored = Covers.ImageOf((await db.Pages.SetCoverImageAsync(page.Id, picture)).Cover)!;

        await db.Backup.BackUpNowAsync();
        await db.Pages.DeleteAsync(page.Id);
        await db.Pages.EmptyTrashAsync();
        AgeTheFile(db, stored);

        Assert.Equal(0, await db.FileCleanup.DeleteUnusedAsync());
        Assert.True(File.Exists(files.GetFullPath(stored)));
    }

    [Fact]
    public async Task ABackupFromBeforeCovers_CanStillBeRead_AndItsPicturesKept()
    {
        await using var db = await TestDatabase.CreateAsync();
        var files = db.Services.GetRequiredService<IFileStore>();
        // An older backup: its pages table has no cover column, and it names one image
        const string source = "old-image.png";
        var backupPath = Path.Combine(db.Services.GetRequiredService<IBackupStore>().Folder, "old-backup.db");
        Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
        var connectionString = new SqliteConnectionStringBuilder { DataSource = backupPath, Pooling = false }.ToString();
        await using (var old = new SqliteConnection(connectionString))
        {
            await old.OpenAsync();
            await old.ExecuteAsync(
                """
                CREATE TABLE pages (id TEXT, title TEXT);
                CREATE TABLE blocks (id TEXT, props TEXT);
                CREATE TABLE change_log (entity TEXT, field TEXT, value TEXT);
                INSERT INTO blocks VALUES ('b', '{"source":"old-image.png"}');
                """);
        }

        var stored = await files.SaveAsync([1], ".png");
        File.Move(files.GetFullPath(stored), files.GetFullPath(source));
        File.SetLastWriteTimeUtc(files.GetFullPath(source), new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(0, await db.FileCleanup.DeleteUnusedAsync()); // no exception for the missing column; the image is still named there
        Assert.True(File.Exists(files.GetFullPath(source)));
    }
}
