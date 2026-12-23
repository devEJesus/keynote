using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NetNote.Core.Enums;

namespace NetNote.UiTests;

/// <summary>Sidebar, search, menus and navigation between pages.</summary>
public class NavigationTests
{
    [AvaloniaFact]
    public async Task FastTyping_RightAfterEnter_LandsInTheNewBlock()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        await app.FirstBlockAsync();
        await app.TypeAsync("first");

        // No waiting between Enter and the next keys, like a fast typist
        app.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        app.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        foreach (var c in "second")
            app.Window.KeyTextInput(c.ToString());
        await app.WaitUntilAsync(() => app.Editor.Blocks.Count == 2);
        await app.SettleAsync();

        Assert.Equal(["first", "second"], app.ShownContents);
        Assert.Equal(["first", "second"], await app.SavedContentsAsync());
    }

    [AvaloniaFact]
    public async Task SlashMenu_EscClosesIt_AndTypingContinues()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        var block = await app.FirstBlockAsync();

        await app.TypeAsync("/head");
        Assert.True(block.IsSlashMenuOpen);
        await app.PressAsync(Key.Escape);

        Assert.False(block.IsSlashMenuOpen);
        Assert.False(app.Editor.HasSelection); // Esc closed the menu; it didn't also select the block
        await app.TypeAsync("x");
        Assert.Equal("/headx", block.Content);
    }

    [AvaloniaFact]
    public async Task Search_FindsAPage_AndEnterOpensIt()
    {
        await using var app = await AppUnderTest.StartAsync();
        var target = (await app.Db.Pages.CreateAsync("Quarterly plan", null))!;
        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);
        await app.NewPageAsync();

        await app.PressAsync(Key.K, RawInputModifiers.Control);
        Assert.True(app.Main.Search.IsOpen);
        await app.TypeAsync("quarter");
        await app.WaitUntilAsync(() => app.Main.Search.Results.Count == 1);
        await app.PressAsync(Key.Enter);

        await app.WaitUntilAsync(() => app.Main.Editor?.Page.Id == target.Id);
        Assert.False(app.Main.Search.IsOpen);
    }

    [AvaloniaFact]
    public async Task Search_EscCloses()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.PressAsync(Key.K, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.FocusedTextBox.PlaceholderText == "Search pages and text...");

        await app.PressAsync(Key.Escape);

        Assert.False(app.Main.Search.IsOpen);
    }

    [AvaloniaFact]
    public async Task BackAndForward_BetweenPages()
    {
        await using var app = await AppUnderTest.StartAsync();
        var first = (await app.NewPageAsync()).Page.Id;
        var second = (await app.NewPageAsync()).Page.Id;

        await app.PressAsync(Key.Left, RawInputModifiers.Alt);
        await app.WaitUntilAsync(() => app.Main.Editor?.Page.Id == first);

        await app.PressAsync(Key.Right, RawInputModifiers.Alt);
        await app.WaitUntilAsync(() => app.Main.Editor?.Page.Id == second);
    }

    [AvaloniaFact]
    public async Task Favorite_ShowsInTheSidebarList()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();

        await editor.Page.ToggleFavoriteCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => app.Main.Sidebar.Favorites.Count == 1);

        Assert.Equal(editor.Page.Id, app.Main.Sidebar.Favorites[0].Id);
    }

    [AvaloniaFact]
    public async Task CtrlD_OpensTodaysJournalPage()
    {
        await using var app = await AppUnderTest.StartAsync();

        await app.PressAsync(Key.D, RawInputModifiers.Control);
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        await app.WaitUntilAsync(() => app.Main.Editor?.Page.Title == today);

        Assert.Equal("Journal", app.Main.Editor!.Page.Parent?.Title);
    }

    [AvaloniaFact]
    public async Task Template_NewPageGetsTheTemplatesBlocks()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.NewPageAsync();
        await app.FirstBlockAsync();
        await app.TypeAsync("[] check this");
        await app.WaitUntilAsync(() => app.Editor.Blocks[0].Type == BlockType.Todo);

        await app.Main.Sidebar.SaveAsTemplateCommand.ExecuteAsync(null);
        await app.Main.Sidebar.LoadTemplatesCommand.ExecuteAsync(null);
        await app.Main.Sidebar.Templates.Single().ChooseCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false, Blocks.Count: 1 }
                                       && app.Main.Editor.Page.Parent is null);

        Assert.Equal(BlockType.Todo, app.Editor.Blocks[0].Type);
        Assert.Equal("check this", app.Editor.Blocks[0].Content);
    }
}
