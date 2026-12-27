namespace NetNote.Tests;

/// <summary>Stopping where you left, taking away time out of a running timer, and notes on entries.</summary>
public class TimeAwayTests
{
    [Fact]
    public async Task StopAt_EndsTheEntryAtThatTime_NotNow()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Work", null))!;
        var entry = await db.Time.StartAsync(page.Id);

        db.Advance(TimeSpan.FromMinutes(90));
        var stopped = await db.Time.StopAsync(at: entry.StartedAt + TimeSpan.FromMinutes(20));

        Assert.Equal(TimeSpan.FromMinutes(20), stopped!.Duration(DateTimeOffset.UtcNow));
        Assert.Equal(TimeSpan.FromMinutes(20), await db.Time.GetTotalAsync(page.Id));
        Assert.Null(await db.Time.GetRunningAsync());
    }

    [Fact]
    public async Task StopAt_NeverBeforeTheStart_AnEmptyEntryIsRemoved()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Work", null))!;
        var entry = await db.Time.StartAsync(page.Id);
        db.Advance(TimeSpan.FromMinutes(5));

        Assert.Null(await db.Time.StopAsync(at: entry.StartedAt - TimeSpan.FromHours(1)));

        Assert.Empty(await db.Time.GetEntriesAsync(page.Id));
        Assert.Null(await db.Time.GetRunningAsync());
    }

    [Fact]
    public async Task RemoveAwayTime_CutsItOut_AndTheTimerGoesOn()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Work", null))!;
        var start = (await db.Time.StartAsync(page.Id)).StartedAt;

        db.Advance(TimeSpan.FromMinutes(60));
        var (ended, running) = (await db.Time.RemoveAwayTimeAsync(start + TimeSpan.FromMinutes(20), start + TimeSpan.FromMinutes(60)))!.Value;

        Assert.Equal(start + TimeSpan.FromMinutes(20), ended!.EndedAt);
        Assert.True(running.IsRunning);
        Assert.Equal(page.Id, running.PageId);
        Assert.Equal(start + TimeSpan.FromMinutes(60), running.StartedAt);
        Assert.Equal(running.Id, (await db.Time.GetRunningAsync())!.Id);

        // 20 minutes before the break, the time since (a few ms) after it: the 40 away minutes aren't counted
        db.Advance(TimeSpan.FromMinutes(10));
        var total = await db.Time.GetTotalAsync(page.Id);
        Assert.InRange(total.TotalMinutes, 30, 30.1);
    }

    [Fact]
    public async Task RemoveAwayTime_WithoutATimer_DoesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();
        Assert.Null(await db.Time.RemoveAwayTimeAsync(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task Notes_AreSavedOnEntries_ShowInTheCsv_AndCanBeCleared()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Client, A", null))!;
        var first = await db.Time.AddEntryAsync(page.Id, new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var second = await db.Time.AddEntryAsync(page.Id, new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 1, 11, 30, 0, TimeSpan.Zero));

        await db.Time.SetNoteAsync([first.Id, second.Id], "  Wrote the \"brief\", then sent it  ");

        var entries = await db.Time.GetEntriesAsync(page.Id);
        Assert.All(entries, e => Assert.Equal("Wrote the \"brief\", then sent it", e.Note));
        var csv = await db.Time.ExportCsvAsync(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero));
        Assert.Contains(",\"Wrote the \"\"brief\"\", then sent it\"", csv);

        await db.Time.SetNoteAsync(first, "   "); // empty: no note
        Assert.Null((await db.Time.GetEntriesAsync(page.Id)).Single(e => e.Id == first.Id).Note);
    }

    [Fact]
    public async Task EditingAnEntrysTime_KeepsItsNote()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Work", null))!;
        var start = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var entry = await db.Time.AddEntryAsync(page.Id, start, start.AddHours(1));
        await db.Time.SetNoteAsync(entry, "Design");

        var current = (await db.Time.GetEntriesAsync(page.Id)).Single();
        await db.Time.UpdateEntryAsync(current, start, start.AddMinutes(90));

        var after = (await db.Time.GetEntriesAsync(page.Id)).Single();
        Assert.Equal(("Design", TimeSpan.FromMinutes(90)), (after.Note, after.Duration(DateTimeOffset.UtcNow)));
    }
}
