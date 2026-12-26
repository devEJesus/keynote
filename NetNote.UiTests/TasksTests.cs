using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.Core.Enums;

namespace NetNote.UiTests;

public class TasksTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    [AvaloniaFact]
    public async Task AtDate_InATodo_SetsTheDueDate_AndUndoGivesTheTextBack()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();
        await app.TypeAsync("[] Call Bob");
        await app.WaitUntilAsync(() => block.IsTodo);

        await app.TypeAsync(" @tomorrow ");
        await app.WaitUntilAsync(() => block.HasDue);

        Assert.Equal("Call Bob", block.Content);
        Assert.Equal(Today.AddDays(1), block.Due);
        Assert.Equal("Tomorrow", block.DueLabel);
        Assert.Contains(app.Window.GetVisualDescendants().OfType<Button>(),
            b => b.Classes.Contains("dueChip") && b.DataContext == block && b.IsEffectivelyVisible);

        await app.PressAsync(Key.Z, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => !block.HasDue);
        Assert.Equal("Call Bob @tomorrow ", block.Content);
    }

    [AvaloniaFact]
    public async Task CtrlT_ShowsTasks_CheckingOneSavesIt_ClickingOpensItsPage()
    {
        await using var app = await AppUnderTest.StartAsync();
        var page = (await app.Db.Pages.CreateAsync("Work", null))!;
        var late = await app.Db.Blocks.CreateAsync(page.Id, BlockType.Todo, "late report");
        await app.Db.Blocks.SetDueAsync(late.Id, Today.AddDays(-1));
        await app.Db.Blocks.CreateAsync(page.Id, BlockType.Todo, "someday");
        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);

        await app.PressAsync(Key.T, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Main.ShowsTasks && app.Main.Tasks.Groups.Count == 2);

        Assert.Equal(["Overdue", "No date"], app.Main.Tasks.Groups.Select(g => g.Title));
        var task = app.Main.Tasks.Groups[0].Tasks[0];
        Assert.Equal("late report", task.Text);
        Assert.True(task.IsOverdue);
        Assert.Contains(app.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "late report" && t.IsEffectivelyVisible);

        task.IsDone = true; // the checkbox
        await app.WaitUntilAsync(() => app.Db.Blocks.GetByPageAsync(page.Id).Result.Single(b => b.Id == late.Id).Props.Checked == true);

        await task.OpenCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => !app.Main.ShowsTasks && app.Main.Editor?.Page.Id == page.Id);
    }

    [AvaloniaFact]
    public async Task JournalDay_ListsTheTasksDueThatDay()
    {
        await using var app = await AppUnderTest.StartAsync();
        var page = (await app.Db.Pages.CreateAsync("Errands", null))!;
        var todo = await app.Db.Blocks.CreateAsync(page.Id, BlockType.Todo, "pay rent");
        await app.Db.Blocks.SetDueAsync(todo.Id, Today);

        await app.PressAsync(Key.D, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Main.Editor is { HasDueThisDay: true });

        Assert.Equal(["pay rent"], app.Editor.DueThisDay.Select(t => t.Text));
    }
}
