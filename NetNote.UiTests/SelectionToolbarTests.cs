using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Formatting;
using NetNote.ViewModels;

namespace NetNote.UiTests;

public class SelectionToolbarTests
{
    private static async Task<(AppUnderTest App, BlockViewModel Block, TextBox Box)> TypedAsync(string text)
    {
        var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();
        await app.TypeAsync(text);
        await app.SettleAsync();
        var box = app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("block") && t.IsFocused);
        return (app, block, box);
    }

    private static async Task SelectAsync(AppUnderTest app, TextBox box, int start, int end)
    {
        box.SelectionStart = start;
        box.SelectionEnd = end;
        await app.SettleAsync();
    }

    [AvaloniaFact]
    public async Task SelectingText_ShowsTheToolbar_BoldWrapsIt()
    {
        var (app, block, box) = await TypedAsync("make this bold");
        await using var _ = app;

        await SelectAsync(app, box, 5, 9); // "this"
        Assert.True(block.IsSelectionToolbarOpen);
        Assert.Contains(app.Window.GetVisualDescendants().OfType<Popup>(), p => p.IsOpen && p.Child is Border { Classes: var c } && c.Contains("selectionToolbar"));

        block.FormatSelectionCommand.Execute(BlockKey.Bold);
        Assert.Equal("make **this** bold", block.Content);

        await app.SettleAsync();
        box = app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("block") && t.IsFocused);
        Assert.Equal((7, 11), (box.SelectionStart, box.SelectionEnd)); // the bold text stays selected
        await SelectAsync(app, box, 0, 0); // nothing selected: the toolbar goes
        Assert.False(block.IsSelectionToolbarOpen);
    }

    [AvaloniaFact]
    public async Task LinkToUrl_WrapsTheSelection()
    {
        var (app, block, box) = await TypedAsync("see the docs here");
        await using var _ = app;

        await SelectAsync(app, box, 8, 12); // "docs"
        block.StartLinkToUrlCommand.Execute(null);
        await app.SettleAsync();
        Assert.True(block.ShowsLinkUrl);

        block.ToolbarUrl = "example.com/docs";
        block.ApplyToolbarUrlCommand.Execute(null);
        Assert.Equal("see the [docs](https://example.com/docs) here", block.Content);
        Assert.False(block.IsSelectionToolbarOpen);
    }

    [AvaloniaFact]
    public async Task LinkToPage_SearchesAndLinksTheSelection()
    {
        var (app, block, box) = await TypedAsync("read the plan");
        await using var _ = app;
        var plan = (await app.Db.Pages.CreateAsync("Launch plan", null))!;

        await SelectAsync(app, box, 9, 13); // "plan"
        block.StartLinkToPageCommand.Execute(null);
        block.ToolbarPageQuery = "launch";
        await app.WaitUntilAsync(() => block.ToolbarPages.Count == 1);

        block.ChooseFirstToolbarPageCommand.Execute(null);
        Assert.Equal($"read the [plan]({PageLinks.UrlFor(plan.Id)})", block.Content);
    }
}
