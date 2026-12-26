using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>The "@" and "[[" picker: pages, dates in to-dos, and creating a page.</summary>
public class LinkPickerTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    [Theory]
    [InlineData("see [[pro", 4, 2)]
    [InlineData("ask @ann", 4, 1)]
    [InlineData("@", 0, 1)]
    [InlineData("(@x", 1, 1)]
    [InlineData("me@work", -1, 0)]       // inside a word: an email, not a mention
    [InlineData("done [[a]] ok", -1, 0)] // closed
    [InlineData("@a  b", -1, 0)]         // a double space ends it
    public void Triggers(string text, int start, int length) =>
        Assert.Equal((start, length), BlockViewModel.OpenLinkStart(text));

    [Fact]
    public void DateChoices_FilterByWhatsTyped()
    {
        var today = new DateOnly(2026, 12, 23); // Wednesday
        Assert.Equal(["Today", "Tomorrow", "Next week"], BlockViewModel.DateChoices("", today).Select(c => c.Label));
        Assert.Equal([("Friday", new DateOnly(2026, 12, 25))], BlockViewModel.DateChoices("fri", today));
        Assert.Equal([new DateOnly(2027, 1, 15)], BlockViewModel.DateChoices("2027-01-15", today).Select(c => c.Date));
    }

    [AvaloniaFact]
    public async Task At_InText_LinksAPage()
    {
        await using var app = await AppUnderTest.StartAsync();
        var target = (await app.Db.Pages.CreateAsync("Anna's notes", null))!;
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();

        await app.TypeAsync("ask @ann");
        await app.WaitUntilAsync(() => block.IsLinkMenuOpen && block.LinkItems.Count > 0);
        Assert.Equal("Anna's notes", block.LinkItems[0].Title);

        await app.PressAsync(Key.Enter);
        await app.WaitUntilAsync(() => !block.IsLinkMenuOpen);
        Assert.Equal($"ask {PageLinks.Markdown("Anna's notes", target.Id)}", block.Content);
    }

    [AvaloniaFact]
    public async Task At_InAToDo_OffersDates_AndSetsTheDueDate()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();
        await app.TypeAsync("[] Call Bob");
        await app.WaitUntilAsync(() => block.IsTodo);

        await app.TypeAsync(" @tom");
        await app.WaitUntilAsync(() => block.IsLinkMenuOpen && block.LinkItems.Count > 0);
        Assert.Equal("Tomorrow", block.LinkItems[0].Title);

        await app.PressAsync(Key.Enter);
        await app.WaitUntilAsync(() => block.HasDue);
        Assert.Equal(Today.AddDays(1), block.Due);
        Assert.Equal("Call Bob", block.Content);
    }

    [AvaloniaFact]
    public async Task Create_MakesASubpage_AndLinksIt()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var block = await app.FirstBlockAsync();

        await app.TypeAsync("next: [[Launch plan");
        await app.WaitUntilAsync(() => block.LinkItems.Any(i => i.Title == "Create \"Launch plan\""));
        await block.LinkItems.Single(i => i.Title.StartsWith("Create")).ChooseCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => !block.IsLinkMenuOpen);

        var child = Assert.Single(await app.Db.PageRepository.GetChildrenAsync(editor.Page.Id));
        Assert.Equal("Launch plan", child.Title);
        Assert.Equal($"next: {PageLinks.Markdown("Launch plan", child.Id)}", block.Content);
        Assert.Contains(editor.Page.Children, n => n.Id == child.Id); // in the sidebar, under this page
    }
}
