using Avalonia.Headless.XUnit;

namespace NetNote.UiTests;

public class TimeEntriesTests
{
    [AvaloniaFact]
    public async Task LogTime_ThenChangeItsDuration_ThenRemoveIt()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        Assert.Equal("Log time", editor.TimeButtonText);

        editor.LogDuration = "1h 30m";
        editor.LogDate = DateTime.Today.AddDays(-2);
        await editor.LogTimeCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => editor.TimeTotal == "Total 1h 30m");

        var entry = Assert.Single(editor.TimeEntries);
        entry.Duration = "45m";
        await entry.SaveDurationCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => editor.TimeTotal == "Total 45m");

        await editor.TimeEntries[0].DeleteCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => editor.TimeTotal == "" && editor.TimeEntries.Count == 0);
        Assert.Equal("Log time", editor.TimeButtonText);
    }

    [AvaloniaFact]
    public async Task LogTime_RefusesSomethingThatIsntADuration()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();

        editor.LogDuration = "soon";

        Assert.False(editor.LogTimeCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task ExportCsv_WritesTheWeeksEntries()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        editor.LogDuration = "2h";
        editor.LogDate = DateTime.Today;
        await editor.LogTimeCommand.ExecuteAsync(null);

        var file = app.Db.TempFile("week.csv");
        app.Dialogs.FileToPick = file;
        await app.Main.Timer.LoadReportCommand.ExecuteAsync(null);
        await app.Main.Timer.ExportCsvCommand.ExecuteAsync(null);

        var lines = (await File.ReadAllTextAsync(file)).TrimEnd().Split('\n');
        Assert.Equal("Date,Page,Start,End,Hours,Note", lines[0].TrimStart('﻿'));
        Assert.EndsWith(",2.00,", Assert.Single(lines[1..]));
    }
}
