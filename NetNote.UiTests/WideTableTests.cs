using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.Core.Formulas;
using NetNote.Views.Controls;

namespace NetNote.UiTests;

/// <summary>A table keeps its columns readable: it scrolls sideways when they don't fit, and shows no bar when they do.</summary>
public class WideTableTests
{
    private static async Task<AppUnderTest> OpenAsync(string[][] rows, double windowWidth = 1000)
    {
        var app = await AppUnderTest.StartAsync();
        app.Window.Width = windowWidth;
        var editor = await app.NewPageAsync();
        var block = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        await app.Db.Blocks.UpdateTableAsync(block.Id, rows);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        await app.SettleAsync();
        return app;
    }

    private static ScrollViewer TableScroller(AppUnderTest app) =>
        app.Window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "TableScroller");

    [AvaloniaFact]
    public async Task ATableThatFits_HasNoSidewaysScroll()
    {
        // At the width of a real window: the page's column is at its widest, and a single pixel too many would show the bar
        foreach (var windowWidth in new[] { 1240.0, 1000.0, 800.0 })
        {
            await using var app = await OpenAsync([["Name", "Qty", "Note"], ["a", "1", "x"], ["b", "2", "y"]], windowWidth);

            var scroller = TableScroller(app);

            Assert.True(scroller.Viewport.Width > 100);
            Assert.True(scroller.Extent.Width <= scroller.Viewport.Width, $"window {windowWidth}: extent {scroller.Extent.Width} vs viewport {scroller.Viewport.Width}");
        }
    }

    [AvaloniaFact]
    public async Task ATableWithManyLongHeaders_ScrollsSideways_AndKeepsEveryColumnReadable()
    {
        var headers = new[] { "Projeto", "Cliente", "Data", "Estado", "Horas Efetivas", "Horas Previstas", "Orçamento", "Pagamento", "Registo Horas", "Rentabilidade", "Responsável", "Observações" };
        var rows = new[] { headers, headers.Select((h, i) => $"valor {i}").ToArray() };
        await using var app = await OpenAsync(rows);

        var scroller = TableScroller(app);
        var mins = ColumnKinds.MinWidths(rows, ColumnKinds.Detect(rows));

        Assert.True(scroller.Extent.Width > scroller.Viewport.Width + 50,
            $"the table should be wider than the page: extent {scroller.Extent.Width}, viewport {scroller.Viewport.Width}, needs {mins.Sum():F0}");
        var row = app.Window.GetVisualDescendants().OfType<WeightedRowPanel>().First(p => p.ArrangedWidths.Count == headers.Length);
        for (var c = 0; c < headers.Length; c++)
            Assert.True(row.ArrangedWidths[c] >= mins[c] - 1, $"column {c} ('{headers[c]}') is {row.ArrangedWidths[c]:F0} wide, it needs {mins[c]:F0}");
    }
}
