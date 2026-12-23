using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;

namespace NetNote.UiTests;

/// <summary>Blocks show light TextBlocks; a click turns one into a TextBox with the caret at the click.</summary>
public class EditOnClickTests
{
    private static TextBlock Shown(AppUnderTest app, NetNote.ViewModels.BlockViewModel block) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Classes.Contains("rendered") && t.DataContext == block && t.IsEffectivelyVisible);

    // Clicks on the shown text, at the position of a character of the shown (formatted) text
    private static async Task ClickAsync(AppUnderTest app, TextBlock shown, int shownIndex, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var bounds = shown.TextLayout.HitTestTextPosition(shownIndex);
        var inBlock = new Point(shown.Padding.Left + bounds.X + 1, shown.Padding.Top + bounds.Y + bounds.Height / 2);
        var inWindow = shown.TranslatePoint(inBlock, app.Window)!.Value;
        app.Window.MouseDown(inWindow, MouseButton.Left, modifiers);
        app.Window.MouseUp(inWindow, MouseButton.Left, modifiers);
        await app.SettleAsync();
    }

    [AvaloniaFact]
    public async Task OnlyTheEditedBlockHasATextBox()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph, "one");
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph, "two");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        Assert.DoesNotContain(app.Window.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "BlockText");

        await app.FocusAsync(editor.Blocks[1]);
        Assert.Single(app.Window.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "BlockText");

        await app.FocusAsync(editor.Blocks[0]); // moving on: the first block's editor goes away
        var boxes = app.Window.GetVisualDescendants().OfType<TextBox>().Where(t => t.Name == "BlockText").ToList();
        Assert.Same(editor.Blocks[0], Assert.Single(boxes).DataContext);
    }

    [AvaloniaFact]
    public async Task Click_PutsTheCaretAtTheClickedCharacter_InTheMarkdown()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph, "a **bold** word");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        var block = editor.Blocks[0];

        // Shown: "a bold word"; the "w" is at 7 there, at 11 in the Markdown (after the two "**")
        await ClickAsync(app, Shown(app, block), 7);
        await app.WaitUntilAsync(() => app.Window.FocusManager?.GetFocusedElement() is TextBox { DataContext: var dc } && dc == block);

        Assert.Equal(11, app.FocusedTextBox.CaretIndex);
    }

    [AvaloniaFact]
    public async Task CtrlClick_OnAPageLink_OpensThePage()
    {
        await using var app = await AppUnderTest.StartAsync();
        var target = (await app.Db.Pages.CreateAsync("Target", null))!;
        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);
        var editor = await app.NewPageAsync();
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph, $"see {PageLinks.Markdown("Target", target.Id)}");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        await ClickAsync(app, Shown(app, editor.Blocks[0]), 6, RawInputModifiers.Control);

        await app.WaitUntilAsync(() => app.Main.Editor?.Page.Id == target.Id);
    }

    [AvaloniaFact]
    public async Task EmptyBlock_KeepsALineOfHeight()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph, "");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        Assert.True(Shown(app, editor.Blocks[0]).Bounds.Height >= 20);
    }
}
