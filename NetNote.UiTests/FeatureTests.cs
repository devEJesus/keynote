using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>The newer editor features, driven through the keyboard like a user would.</summary>
public class FeatureTests
{
    // A page with one paragraph per line of text, the caret at the end of the last one
    private static async Task<AppUnderTest> PageWithAsync(params string[] lines)
    {
        var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        await app.FirstBlockAsync();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                await app.PressAsync(Key.Enter);
                var count = i + 1;
                await app.WaitUntilAsync(() => app.Editor.Blocks.Count == count);
            }

            await app.TypeAsync(lines[i]);
        }

        return app;
    }

    [AvaloniaFact]
    public async Task Toggle_Collapse_HidesNestedBlocks_EnterAddsAfterThem()
    {
        await using var app = await PageWithAsync("Details", "hidden");
        var toggle = app.Editor.Blocks[0];
        var child = app.Editor.Blocks[1];
        await app.PressAsync(Key.Tab);
        await app.WaitUntilAsync(() => child.Depth == 1);
        await app.FocusAsync(toggle);
        await app.TypeAsync("");
        toggle.ApplySlashCommandCommand.Execute(SlashCommand.All.Single(c => c.Type == BlockType.Toggle));
        await app.WaitUntilAsync(() => toggle.IsToggle);

        await toggle.ToggleCollapsedCommand.ExecuteAsync(null);
        Assert.True(child.IsHidden);

        await app.FocusAsync(toggle);
        await app.PressAsync(Key.Enter);
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 3);

        // The new block comes after the hidden one, at the toggle's level, and is visible
        Assert.Same(child, app.Editor.Blocks[1]);
        Assert.Equal(0, app.Editor.Blocks[2].Depth);
        Assert.False(app.Editor.Blocks[2].IsHidden);
    }

    [AvaloniaFact]
    public async Task BlockSelection_ShiftDown_Delete_ThenUndo()
    {
        await using var app = await PageWithAsync("one", "two", "three");
        await app.FocusAsync(app.Editor.Blocks[0]);

        await app.PressAsync(Key.Down, RawInputModifiers.Shift);
        Assert.True(app.Editor.HasSelection);
        Assert.Equal([true, true, false], app.Editor.Blocks.Select(b => b.IsSelected));

        await app.PressAsync(Key.Delete);
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 1);
        Assert.Equal(["three"], await app.SavedContentsAsync());

        await app.FocusAsync(app.Editor.Blocks[0]);
        await app.PressAsync(Key.Z, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 3);
        Assert.Equal(["one", "two", "three"], app.ShownContents);
    }

    [AvaloniaFact]
    public async Task BlockSelection_CopyThenPaste_DuplicatesTheBlocks()
    {
        await using var app = await PageWithAsync("- item", "plain");
        await app.FocusAsync(app.Editor.Blocks[0]);
        await app.PressAsync(Key.Escape);
        await app.PressAsync(Key.Down, RawInputModifiers.Shift);

        await app.PressAsync(Key.C, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Clipboard.Text is not null);
        Assert.Equal("- item\n- plain\n", app.Clipboard.Text); // copied right after typing: nothing missing

        await app.FocusAsync(app.Editor.Blocks[1]);
        await app.PressAsync(Key.V, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 4);
        Assert.All(app.Editor.Blocks, b => Assert.Equal(BlockType.BulletedList, b.Type)); // Enter continued the list
        Assert.Equal(["item", "plain", "item", "plain"], app.ShownContents);
    }

    [AvaloniaFact]
    public async Task Paste_PlainText_GoesInAtTheCaret()
    {
        await using var app = await PageWithAsync("ac");
        app.Clipboard.Text = "b";

        await app.FocusAsync(app.Editor.Blocks[0], caret: 1);
        await app.PressAsync(Key.V, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Editor.Blocks[0].Content == "abc");

        Assert.Single(app.Editor.Blocks);
    }

    [AvaloniaFact]
    public async Task Find_HighlightsMatches_AndEscSelectsIt()
    {
        await using var app = await PageWithAsync("apple", "banana", "apple pie");

        await app.PressAsync(Key.F, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Editor.Find.IsOpen);
        await app.TypeAsync("apple");
        await app.WaitUntilAsync(() => app.Editor.Find.Status == "1 of 2");
        Assert.True(app.Editor.Blocks[0].IsFindMatch);

        await app.PressAsync(Key.Enter);
        Assert.Equal("2 of 2", app.Editor.Find.Status);
        Assert.True(app.Editor.Blocks[2].IsFindMatch);

        await app.PressAsync(Key.Escape);
        Assert.False(app.Editor.Find.IsOpen);
        await app.WaitUntilAsync(() => app.FocusedTextBox.DataContext == app.Editor.Blocks[2]);
        Assert.Equal("apple", app.FocusedTextBox.SelectedText);
    }

    [AvaloniaFact]
    public async Task Bold_WrapsTheSelection()
    {
        await using var app = await PageWithAsync("make this bold");
        await app.FocusAsync(app.Editor.Blocks[0]);
        for (var i = 0; i < 4; i++)
            await app.PressAsync(Key.Left, RawInputModifiers.Shift); // select "bold", like a user would
        Assert.Equal("bold", app.FocusedTextBox.SelectedText);

        await app.PressAsync(Key.B, RawInputModifiers.Control);

        await app.WaitUntilAsync(() => app.Editor.Blocks[0].Content == "make this **bold**",
            describe: () => $"content: '{app.Editor.Blocks[0].Content}'");
        Assert.True(app.Editor.Blocks[0].ShowsFormatted);
    }

    [AvaloniaFact]
    public async Task LinkPicker_InsertsALinkToThePage()
    {
        await using var app = await AppUnderTest.StartAsync();
        var target = (await app.Db.Pages.CreateAsync("Target page", null))!;
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();

        await app.TypeAsync("see [[targ");
        await app.WaitUntilAsync(() => block.IsLinkMenuOpen);
        Assert.Equal(["Target page", "Create \"targ\""], block.LinkItems.Select(i => i.Title));

        await app.PressAsync(Key.Enter);
        await app.WaitUntilAsync(() => !block.IsLinkMenuOpen);
        Assert.Equal($"see {PageLinks.Markdown("Target page", target.Id)}", block.Content);
    }

    [AvaloniaFact]
    public async Task AltDown_MovesTheBlock_AndUndoMovesItBack()
    {
        await using var app = await PageWithAsync("A", "B");
        await app.FocusAsync(app.Editor.Blocks[0]);

        await app.PressAsync(Key.Down, RawInputModifiers.Alt);
        await app.WaitUntilAsync(() => app.ShownContents.SequenceEqual(["B", "A"]));
        Assert.Equal(["B", "A"], await app.SavedContentsAsync());

        await app.PressAsync(Key.Z, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.ShownContents.SequenceEqual(["A", "B"]));
        Assert.Equal(["A", "B"], await app.SavedContentsAsync());
    }

    [AvaloniaFact]
    public async Task Title_Enter_GoesToTheFirstBlock()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        await app.WaitUntilAsync(() => app.FocusedTextBox.Classes.Contains("title"));

        await app.TypeAsync("My page");
        await app.PressAsync(Key.Enter);
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 1);

        Assert.Same(app.Editor.Blocks[0], app.FocusedTextBox.DataContext);
        Assert.Equal("My page", (await app.Db.Pages.GetByIdAsync(app.Editor.Page.Id)).Title);
    }

    [AvaloniaFact]
    public async Task NoErrorDialogs_DuringNormalUse()
    {
        await using var app = await PageWithAsync("# Heading", "- list", "[] todo", "> quote", "text");
        await app.PressAsync(Key.Z, RawInputModifiers.Control);
        await app.PressAsync(Key.Y, RawInputModifiers.Control);

        Assert.Empty(app.Dialogs.Errors);
    }
}
