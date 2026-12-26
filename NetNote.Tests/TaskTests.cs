using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Services;

namespace NetNote.Tests;

public class TaskTests
{
    private static readonly DateOnly Today = new(2026, 12, 23); // a Wednesday

    [Theory]
    [InlineData("today", "2026-12-23")]
    [InlineData("tomorrow", "2026-12-24")]
    [InlineData("fri", "2026-12-25")]
    [InlineData("Friday", "2026-12-25")]
    [InlineData("wed", "2026-12-30")]        // today is Wednesday: the next one
    [InlineData("next-week", "2026-12-28")]  // next Monday
    [InlineData("2027-01-15", "2027-01-15")]
    public void Parse_Tokens(string token, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), DueDates.Parse(token, Today));

    [Theory]
    [InlineData("fr")]       // too short to be a weekday
    [InlineData("meeting")]
    [InlineData("2027-13-01")]
    public void Parse_NotADate(string token) => Assert.Null(DueDates.Parse(token, Today));

    [Fact]
    public void Detect_SpaceAfterTheToken_SetsTheDateAndRemovesIt()
    {
        var result = DueDates.Detect("Call Bob @fri", "Call Bob @fri ", Today);
        Assert.Equal((new DateOnly(2026, 12, 25), "Call Bob"), result);

        Assert.Null(DueDates.Detect("email me@work", "email me@work ", Today)); // not at the start of a word
        Assert.Null(DueDates.Detect("@meeting", "@meeting ", Today));          // not a date
    }

    [Fact]
    public void Describe_RelativeToToday()
    {
        Assert.Equal("Today", DueDates.Describe(Today, Today));
        Assert.Equal("Tomorrow", DueDates.Describe(Today.AddDays(1), Today));
        Assert.Equal("Yesterday", DueDates.Describe(Today.AddDays(-1), Today));
    }

    [Fact]
    public async Task Tasks_AreGroupedByDueDate_AcrossPages_DeletedPagesLeftOut()
    {
        await using var db = await TestDatabase.CreateAsync();
        var work = (await db.Pages.CreateAsync("Work", null))!;
        var home = (await db.Pages.CreateAsync("Home", null))!;
        var gone = (await db.Pages.CreateAsync("Gone", null))!;

        async Task AddAsync(Guid page, string text, int? inDays, bool done = false)
        {
            var todo = await db.Blocks.CreateAsync(page, BlockType.Todo, text);
            if (inDays is { } days)
                await db.Blocks.SetDueAsync(todo.Id, Today.AddDays(days));
            if (done)
                await db.Blocks.SetCheckedAsync(todo.Id, true);
        }

        await AddAsync(work.Id, "late", -2);
        await AddAsync(work.Id, "now", 0);
        await AddAsync(home.Id, "soon", 3);
        await AddAsync(home.Id, "far", 30);
        await AddAsync(home.Id, "whenever", null);
        await AddAsync(gone.Id, "hidden", 0);
        await db.Pages.DeleteAsync(gone.Id);
        await db.Blocks.CreateAsync(work.Id, BlockType.Paragraph, "not a task");

        var groups = await db.Tasks.GetTasksAsync(Today);

        Assert.Equal(
            ["Overdue:late", "Today:now", "Upcoming:soon", "Later:far", "NoDate:whenever"],
            groups.SelectMany(g => g.Tasks.Select(t => $"{g.Group}:{t.Block.Content}")));
        Assert.Equal("Work", groups[0].Tasks[0].PageTitle);
    }

    [Fact]
    public async Task DueOn_ListsTheTasksOfThatDay()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var todo = await db.Blocks.CreateAsync(page.Id, BlockType.Todo, "pay rent");
        await db.Blocks.SetDueAsync(todo.Id, Today);

        Assert.Equal(["pay rent"], (await db.Tasks.GetDueOnAsync(Today)).Select(t => t.Block.Content));
        Assert.Empty(await db.Tasks.GetDueOnAsync(Today.AddDays(1)));
    }
}
