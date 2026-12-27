using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Services;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>Pause and resume, the note after a stop, and the questions about time away.</summary>
public class TimerSessionTests
{
    private static async Task<(AppUnderTest App, PageEditorViewModel Editor)> StartedAsync()
    {
        var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        await editor.StartTimerCommand.ExecuteAsync(null);
        return (app, editor);
    }

    private static Task<TimeSpan> TotalAsync(AppUnderTest app, PageEditorViewModel editor) => app.Db.Time.GetTotalAsync(editor.Page.Id);

    [AvaloniaFact]
    public async Task Pause_StopsCounting_Resume_ContinuesTheSession()
    {
        var (app, editor) = await StartedAsync();
        await using var _ = app;
        var timer = app.Main.Timer;

        app.Db.Advance(TimeSpan.FromMinutes(10));
        await timer.PauseCommand.ExecuteAsync(null);

        Assert.True(timer.IsPaused);
        Assert.True(timer.HasTimer);
        Assert.False(timer.IsRunning);
        Assert.True(editor.IsTimerPausedHere);
        Assert.False(editor.IsTimerHere);
        Assert.Equal("0:10:00", timer.Elapsed);
        Assert.Null(await app.Db.Time.GetRunningAsync()); // nothing counts in the database either

        app.Db.Advance(TimeSpan.FromMinutes(30)); // the break
        Assert.Equal("0:10:00", timer.Elapsed);
        Assert.InRange((await TotalAsync(app, editor)).TotalMinutes, 10, 10.1);

        await timer.ResumeCommand.ExecuteAsync(null);
        app.Db.Advance(TimeSpan.FromMinutes(5));
        await timer.TickAsync();

        Assert.True(timer.IsRunning);
        Assert.Equal("0:15:00", timer.Elapsed); // the session: 10 minutes, then 5 more
        Assert.InRange((await TotalAsync(app, editor)).TotalMinutes, 15, 15.1);
        Assert.Equal(2, (await app.Db.Time.GetEntriesAsync(editor.Page.Id)).Count);
    }

