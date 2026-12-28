using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Enums;
using NetNote.Core.Services;

namespace NetNote.Tests;

public class QuickCaptureTests
{
    private static QuickCaptureService Capture(TestDatabase db) => db.Services.GetRequiredService<QuickCaptureService>();

    [Fact]
    public async Task APlainLine_BecomesAParagraph_AtTheEndOfTodaysJournalPage()
    {
        await using var db = await TestDatabase.CreateAsync();

        var page = await Capture(db).AddToTodayAsync("  call the bank  ");

        Assert.NotNull(page);
        // "Today" by the computer's clock, as the Today view and the Journal use it
        var today = DateOnly.FromDateTime(db.Services.GetRequiredService<NetNote.Core.Abstractions.IClock>().UtcNow.ToLocalTime().DateTime);
        Assert.Equal(today.ToString("yyyy-MM-dd"), page.Title);
        var blocks = await db.Blocks.GetByPageAsync(page.Id);
        var only = Assert.Single(blocks);
        Assert.Equal((BlockType.Paragraph, "call the bank"), (only.Type, only.Content));
    }

    [Fact]
    public async Task ASecondNote_GoesBelowTheFirst_OnTheSamePage()
    {
        await using var db = await TestDatabase.CreateAsync();

        var first = await Capture(db).AddToTodayAsync("one");
        var second = await Capture(db).AddToTodayAsync("two");

        Assert.Equal(first!.Id, second!.Id);
        var blocks = (await db.Blocks.GetByPageAsync(first.Id)).OrderBy(b => b.SortKey, StringComparer.Ordinal).Select(b => b.Content);
        Assert.Equal(["one", "two"], blocks);
    }

    [Theory]
    [InlineData("- [ ] pay rent", BlockType.Todo, "pay rent")]
    [InlineData("[ ] pay rent", BlockType.Paragraph, "[ ] pay rent")] // only the Markdown form is a to-do
    [InlineData("# Ideas", BlockType.Heading, "Ideas")]
    [InlineData("- milk", BlockType.BulletedList, "milk")]
    [InlineData("> wise words", BlockType.Quote, "wise words")]
    public async Task MarkdownInTheNote_GivesTheMatchingBlock(string text, BlockType type, string content)
    {
        await using var db = await TestDatabase.CreateAsync();

        var page = await Capture(db).AddToTodayAsync(text);

        var block = Assert.Single(await db.Blocks.GetByPageAsync(page!.Id));
        Assert.Equal((type, content), (block.Type, block.Content));
    }

    [Fact]
    public async Task ATodoNote_IsUnchecked_AndShowsInTheTasksList()
    {
        await using var db = await TestDatabase.CreateAsync();

        var page = await Capture(db).AddToTodayAsync("- [ ] send the invoice");

        var todo = Assert.Single(await db.Blocks.GetByPageAsync(page!.Id));
        Assert.False(todo.Props.Checked);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    public async Task NothingToAdd_ChangesNothing_AndCreatesNoPage(string? text)
    {
        await using var db = await TestDatabase.CreateAsync();

        Assert.Null(await Capture(db).AddToTodayAsync(text));

        Assert.Empty(await db.Pages.GetChildrenAsync(null)); // not even the Journal
    }

    [Fact]
    public async Task ALongPaste_IsCutAtTheLimit()
    {
        await using var db = await TestDatabase.CreateAsync();

        var page = await Capture(db).AddToTodayAsync(new string('x', QuickCaptureService.MaxLength + 500));

        var block = Assert.Single(await db.Blocks.GetByPageAsync(page!.Id));
        Assert.Equal(QuickCaptureService.MaxLength, block.Content.Length);
    }
}
