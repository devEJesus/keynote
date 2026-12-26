using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Enums;

namespace NetNote.UiTests;

/// <summary>
/// What's actually on screen, not just in the ViewModel: menus and the parts only some blocks have
/// (they're created on demand, so a broken template shows nothing while the ViewModel looks right).
/// </summary>
public class RenderedPartsTests
{
    private static IEnumerable<T> OnScreen<T>(AppUnderTest app) where T : Control =>
        app.Window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);

    // A popup's content lives in its own window-like root: look inside the open popups too
    private static IEnumerable<T> InOpenPopups<T>(AppUnderTest app) where T : Control =>
        app.Window.GetVisualDescendants().OfType<Popup>().Where(p => p.IsOpen && p.Child is not null)
            .SelectMany(p => p.Child!.GetSelfAndVisualDescendants().OfType<T>());

    [AvaloniaFact]
    public async Task SlashMenu_ShowsItsItems()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();

        await app.TypeAsync("/");
        Assert.True(block.IsSlashMenuOpen);

        var labels = InOpenPopups<TextBlock>(app).Select(t => t.Text).ToList();
        Assert.Contains("Heading 1", labels);
        Assert.Contains("To-do", labels);
    }

    [AvaloniaFact]
    public async Task LinkPicker_ShowsThePages()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.Db.Pages.CreateAsync("Target page", null);
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();

        await app.TypeAsync("[[targ");
        await app.WaitUntilAsync(() => block.IsLinkMenuOpen);

        Assert.Contains("Target page", InOpenPopups<TextBlock>(app).Select(t => t.Text));
    }

    [AvaloniaFact]
    public async Task BlockTypes_ShowTheirParts()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Todo, "task");
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Toggle, "more");
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Callout, "note");
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Divider);
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Code, "var x = 1;");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        Assert.Single(OnScreen<CheckBox>(app));                                        // the to-do's checkbox
        Assert.Contains(OnScreen<Button>(app), b => b.Classes.Contains("marker") && b.DataContext == editor.Blocks[1]); // toggle arrow
        Assert.Contains(OnScreen<Button>(app), b => b.Classes.Contains("marker") && b.DataContext == editor.Blocks[2]); // callout icon
        Assert.Contains(OnScreen<Border>(app), b => b.Height == 1 && b.DataContext == editor.Blocks[3]);               // divider line
        Assert.Contains(OnScreen<TextBox>(app), t => t.Classes.Contains("cell"));                                      // table cells
        Assert.Contains(OnScreen<Button>(app), b => b.Classes.Contains("language"));                                   // code language menu
    }
}
