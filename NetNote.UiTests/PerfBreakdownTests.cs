using System.Diagnostics;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NetNote.Core.Enums;
using NetNote.Core.Import;
using NetNote.Core.Models;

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
}
