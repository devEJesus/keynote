namespace NetNote.Tests;

public class TimeTests
{
    // The fake clock moves 1 ms per read; these tests move it on in bigger steps by reading it in a loop
    private static void Wait(TestDatabase db, int ms)
    {
        for (var i = 0; i < ms; i++)
            _ = db.Clock.UtcNow;
    }

    [Fact]
    public async Task StartStop_RecordsTime_AndSubpagesAddUpIntoTheProject()
    {
        await using var db = await TestDatabase.CreateAsync();
        var project = (await db.Pages.CreateAsync("Project", null))!;
        var task = (await db.Pages.CreateAsync("Task", project.Id))!;

        await db.Time.StartAsync(project.Id);
        Wait(db, 1000);
        await db.Time.StopAsync();
        await db.Time.StartAsync(task.Id);
        Wait(db, 500);
        await db.Time.StopAsync();

        var projectTotal = await db.Time.GetTotalAsync(project.Id);
        var taskTotal = await db.Time.GetTotalAsync(task.Id);
        Assert.InRange(taskTotal.TotalMilliseconds, 500, 510);
        Assert.InRange(projectTotal.TotalMilliseconds, 1500, 1520); // its own time and its task's
        Assert.Null(await db.Time.GetRunningAsync());
    }

    [Fact]
    public async Task StartingAnotherPage_StopsTheRunningTimer()
    {
        await using var db = await TestDatabase.CreateAsync();
        var a = (await db.Pages.CreateAsync("A", null))!;
        var b = (await db.Pages.CreateAsync("B", null))!;

        await db.Time.StartAsync(a.Id);
        await db.Time.StartAsync(b.Id);

        var running = await db.Time.GetRunningAsync();
        Assert.Equal(b.Id, running!.PageId);
        Assert.All(await db.Time.GetEntriesAsync(a.Id), e => Assert.False(e.IsRunning));
    }

    [Fact]
    public async Task Report_CountsOnlyTheTimeInsideThePeriod()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Work", null))!;

        await db.Time.StartAsync(page.Id);
        Wait(db, 100);
        var from = db.Clock.UtcNow;
        Wait(db, 300);
        var to = db.Clock.UtcNow;
        Wait(db, 100);
        await db.Time.StopAsync();

        var report = Assert.Single(await db.Time.GetReportAsync(from, to));
        Assert.Equal("Work", report.Title);
        Assert.InRange(report.Time.TotalMilliseconds, 300, 302);
    }

    [Fact]
    public async Task DeletedEntry_IsNotCounted()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        await db.Time.StartAsync(page.Id);
        Wait(db, 200);
        var entry = (await db.Time.StopAsync())!;

        await db.Time.DeleteEntryAsync(entry);

        Assert.Equal(TimeSpan.Zero, await db.Time.GetTotalAsync(page.Id));
    }

    [Theory]
    [InlineData(0, 45, 0, "45m")]
    [InlineData(2, 5, 0, "2h 05m")]
    [InlineData(0, 0, 30, "0m")]
    public void Format(int hours, int minutes, int seconds, string expected) =>
        Assert.Equal(expected, NetNote.Core.Services.TimeService.Format(new TimeSpan(hours, minutes, seconds)));
}
