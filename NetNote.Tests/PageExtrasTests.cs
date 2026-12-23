namespace NetNote.Tests;

public class PageExtrasTests
{
    [Fact]
    public async Task IconAndFavorite_AreSavedAndListed()
    {
        await using var db = await TestDatabase.CreateAsync();
        var b = (await db.Pages.CreateAsync("B", null))!;
        var a = (await db.Pages.CreateAsync("A", null))!;
        await db.Pages.CreateAsync("Not a favorite", null);

        await db.Pages.SetIconAsync(a.Id, "🚀");
        await db.Pages.SetFavoriteAsync(a.Id, true);
        await db.Pages.SetFavoriteAsync(b.Id, true);

        var read = (await db.PageRepository.GetByIdAsync(a.Id))!;
        Assert.Equal("🚀", read.Icon);
        Assert.True(read.IsFavorite);
        Assert.Equal(["A", "B"], (await db.Pages.GetFavoritesAsync()).Select(p => p.Title));

        await db.Pages.SetIconAsync(a.Id, null);
        Assert.Null((await db.PageRepository.GetByIdAsync(a.Id))!.Icon);
    }

    [Fact]
    public async Task DeletedFavorite_IsNotListed()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("A", null))!;
        await db.Pages.SetFavoriteAsync(page.Id, true);

        await db.Pages.DeleteAsync(page.Id);

        Assert.Empty(await db.Pages.GetFavoritesAsync());
    }

    [Fact]
    public async Task DailyNote_IsCreatedOnceInsideJournal()
    {
        await using var db = await TestDatabase.CreateAsync();
        var day = new DateOnly(2026, 12, 23);

        var first = await db.Pages.GetOrCreateDailyNoteAsync(day);
        var again = await db.Pages.GetOrCreateDailyNoteAsync(day);
        var next = await db.Pages.GetOrCreateDailyNoteAsync(day.AddDays(1));

        Assert.Equal("2026-12-23", first.Title);
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(first.ParentId, next.ParentId);
        var journal = Assert.Single(await db.Pages.GetChildrenAsync(null));
        Assert.Equal("Journal", journal.Title);
        Assert.Equal(2, (await db.Pages.GetChildrenAsync(journal.Id)).Count);
    }
}