    [AvaloniaFact]
    public async Task Stop_AsksForANote_SavedOnEverySegmentOfTheSession()
    {
        var (app, editor) = await StartedAsync();
        await using var _ = app;
        var timer = app.Main.Timer;
        app.Db.Advance(TimeSpan.FromMinutes(20));
        await timer.PauseCommand.ExecuteAsync(null);
        await timer.ResumeCommand.ExecuteAsync(null);
        app.Db.Advance(TimeSpan.FromMinutes(25));

        await timer.StopCommand.ExecuteAsync(null);

        Assert.False(timer.HasTimer);
        Assert.True(timer.IsNotePromptOpen);
        Assert.Equal($"45m on {editor.Page.Title}", timer.NoteSummary);

        timer.NoteText = "Wrote the brief";
        await timer.SaveNoteCommand.ExecuteAsync(null);

        Assert.False(timer.IsNotePromptOpen);
        var entries = await app.Db.Time.GetEntriesAsync(editor.Page.Id);
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e => Assert.Equal("Wrote the brief", e.Note));
    }

    [AvaloniaFact]
    public async Task StopRightAway_AsksNothing_AndSkipClosesTheCard()
    {
        var (app, editor) = await StartedAsync();
        await using var _ = app;
        var timer = app.Main.Timer;

        await timer.StopCommand.ExecuteAsync(null); // a few milliseconds: a mistake, not worth a question
        Assert.False(timer.IsNotePromptOpen);

        await editor.StartTimerCommand.ExecuteAsync(null);
        app.Db.Advance(TimeSpan.FromMinutes(5));
        await timer.StopCommand.ExecuteAsync(null);
        Assert.True(timer.IsNotePromptOpen);
        timer.SkipNoteCommand.Execute(null);
        Assert.False(timer.IsNotePromptOpen);
        Assert.All(await app.Db.Time.GetEntriesAsync(editor.Page.Id), e => Assert.Null(e.Note));
    }

    [AvaloniaFact]
    public async Task TheComputerSleeping_IsAskedAbout_RemoveKeepOrStop()
    {
        // Removing it: the 90 minutes go, the timer goes on
        var (app, editor) = await StartedAsync();
        await using (app)
        {
            app.Dialogs.ChoiceAnswer = 0;
            app.Db.Advance(TimeSpan.FromMinutes(90));
            await app.Main.Timer.TickAsync();

            var (message, choices) = Assert.Single(app.Dialogs.Questions);
            Assert.Contains("asleep", message);
            Assert.Contains("1h 30m", message);
            Assert.StartsWith("Remove the 1h 30m", choices[0]);
            Assert.True(app.Main.Timer.IsRunning);
            Assert.True((await TotalAsync(app, editor)).TotalMinutes < 1);
        }

        // Keeping it
        (app, editor) = await StartedAsync();
        await using (app)
        {
            app.Dialogs.ChoiceAnswer = 1;
            app.Db.Advance(TimeSpan.FromMinutes(90));
            await app.Main.Timer.TickAsync();

            Assert.True(app.Main.Timer.IsRunning);
            Assert.InRange((await TotalAsync(app, editor)).TotalMinutes, 90, 90.1);
        }

        // Stopping where it went to sleep
        (app, editor) = await StartedAsync();
        await using (app)
        {
            app.Dialogs.ChoiceAnswer = 2;
            app.Db.Advance(TimeSpan.FromMinutes(90));
            await app.Main.Timer.TickAsync();

            Assert.False(app.Main.Timer.HasTimer);
            Assert.True((await TotalAsync(app, editor)).TotalMinutes < 1);
        }
    }

    [AvaloniaFact]
    public async Task BeingIdle_IsAskedAboutWhenYouAreBack_NotWhileAway()
    {
        var (app, editor) = await StartedAsync();
        await using var _ = app;
        app.Dialogs.ChoiceAnswer = 0;

        // Eleven minutes without touching anything (the limit is ten): remembered, not asked yet
        for (var minute = 1; minute <= 12; minute++)
        {
            app.Idle.Idle = TimeSpan.FromMinutes(minute);
            app.Db.Advance(TimeSpan.FromMinutes(1));
            await app.Main.Timer.TickAsync();
        }

        Assert.Empty(app.Dialogs.Questions);

        // Back at the keyboard
        app.Idle.Idle = TimeSpan.FromSeconds(2);
        app.Db.Advance(TimeSpan.FromMinutes(1));
        await app.Main.Timer.TickAsync();

        var (message, _) = Assert.Single(app.Dialogs.Questions);
        Assert.Contains("away from the computer", message);
        Assert.Contains("13m", message);
        Assert.True((await TotalAsync(app, editor)).TotalMinutes < 1); // the 13 minutes were removed
        Assert.True(app.Main.Timer.IsRunning);
    }

    [AvaloniaFact]
    public async Task ShortIdleTimes_AndTheOffSetting_AskNothing()
    {
        var (app, _) = await StartedAsync();
        await using var _ = app;
        var settings = (ISettingsStoreAccess)new ISettingsStoreAccess(app);

        for (var minute = 1; minute <= 8; minute++) // under ten minutes
        {
            app.Idle.Idle = TimeSpan.FromMinutes(minute);
            app.Db.Advance(TimeSpan.FromMinutes(1));
            await app.Main.Timer.TickAsync();
        }

        app.Idle.Idle = TimeSpan.Zero;
        await app.Main.Timer.TickAsync();
        Assert.Empty(app.Dialogs.Questions);

        await settings.SetIdleMinutesAsync(0); // off: even a long idle time isn't asked about
        for (var minute = 1; minute <= 15; minute++)
        {
            app.Idle.Idle = TimeSpan.FromMinutes(minute);
            app.Db.Advance(TimeSpan.FromMinutes(1));
            await app.Main.Timer.TickAsync();
        }

        app.Idle.Idle = TimeSpan.Zero;
        await app.Main.Timer.TickAsync();
        Assert.Empty(app.Dialogs.Questions);
    }

    [AvaloniaFact]
    public async Task ATimerLeftRunning_AfterTheAppWasClosed_IsAskedAboutAtStartup()
    {
        await using var app = await AppUnderTest.StartAsync();
        var page = (await app.Db.Pages.CreateAsync("Work", null))!;
        var started = (await app.Db.Time.StartAsync(page.Id)).StartedAt;
        await new ISettingsStoreAccess(app).SetLastSeenAsync(started + TimeSpan.FromMinutes(40)); // the app closed 40 minutes in

        app.Db.Advance(TimeSpan.FromHours(5));
        app.Dialogs.ChoiceAnswer = 2; // stop where it was closed
        await app.Main.Timer.LoadCommand.ExecuteAsync(null);

        var (message, _) = Assert.Single(app.Dialogs.Questions);
        Assert.Contains("closed", message);
        Assert.Contains("“Work”", message); // the title, though the page isn't open
        Assert.False(app.Main.Timer.HasTimer);
        Assert.Equal(TimeSpan.FromMinutes(40), await app.Db.Time.GetTotalAsync(page.Id));
    }

    [AvaloniaFact]
    public async Task ATimerThatRanForHalfADay_WithNoRecordOfTheApp_IsAskedAbout_KeepOrStop()
    {
        await using var app = await AppUnderTest.StartAsync();
        var page = (await app.Db.Pages.CreateAsync("Work", null))!;
        await app.Db.Time.StartAsync(page.Id);
        app.Db.Advance(TimeSpan.FromHours(10));

        app.Dialogs.ChoiceAnswer = 0; // keep
        await app.Main.Timer.LoadCommand.ExecuteAsync(null);
        Assert.True(app.Main.Timer.IsRunning);
        Assert.Contains("10h 00m", Assert.Single(app.Dialogs.Questions).Message);

        app.Dialogs.ChoiceAnswer = 1; // stop now
        await app.Main.Timer.LoadCommand.ExecuteAsync(null);
        Assert.False(app.Main.Timer.HasTimer);
    }

    [AvaloniaFact]
    public async Task TheTopBarPill_ShowsStartThenTimePauseAndStop_TheSidebarCardFollows()
    {
        var app = await AppUnderTest.StartAsync();
        await using var _ = app;
        var editor = await app.NewPageAsync();
        await app.SettleAsync();

        Border? Pill() => app.Window.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("timerPill"));
        bool Shows(string text) => Pill()!.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text && t.IsEffectivelyVisible);
        bool CardShown() => app.Window.GetVisualDescendants().OfType<Border>().Any(b => b.Classes.Contains("timerCard") && b.IsEffectivelyVisible);

        Assert.True(Shows("Start timer"));
        Assert.DoesNotContain("live", Pill()!.Classes);
        Assert.False(CardShown());

        await editor.StartTimerCommand.ExecuteAsync(null);
        await app.SettleAsync();
        Assert.Contains("live", Pill()!.Classes);
        Assert.False(Shows("Start timer"));
        Assert.True(Shows(app.Main.Timer.Elapsed));
        Assert.True(CardShown());

        await app.Main.Timer.PauseCommand.ExecuteAsync(null);
        await app.SettleAsync();
        Assert.Contains("paused", Pill()!.Classes);
        Assert.True(Shows("Paused"));

        await app.Main.Timer.StopCommand.ExecuteAsync(null);
        await app.SettleAsync();
        Assert.True(Shows("Start timer"));
        Assert.False(CardShown()); // the note card appears only if there was something to note
    }

    [AvaloniaFact]
    public async Task TheNoteCard_ShowsAfterAStop_EnterSavesTheNote()
    {
        var (app, editor) = await StartedAsync();
        await using var _ = app;
        app.Db.Advance(TimeSpan.FromMinutes(12));
        await app.Main.Timer.StopCommand.ExecuteAsync(null);
        await app.SettleAsync();

        var card = app.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("timerCard") && b.IsEffectivelyVisible);
        var box = card.GetVisualDescendants().OfType<TextBox>().Single();
        Assert.True(box.IsFocused); // ready to type

        await app.TypeAsync("Outline");
        await app.PressAsync(Avalonia.Input.Key.Enter);
        await app.WaitUntilAsync(() => !app.Main.Timer.IsNotePromptOpen);

        Assert.Equal("Outline", (await app.Db.Time.GetEntriesAsync(editor.Page.Id)).Single().Note);
    }
}

/// <summary>Reaches the test app's fake settings (the timer reads them live).</summary>
internal sealed class ISettingsStoreAccess(AppUnderTest app)
{
    private NetNote.Settings.ISettingsStore Store => (NetNote.Settings.ISettingsStore)app.Services.GetService(typeof(NetNote.Settings.ISettingsStore))!;

    public Task SetIdleMinutesAsync(int minutes) => Store.SaveAsync(Store.Current with { IdleMinutes = minutes });

    public Task SetLastSeenAsync(DateTimeOffset when) => Store.SaveAsync(Store.Current with { LastSeenAt = when });
}
