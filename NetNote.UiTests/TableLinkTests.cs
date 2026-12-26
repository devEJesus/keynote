using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>Page links in table cells: added with "[[", shown as links, opened with a click.</summary>
public class TableLinkTests
{
    [AvaloniaFact]
    public async Task DoubleBracket_InACell_LinksAPage_ShownAsALink_ClickOpensIt()
    {
        await using var app = await AppUnderTest.StartAsync();
        var target = (await app.Db.Pages.CreateAsync("Website refresh", null))!;
        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null); // the sidebar knows the page, as in the app
        var editor = await app.NewPageAsync();
        var block = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        await app.Db.Blocks.UpdateTableAsync(block.Id, [["Project", "Hours"], ["", "12"]]);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        var cell = editor.Blocks[0].TableRows[1].Cells[0];

        TextBox Box() => app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("cell") && t.DataContext == cell);
        Box().Focus();
        await app.TypeAsync("[[web");
        await app.WaitUntilAsync(() => cell.IsLinkMenuOpen && cell.LinkItems.Count > 0);
        Assert.Equal("Website refresh", cell.LinkItems[0].Title);

        await app.PressAsync(Key.Enter);
        await app.WaitUntilAsync(() => !cell.IsLinkMenuOpen);
        Assert.Equal(PageLinks.Markdown("Website refresh", target.Id), cell.Text);
        Assert.True(cell.IsFormatted);

        // Leave the cell: the link shows as its title; clicking it opens the page
        app.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Classes.Contains("title")).Focus();
        await app.SettleAsync();
        var shown = app.Window.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Classes.Contains("cellFormatted") && t.DataContext == cell);
        Assert.True(shown.IsEffectivelyVisible);
        var rect = shown.TextLayout.HitTestTextPosition(2);
        var point = shown.TranslatePoint(new Point(rect.X + shown.Padding.Left + 1, rect.Center.Y + shown.Padding.Top), app.Window)!.Value;
        app.Window.MouseDown(point, MouseButton.Left);
        app.Window.MouseUp(point, MouseButton.Left);
        await app.WaitUntilAsync(() => app.Main.Editor?.Page.Id == target.Id);
    }
}
