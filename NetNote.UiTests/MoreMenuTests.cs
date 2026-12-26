using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace NetNote.UiTests;

public class MoreMenuTests
{
    [AvaloniaFact]
    public async Task MoreMenu_OffersMakeItAProject()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        await app.SettleAsync();

        var more = app.Window.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == "More");
        Assert.True(more.IsEffectivelyVisible);
        more.Flyout!.ShowAt(more);
        await app.SettleAsync();

        var items = ((MenuFlyout)more.Flyout).Items.OfType<MenuItem>().ToList();
        var headers = items.Select(i => i.Header as string).ToList();
        Assert.Contains("Make it a project", headers);
        Assert.True(items.First(i => i.Header as string == "Make it a project").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task SidebarMenu_MakesTheOpenPageAProject()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();

        await app.Main.Sidebar.MakeProjectCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => editor.Project?.Row is not null);
        Assert.NotNull(await app.Db.Projects.GetAsync(editor.Page.Id));
    }

    [AvaloniaFact]
    public async Task NewProject_InTheProjectsView_CreatesAndOpensOne()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.Main.ShowProjectsCommand.ExecuteAsync(null);

        await app.Main.Projects.NewProjectCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => app.Main is { ShowsEditor: true, Editor.Project.Row: not null }); // counted
    }
}
