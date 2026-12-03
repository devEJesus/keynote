using Dapper;

namespace NetNote.Tests;

public class PageTests
{
    [Fact]
    public async Task Repository_RoundTripsEveryField()
    {
        // Guards the SELECT column order: Dapper maps columns to the Page constructor by position
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Parent", null))!;
        var child = (await db.Pages.CreateAsync("Child", parent.Id))!;

        var read = await db.PageRepository.GetByIdAsync(child.Id);

        Assert.Equal(child, read);
    }

    [Fact]
    public async Task Create_WithoutTitle_GetsDefaultTitle()
    {
        await using var db = await TestDatabase.CreateAsync();

        var page = (await db.Pages.CreateAsync("   ", null))!;

        Assert.False(string.IsNullOrWhiteSpace(page.Title));
    }

    [Fact]
    public async Task Create_AppendsAfterSiblings()
    {
        await using var db = await TestDatabase.CreateAsync();
        await db.Pages.CreateAsync("A", null);
        await db.Pages.CreateAsync("B", null);
        await db.Pages.CreateAsync("C", null);

        var titles = (await db.Pages.GetChildrenAsync(null)).Select(p => p.Title);

        Assert.Equal(["A", "B", "C"], titles);
    }

    [Fact]
    public async Task Rename_TrimsAndReturnsSavedTitle()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Old", null))!;

        var renamed = await db.Pages.RenameAsync(page.Id, "  New title  ");

        Assert.Equal("New title", renamed.Title);
        Assert.Equal("New title", (await db.PageRepository.GetByIdAsync(page.Id))!.Title);
    }

    [Fact]
    public async Task Rename_LogsOnlyTheTitle()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Old", null))!;

        await db.Pages.RenameAsync(page.Id, "New");

        await using var connection = await db.OpenAsync();
        var fields = await connection.QueryAsync<string>(
            "SELECT field FROM change_log WHERE entity_id = @Id ORDER BY id DESC LIMIT 1",
            new { Id = page.Id.ToString("D") });
        Assert.Equal("title", Assert.Single(fields));
    }

    [Fact]
    public async Task Delete_HidesPageFromItsParent()
    {
        await using var db = await TestDatabase.CreateAsync();
        var parent = (await db.Pages.CreateAsync("Parent", null))!;
        var child = (await db.Pages.CreateAsync("Child", parent.Id))!;
        Assert.True(await db.Pages.HasChildrenAsync(parent.Id));

        await db.Pages.DeleteAsync(child.Id);

        Assert.False(await db.Pages.HasChildrenAsync(parent.Id));
        Assert.NotNull((await db.PageRepository.GetByIdAsync(child.Id))!.DeletedAt); // soft delete: still there
    }

    [Fact]
    public async Task RenameDeletedPage_Fails()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Page", null))!;
        await db.Pages.DeleteAsync(page.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Pages.RenameAsync(page.Id, "x"));
    }
}
