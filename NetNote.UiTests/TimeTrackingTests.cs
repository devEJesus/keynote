using Avalonia.Headless.XUnit;

namespace NetNote.UiTests;

public class TimeTrackingTests
{
    [AvaloniaFact]
    public async Task StartTimer_ShowsItOnThePageAndInTheSidebar_StopShowsTheTotal()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();

        await editor.StartTimerCommand.ExecuteAsync(null);

        Assert.True(editor.IsTimerHere);
        Assert.True(app.Main.Timer.IsRunning);
        Assert.Equal(editor.Page.Title, app.Main.Timer.RunningTitle);
        Assert.Matches(@"^\d+:\d\d:\d\d$", app.Main.Timer.Elapsed);

        await app.Main.Timer.StopCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => editor.TimeTotal.StartsWith("Total"));

        Assert.False(editor.IsTimerHere);
        Assert.False(app.Main.Timer.IsRunning);
        Assert.Null(await app.Db.Time.GetRunningAsync());
    }

    [AvaloniaFact]
    public async Task StartingOnAnotherPage_MovesTheTimer()
    {
        await using var app = await AppUnderTest.StartAsync();
        var first = await app.NewPageAsync();
        await first.StartTimerCommand.ExecuteAsync(null);

        var second = await app.NewPageAsync();
        Assert.False(second.IsTimerHere);
        await second.StartTimerCommand.ExecuteAsync(null);

        Assert.True(second.IsTimerHere);
        Assert.Equal(second.Page.Id, (await app.Db.Time.GetRunningAsync())!.PageId);
    }
}
