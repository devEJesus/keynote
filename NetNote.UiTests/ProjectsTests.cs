using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.Core.Models;

namespace NetNote.UiTests;

public class ProjectsTests
{
    [AvaloniaFact]
    public async Task MakeItAProject_ShowsTheStrip_TickingAToDo_UpdatesItsProgress()
    {
        await using var app = await AppUnderTest.StartAsync();
        var page = (await app.Db.Pages.CreateAsync("Website", null))!;
        await app.Db.Blocks.CreateAsync(page.Id, BlockType.Todo, "write copy");
        await app.Db.Blocks.CreateAsync(page.Id, BlockType.Todo, "buy domain");
        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);
        await app.Main.Sidebar.RevealAsync(page.Id);
        await app.WaitUntilAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false, Blocks.Count: 2 });
        Assert.False(app.Editor.IsProject);
        Assert.Equal("Make it a project", app.Editor.ProjectMenuText);

        await app.Editor.ToggleProjectCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => app.Editor.Project?.Row is not null);
        await app.SettleAsync();

        Assert.Equal("Active", app.Editor.Project!.Status);
        Assert.Equal("0 of 2 to-dos", app.Editor.Project.Row!.ProgressText);
        Assert.Contains(app.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "0 of 2 to-dos" && t.IsEffectivelyVisible);

        // Ticking a to-do in the page updates the strip
        app.Editor.Blocks[0].IsChecked = true;
        await app.Editor.Blocks[0].SaveCheckedCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => app.Editor.Project?.Row?.ProgressText == "1 of 2 to-dos");

        // Undo puts the tick back; the strip follows
        await app.Editor.UndoCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => app.Editor.Project?.Row?.ProgressText == "0 of 2 to-dos");

        // A to-do typed in the page counts once it's a to-do
        await app.Editor.AddBlockCommand.ExecuteAsync(null);
        await app.SettleAsync();
        await app.TypeAsync("[] ship it");
        await app.WaitUntilAsync(() => app.Editor.Project?.Row?.ProgressText == "0 of 3 to-dos");

        // Status and budget are saved
        await app.Editor.Project.SetStatusCommand.ExecuteAsync(ProjectStatus.OnHold);
        app.Editor.Project.BudgetInput = "10h";
        await app.Editor.Project.SaveBudgetCommand.ExecuteAsync(null);
        var saved = (await app.Db.Projects.GetAsync(page.Id))!;
        Assert.Equal((ProjectStatus.OnHold, TimeSpan.FromHours(10)), (saved.Status, saved.Budget));
        await app.WaitUntilAsync(() => app.Editor.Project?.Row?.TimeText == "0m of 10h");

        // And removed again
        await app.Editor.ToggleProjectCommand.ExecuteAsync(null);
        Assert.False(app.Editor.IsProject);
        Assert.Null(await app.Db.Projects.GetAsync(page.Id));
    }

    [AvaloniaFact]
    public async Task CtrlP_ListsTheProjectsByStatus_ClickingOneOpensItsPage()
    {
        await using var app = await AppUnderTest.StartAsync();
        var website = (await app.Db.Pages.CreateAsync("Website", null))!;
        var garden = (await app.Db.Pages.CreateAsync("Garden", null))!;
        await app.Db.Projects.MarkAsync(website.Id);
        await app.Db.Projects.SetStatusAsync((await app.Db.Projects.MarkAsync(garden.Id)), ProjectStatus.Planned);
        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);

        await app.PressAsync(Key.P, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Main.ShowsProjects && app.Main.Projects.Groups.Count == 2);
        await app.SettleAsync();

        Assert.Equal(["Active", "Planned"], app.Main.Projects.Groups.Select(g => g.Title));
        Assert.Contains(app.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Garden" && t.IsEffectivelyVisible);

        await app.Main.Projects.Groups[1].Projects[0].OpenCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => !app.Main.ShowsProjects && app.Main.Editor?.Page.Id == garden.Id);
        await app.WaitUntilAsync(() => app.Editor.Project?.Status == "Planned");
    }
}
