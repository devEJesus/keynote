using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;

namespace NetNote.UiTests;

public class BacklinksTests
{
    [AvaloniaFact]
    public async Task LinkedFrom_IsOneQuietLine_UntilItIsOpened()
    {
        await using var app = await AppUnderTest.StartAsync();
        var target = (await app.Db.Pages.CreateAsync("Target", null))!;
        foreach (var name in new[] { "A", "B", "C" })
        {
            var linking = (await app.Db.Pages.CreateAsync(name, null))!;
            await app.Db.Blocks.CreateAsync(linking.Id, BlockType.Paragraph, PageLinks.Markdown("Target", target.Id));
        }

        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);
        await app.Main.Sidebar.RevealAsync(target.Id);
        await app.WaitUntilAsync(() => app.Main.Editor is { HasBacklinks: true } e && e.Page.Id == target.Id);
        await app.SettleAsync();

        Assert.Equal("Linked from 3 pages", app.Editor.BacklinksLabel);
        Assert.False(app.Editor.IsBacklinksOpen);
        Assert.DoesNotContain(app.Window.GetVisualDescendants().OfType<NetNote.Views.PageEditorView>().Single().GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "B");

        app.Editor.ToggleBacklinksCommand.Execute(null);
        await app.SettleAsync();

        Assert.Equal(["A", "B", "C"], app.Window.GetVisualDescendants().OfType<NetNote.Views.PageEditorView>().Single().GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && t.Text is "A" or "B" or "C").Select(t => t.Text!).OrderBy(t => t));
    }
}
