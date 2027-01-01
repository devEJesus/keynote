using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.ViewModels;
using NetNote.Views.Behaviors;
using NetNote.Views.Controls;

namespace NetNote.UiTests;

public class ColumnResizeTests
{
    private static async Task<(AppUnderTest App, PageEditorViewModel Editor, BlockViewModel Table)> OpenTableAsync()
    {
        var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var block = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        await app.Db.Blocks.UpdateTableAsync(block.Id, [["Name", "Qty", "Notes"], ["a", "1", "first"], ["b", "2", "second"]]);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        return (app, editor, editor.Blocks[0]);
    }

    // Read from another thread: the UI thread is waiting for it
    private static double[]? SavedWidths(AppUnderTest app, Guid pageId) =>
        Task.Run(() => app.Db.Blocks.GetByPageAsync(pageId)).GetAwaiter().GetResult().Single().Props.Widths;

    private static WeightedRowPanel LettersRow(AppUnderTest app) =>
        app.Window.GetVisualDescendants().OfType<WeightedRowPanel>().First(p => p.Children.FirstOrDefault()?.GetVisualDescendants().OfType<Border>().Any(b => b.Classes.Contains("columnEdge")) == true);

    [Fact]
    public void ResizedWidths_MoveTheEdge_ButNeverBelowAMinimum()
    {
        var row = new WeightedRowPanel();
        for (var i = 0; i < 3; i++)
            row.Children.Add(new Border());
        WeightedRowPanel.SetWeights(row, [1.0, 1.0, 1.0]);
        WeightedRowPanel.SetMinWidths(row, [60.0, 60.0, 60.0]);
        row.Measure(new Size(300, 30));
        row.Arrange(new Rect(0, 0, 300, 30));

        Assert.Equal(new[] { 120.0, 80.0, 100.0 }, ColumnResize.ResizedWidths(row, 0, 20)!.Select(w => Math.Round(w)).ToArray());


        // Up to its neighbour's minimum: 100 + 40 = 140 is the most (the neighbour has 100 - 60 to give)
        var farRight = ColumnResize.ResizedWidths(row, 0, 500)!;
        Assert.Equal(new[] { 140.0, 60.0, 100.0 }, farRight.Select(w => Math.Round(w)).ToArray());

        // And the other way, down to its own minimum
        var farLeft = ColumnResize.ResizedWidths(row, 0, -500)!;
        Assert.Equal(new[] { 60.0, 140.0, 100.0 }, farLeft.Select(w => Math.Round(w)).ToArray());

        Assert.Null(ColumnResize.ResizedWidths(row, 2, 10)); // nothing to the right of the last column
    }

    [AvaloniaFact]
    public async Task DraggingAnEdge_ResizesLive_SavesOnRelease_AndDoubleClickResets()
    {
        var (app, editor, table) = await OpenTableAsync();
        await using var _ = app;

        var row = LettersRow(app);
        var before = row.ArrangedWidths.ToArray();
        var edge = row.Children[0].GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("columnEdge"));
        var start = edge.TranslatePoint(new Point(edge.Bounds.Width / 2, edge.Bounds.Height / 2), app.Window)!.Value;

        app.Window.MouseMove(new Point(start.X - 5, start.Y), RawInputModifiers.None); // enter, so the press lands on the edge
        app.Window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        app.Window.MouseMove(new Point(start.X + 30, start.Y), RawInputModifiers.LeftMouseButton);
        await app.SettleAsync();

        // Live: the first column is wider, the second narrower, and the total is the same
        var during = row.ArrangedWidths.ToArray();
        Assert.True(during[0] > before[0] + 20, $"{during[0]} vs {before[0]}");
        Assert.True(during[1] < before[1] - 20);
        Assert.Equal(before.Sum(), during.Sum(), 1);
        Assert.Null((await app.Db.Blocks.GetByPageAsync(editor.Page.Id)).Single().Props.Widths); // not saved yet

        app.Window.MouseUp(new Point(start.X + 30, start.Y), MouseButton.Left, RawInputModifiers.None);
        await app.WaitUntilAsync(() => SavedWidths(app, editor.Page.Id) is not null);

        var saved = (await app.Db.Blocks.GetByPageAsync(editor.Page.Id)).Single().Props.Widths!;
        Assert.Equal(3, saved.Length);
        Assert.True(saved[0] > saved[1]);
        Assert.Equal(1.0, saved.Sum(), 1);

        // The data rows use the same widths as the letters: the columns still line up
        var firstDataRow = app.Window.GetVisualDescendants().OfType<WeightedRowPanel>().Where(p => p != row).First(p => p.ArrangedWidths.Count == 3);
        Assert.True(Math.Abs(row.ArrangedWidths[0] - firstDataRow.ArrangedWidths[0]) < 1.5, $"{row.ArrangedWidths[0]} vs {firstDataRow.ArrangedWidths[0]}"); // the data rows are 1 px wider

        // Reset: automatic again
        table.ResetColumnWidthsCommand.Execute(null);
        await app.WaitUntilAsync(() => SavedWidths(app, editor.Page.Id) is null);
        await app.SettleAsync();
        Assert.Equal(before.Select(w => Math.Round(w)), row.ArrangedWidths.Select(w => Math.Round(w)));
    }

    [AvaloniaFact]
    public async Task SavedWidths_AreUsedWhenThePageOpens_AndSurviveEditingACell()
    {
        var (app, editor, _) = await OpenTableAsync();
        await using var _ = app;
        await app.Db.Blocks.SetTableWidthsAsync((await app.Db.Blocks.GetByPageAsync(editor.Page.Id)).Single().Id, [1, 1, 8]);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        var row = LettersRow(app);
        Assert.True(row.ArrangedWidths[2] > row.ArrangedWidths[0] * 3, string.Join(", ", row.ArrangedWidths));

        var table = editor.Blocks[0];
        table.TableRows[1].Cells[0].Text = "edited";
        await table.FlushAsync();
        await app.SettleAsync();

        Assert.Equal(new[] { 0.1, 0.1, 0.8 }, (await app.Db.Blocks.GetByPageAsync(editor.Page.Id)).Single().Props.Widths);
    }
}
