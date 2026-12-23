using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NetNote.Core.Enums;

namespace NetNote.UiTests;

/// <summary>Typing in the page editor: the keys that change the list of blocks.</summary>
public class EditorTests
{
    [AvaloniaFact]
    public async Task Typing_IsSavedToTheDatabase()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        await app.FirstBlockAsync();

        await app.TypeAsync("Hello");

        Assert.Equal(["Hello"], await app.SavedContentsAsync());
    }

    [AvaloniaFact]
    public async Task Enter_SplitsTheBlockAtTheCaret()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();
        await app.TypeAsync("HelloWorld");

        await app.FocusAsync(block, caret: 5);
        await app.PressAsync(Key.Enter);
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 2);

        Assert.Equal(["Hello", "World"], app.ShownContents);
        Assert.Equal(["Hello", "World"], await app.SavedContentsAsync());
        Assert.Same(app.Editor.Blocks[1], app.FocusedTextBox.DataContext); // the caret moved into the new block
    }

    [AvaloniaFact]
    public async Task Backspace_AtStart_MergesWithTheBlockAbove()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();
        await app.TypeAsync("AB");
        await app.FocusAsync(block, caret: 1);
        await app.PressAsync(Key.Enter);
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 2);

        await app.FocusAsync(app.Editor.Blocks[1], caret: 0);
        await app.PressAsync(Key.Back);
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 1);

        Assert.Equal(["AB"], await app.SavedContentsAsync());
    }

    [AvaloniaFact]
    public async Task MarkdownShortcut_ThenUndo_GivesBackTheMarker()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();

        await app.TypeAsync("# ");
        await app.WaitUntilAsync(() => block.Type == BlockType.Heading);
        Assert.Equal("", block.Content);

        await app.PressAsync(Key.Z, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => block.Type == BlockType.Paragraph);
        Assert.Equal("# ", block.Content);
    }

    [AvaloniaFact]
    public async Task Tab_NestsUnderTheBlockAbove_AndShiftTabUndoesIt()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var first = await app.FirstBlockAsync();
        await app.TypeAsync("parent");
        await app.PressAsync(Key.Enter);
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 2);
        await app.TypeAsync("child");
        var child = app.Editor.Blocks[1];

        await app.PressAsync(Key.Tab);
        await app.WaitUntilAsync(() => child.Depth == 1);
        Assert.Equal(first.Id, child.ParentId);

        await app.PressAsync(Key.Tab, RawInputModifiers.Shift);
        await app.WaitUntilAsync(() => child.Depth == 0);
        Assert.Null(child.ParentId);
    }
}
