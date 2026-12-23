using System.Diagnostics;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NetNote.Core.Enums;
using NetNote.Core.Import;
using NetNote.Core.Models;
using Avalonia.VisualTree;

namespace NetNote.UiTests;

/// <summary>Where the time of typing goes, by page length (NETNOTE_PERF=1 only).</summary>
public class PerfBreakdownTests
{
    [AvaloniaTheory]
    [InlineData(30, 15)]
    [InlineData(3000, 15)]
    [InlineData(3000, 1500)]
    public async Task KeyCost(int blocks, int at)
    {
        if (Environment.GetEnvironmentVariable("NETNOTE_PERF") != "1")
            return;

        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var lines = Enumerable.Range(0, blocks).Select(i => new ParsedBlock(BlockType.Paragraph, $"Block {i} text", BlockProps.Empty, 0));
        await app.Db.Blocks.InsertParsedAsync(editor.Page.Id, null, lines.ToList());
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        await app.FocusAsync(editor.Blocks[at]);
        await app.SettleAsync();

        for (var i = 0; i < 20; i++) // warm-up (JIT)
        {
            app.Window.KeyTextInput("w");
            Dispatcher.UIThread.RunJobs();
        }

        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 100; i++)
        {
            app.Window.KeyTextInput("k");
            Dispatcher.UIThread.RunJobs();
        }

        TestContext.Current.SendDiagnosticMessage(
            $"PERF key on a {blocks}-block page, block {at}: {watch.Elapsed.TotalMilliseconds / 100:F2} ms");
    }

    [AvaloniaFact]
    public async Task OpenCost()
    {
        if (Environment.GetEnvironmentVariable("NETNOTE_PERF") != "1")
            return;

        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var lines = Enumerable.Range(0, 3000).Select(i => new ParsedBlock(BlockType.Paragraph, $"Block {i} text", BlockProps.Empty, 0));
        await app.Db.Blocks.InsertParsedAsync(editor.Page.Id, null, lines.ToList());

        for (var round = 0; round < 2; round++) // the first round includes JIT
        {
            var watch = Stopwatch.StartNew();
            var saved = await app.Db.Blocks.GetByPageAsync(editor.Page.Id);
            var db = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            var viewModels = saved.Select(b => new NetNote.ViewModels.BlockViewModel(app.Db.Blocks, editor, b)).ToList();
            var create = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            editor.Blocks.ResetTo(viewModels);
            Dispatcher.UIThread.RunJobs();
            var layout = watch.Elapsed.TotalMilliseconds;
            var rows = app.Window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>()
                .Count(t => t.Classes.Contains("rendered") && t.IsEffectivelyVisible);

            TestContext.Current.SendDiagnosticMessage(
                $"PERF open round {round}: db {db:F1} ms, view models {create:F1} ms, rows+layout {layout:F1} ms ({rows} rows, {layout / Math.Max(rows, 1):F2} ms/row)");
            editor.Blocks.ResetTo([]);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
