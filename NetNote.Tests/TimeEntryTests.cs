using NetNote.Core.Services;

namespace NetNote.Tests;

public class TimeEntryTests
{
    [Theory]
    [InlineData("1h 30m", 90)]
    [InlineData("1h", 60)]
    [InlineData("45m", 45)]
    [InlineData("90", 90)]
    [InlineData("1:30", 90)]
    [InlineData("1.5h", 90)]
    [InlineData(" 2H15M ", 135)]
    public void ParseDuration(string text, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), TimeService.ParseDuration(text));

    [Theory]
    [InlineData("")]
    [InlineData("0m")]
    [InlineData("abc")]
    [InlineData("1:75")]
    [InlineData("h")]
    public void ParseDuration_NotADuration(string text) => Assert.Null(TimeService.ParseDuration(text));

    [Fact]
    public async Task AddAndUpdate_ChangeTheTotal()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("P", null))!;
        var start = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

        var entry = await db.Time.AddEntryAsync(page.Id, start, start.AddMinutes(90));
        Assert.Equal(TimeSpan.FromMinutes(90), await db.Time.GetTotalAsync(page.Id));

        await db.Time.UpdateEntryAsync(entry, start, start.AddMinutes(30));
        Assert.Equal(TimeSpan.FromMinutes(30), await db.Time.GetTotalAsync(page.Id));

        await Assert.ThrowsAsync<ArgumentException>(() => db.Time.AddEntryAsync(page.Id, start, start));
    }

    [Fact]
    public async Task ExportCsv_OneLinePerEntry_TitlesWithCommasQuoted()
    {
        await using var db = await TestDatabase.CreateAsync();
        var page = (await db.Pages.CreateAsync("Client A, design", null))!;
        var start = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        await db.Time.AddEntryAsync(page.Id, start, start.AddMinutes(45));

        var csv = await db.Time.ExportCsvAsync(start.AddDays(-1), start.AddDays(1));

        var lines = csv.TrimEnd().Split('\n');
        Assert.Equal("Date,Page,Start,End,Hours,Note", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"Client A, design\"", lines[1]);
        Assert.EndsWith(",0.75,", lines[1]); // no note
    }
}
