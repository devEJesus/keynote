using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Enums;

namespace NetNote.UiTests;

public class StickyHeaderTests
{
    [AvaloniaFact]
    public async Task TheHeaderRow_StaysAtTheTop_WhileALongTableScrolls_AndNeverLeavesTheTable()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var table = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        var rows = new List<string[]> { new[] { "Name", "Qty", "Notes" } };
        rows.AddRange(Enumerable.Range(1, 60).Select(i => new[] { $"item {i}", $"{i}", "some note" }));
        await app.Db.Blocks.UpdateTableAsync(table.Id, rows.ToArray());
        await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Paragraph, "after the table");
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        var scroll = app.Window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Content is StackPanel);
        var header = app.Window.GetVisualDescendants().OfType<DockPanel>().First(d => d.Classes.Contains("tableRow") && d.Classes.Contains("header"));
        var container = (Control)header.GetVisualParent()!;
        var frame = header.FindAncestorOfType<Border>(); // the table's frame (Border.table)
        while (frame is not null && !frame.Classes.Contains("table"))
            frame = frame.FindAncestorOfType<Border>();
        Assert.NotNull(frame);

        double HeaderTop() => container.TranslatePoint(new Point(0, 0), scroll)!.Value.Y;
        double HeaderBottom() => HeaderTop() + container.Bounds.Height;
        double FrameBottom() => frame!.TranslatePoint(new Point(0, frame.Bounds.Height), scroll)!.Value.Y;

        // At the top of the page: nothing moves
        Assert.Null(container.RenderTransform);

        // Scrolled into the table: the header is at the top of the page's viewport
        var tableTopInContent = frame!.TranslatePoint(new Point(0, 0), scroll)!.Value.Y + scroll.Offset.Y;
        scroll.Offset = new Vector(0, tableTopInContent + 600);
        await app.SettleAsync();
        Assert.True(Math.Abs(HeaderTop()) < 1.5, $"header top {HeaderTop()}");
        Assert.True(container.ZIndex > 0);
        Assert.NotNull(((Avalonia.Controls.Presenters.ContentPresenter)container).Background); // opaque over the rows

        // Scrolled to the end: still inside the table, never over the paragraph after it
        scroll.Offset = new Vector(0, scroll.Extent.Height);
        await app.SettleAsync();
        Assert.True(HeaderBottom() <= FrameBottom() + 1, $"header bottom {HeaderBottom()} vs table bottom {FrameBottom()}");

        // Back at the top: as before
        scroll.Offset = new Vector(0, 0);
        await app.SettleAsync();
        Assert.Null(container.RenderTransform);
        Assert.Equal(0, container.ZIndex);
    }
}
