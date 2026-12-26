using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;

namespace NetNote.UiTests;

public class LinkPreviewTests
{
    [AvaloniaFact]
    public async Task HoveringAPageLink_ShowsAPreview_ClickingItOpensThePage()
    {
        await using var app = await AppUnderTest.StartAsync();
        var target = (await app.Db.Pages.CreateAsync("Launch plan", null))!;
        await app.Db.Blocks.CreateAsync(target.Id, BlockType.Paragraph, "Ship in **January**.");
        await app.Db.Blocks.CreateAsync(target.Id, BlockType.Paragraph, "Then rest.");
        var page = (await app.Db.Pages.CreateAsync("Notes", null))!;
        await app.Db.Blocks.CreateAsync(page.Id, BlockType.Paragraph, $"See {PageLinks.Markdown("Launch plan", target.Id)} soon");
        await app.Main.Sidebar.LoadCommand.ExecuteAsync(null);
        await app.Main.Sidebar.RevealAsync(page.Id);
        await app.WaitUntilAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false, Blocks.Count: 1 });
        await app.SettleAsync();

        // The shown text is "See Launch plan soon": the link is at 4..15
        var shown = app.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("rendered") && t.IsEffectivelyVisible);
        var rect = shown.TextLayout.HitTestTextPosition(8);
        var onLink = shown.TranslatePoint(new Point(rect.X + shown.Padding.Left + 1, rect.Center.Y + shown.Padding.Top), app.Window)!.Value;

        app.Window.MouseMove(onLink);
        await app.WaitUntilAsync(() => ToolTip.GetTip(shown) is Control);
        var card = (Control)ToolTip.GetTip(shown)!;
        var texts = card.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Launch plan", texts);
        Assert.Contains("Ship in January.\nThen rest.", texts);

        app.Window.MouseDown(onLink, MouseButton.Left);
        app.Window.MouseUp(onLink, MouseButton.Left);
        await app.WaitUntilAsync(() => app.Main.Editor?.Page.Id == target.Id);
    }
}
