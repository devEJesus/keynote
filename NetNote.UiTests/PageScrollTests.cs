using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Enums;

namespace NetNote.UiTests;

public class PageScrollTests
{
    [AvaloniaFact]
    public async Task APage_OpensAtItsTop_NotWhereTheLastOneWasScrolledTo()
    {
        await using var app = await AppUnderTest.StartAsync();
        app.Window.Height = 500;
        var first = (await app.Db.Pages.CreateAsync("Long", null))!;
        var second = (await app.Db.Pages.CreateAsync("Other long", null))!;
        foreach (var page in new[] { first, second })
            for (var i = 0; i < 60; i++)
                await app.Db.Blocks.CreateAsync(page.Id, BlockType.Paragraph);
        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);

        ScrollViewer Scroller() => app.Window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");

        await app.Main.Sidebar.RevealAsync(first.Id);
        await app.SettleAsync();
        for (var i = 0; i < 6; i++)
        {
            app.Window.MouseWheel(new Point(700, 250), new Vector(0, -3));
            await app.SettleAsync();
        }

        Assert.True(Scroller().Offset.Y > 100, "the first page should have scrolled");

        await app.Main.Sidebar.RevealAsync(second.Id);
        await app.SettleAsync();

        Assert.Equal(0, Scroller().Offset.Y);
    }
}
