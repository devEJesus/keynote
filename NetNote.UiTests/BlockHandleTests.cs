using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>The "+" and the grip beside a block, and the icons of the "/" menu.</summary>
public class BlockHandleTests
{
    private static async Task<(AppUnderTest App, PageEditorViewModel Editor)> OpenAsync(params (BlockType Type, string Text)[] blocks)
    {
        var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        foreach (var (type, text) in blocks)
            await app.Db.Blocks.CreateAsync(editor.Page.Id, type, text);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        return (app, editor);
    }

    [AvaloniaFact]
    public async Task Plus_AddsABlockBelow_WithTheSlashMenuOpen_AndUndoRemovesIt()
    {
        var (app, editor) = await OpenAsync((BlockType.Paragraph, "one"), (BlockType.Paragraph, "two"));
        await using var _ = app;

        await editor.Blocks[0].AddBelowCommand.ExecuteAsync(null);
        await app.SettleAsync();

        Assert.Equal(["one", "/", "two"], editor.Blocks.Select(b => b.Content));
        Assert.True(editor.Blocks[1].IsSlashMenuOpen);
        Assert.True(editor.Blocks[1].SlashItems.Count > 5); // every type is offered

        // Choosing a type from that menu: the "/" goes and the block becomes it
        var heading = editor.Blocks[1].SlashItems.Single(i => i.Label == "Heading 2");
        heading.ApplyCommand.Execute(null);
        await app.WaitUntilAsync(() => editor.Blocks[1].Type == BlockType.Heading);
        Assert.Equal("", editor.Blocks[1].Content);

        await editor.UndoCommand.ExecuteAsync(null); // the type
        await editor.UndoCommand.ExecuteAsync(null); // the "/" typed
        await editor.UndoCommand.ExecuteAsync(null); // the new block
        Assert.Equal(["one", "two"], editor.Blocks.Select(b => b.Content));
    }

    [AvaloniaFact]
    public async Task Duplicate_PutsACopyBelow_WithItsNestedBlocks_AsOneUndoStep()
    {
        var (app, editor) = await OpenAsync((BlockType.BulletedList, "parent"), (BlockType.Paragraph, "after"));
        await using var _ = app;
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Todo, "child", editor.Blocks[0].Id);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        Assert.Equal(["parent", "child", "after"], editor.Blocks.Select(b => b.Content));

        await editor.Blocks[0].DuplicateCommand.ExecuteAsync(null);
        await app.SettleAsync();

        Assert.Equal(["parent", "child", "parent", "child", "after"], editor.Blocks.Select(b => b.Content));
        Assert.Equal([0, 1, 0, 1, 0], editor.Blocks.Select(b => b.Depth)); // the copy is nested the same way
        Assert.Equal(BlockType.Todo, editor.Blocks[3].Type);
        Assert.Equal(5, (await app.Db.Blocks.GetByPageAsync(editor.Page.Id)).Count);

        await editor.UndoCommand.ExecuteAsync(null);
        Assert.Equal(["parent", "child", "after"], editor.Blocks.Select(b => b.Content));
        Assert.Equal(3, (await app.Db.Blocks.GetByPageAsync(editor.Page.Id)).Count);

        await editor.RedoCommand.ExecuteAsync(null);
        Assert.Equal(["parent", "child", "parent", "child", "after"], editor.Blocks.Select(b => b.Content));
    }

    [AvaloniaFact]
    public async Task TurnInto_ChangesTheType_KeepsTheText_AndMarksTheCurrentOne()
    {
        var (app, editor) = await OpenAsync((BlockType.Paragraph, "hello"));
        await using var _ = app;
        var block = editor.Blocks[0];

        Assert.DoesNotContain(block.TurnIntoItems, i => i.Label is "Divider" or "Image" or "Table"); // no text to keep
        Assert.Equal("Text", block.TurnIntoItems.Single(i => i.IsCurrent).Label);

        block.TurnIntoItems.Single(i => i.Label == "Heading 2").ChooseCommand.Execute(null);
        await app.WaitUntilAsync(() => block.Type == BlockType.Heading);

        Assert.Equal(("hello", 2), (block.Content, block.HeadingLevel));
        Assert.Equal("Heading 2", block.TurnIntoItems.Single(i => i.IsCurrent).Label);
        Assert.Equal(BlockType.Heading, (await app.Db.Blocks.GetByPageAsync(editor.Page.Id)).Single().Type);

        await editor.UndoCommand.ExecuteAsync(null);
        Assert.Equal((BlockType.Paragraph, "hello"), (block.Type, block.Content));
    }

    [AvaloniaFact]
    public async Task MoveUpAndDown_SwapWithTheNeighbour_AndDeleteRemoves()
    {
        var (app, editor) = await OpenAsync((BlockType.Paragraph, "a"), (BlockType.Paragraph, "b"), (BlockType.Paragraph, "c"));
        await using var _ = app;

        editor.Blocks[2].MoveUpCommand.Execute(null);
        await app.WaitUntilAsync(() => editor.Blocks.Select(b => b.Content).SequenceEqual(["a", "c", "b"]));

        editor.Blocks[0].MoveDownCommand.Execute(null);
        await app.WaitUntilAsync(() => editor.Blocks.Select(b => b.Content).SequenceEqual(["c", "a", "b"]));

        editor.Blocks[1].RemoveCommand.Execute(null);
        await app.WaitUntilAsync(() => editor.Blocks.Count == 2);
        Assert.Equal(["c", "b"], editor.Blocks.Select(b => b.Content));
    }

    [AvaloniaFact]
    public async Task EveryBlockRow_HasAPlusAndAGrip_WithAMenu()
    {
        var (app, editor) = await OpenAsync((BlockType.Paragraph, "a"), (BlockType.Heading, "b"));
        await using var _ = app;

        var all = app.Window.GetVisualDescendants().OfType<Button>().ToList();
        var pluses = all.Where(b => b.Classes.Contains("plusHandle")).ToList();
        var grips = all.Where(b => b.Classes.Contains("dragHandle")).ToList();

        Assert.Equal(2, pluses.Count);
        Assert.Equal(2, grips.Count);
        Assert.All(grips, g => Assert.IsType<MenuFlyout>(g.Flyout));
        var menu = (MenuFlyout)grips[0].Flyout!;
        Assert.Equal(["Turn into", "Duplicate", "Move up", "Move down", "Delete"],
            menu.Items.OfType<MenuItem>().Select(i => i.Header as string));
        Assert.Equal(editor.Blocks[0], pluses[0].DataContext);
    }

    [Fact]
    public void EverySlashCommand_HasAGlyph_ThatDiffersFromTheOthers()
    {
        Assert.All(SlashCommand.All, c => Assert.False(string.IsNullOrWhiteSpace(c.Glyph), c.Label));
        Assert.Equal(SlashCommand.All.Count, SlashCommand.All.Select(c => c.Glyph).Distinct().Count());
    }
}
