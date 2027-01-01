using System.Diagnostics;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Dapper;
using Microsoft.Data.Sqlite;
using NetNote.Core.Ordering;

namespace NetNote.UiTests;

/// <summary>
/// Timings of what a user feels, on a large database: 2,000 pages and one page with 3,000 blocks.
/// Slow (seeding takes a while), so they only run with the environment variable NETNOTE_PERF=1.
/// </summary>
public class PerfTests
{
    private const int TopLevelPages = 20, SubpagesEach = 100, BigPageBlocks = 3000;

    private static bool Enabled => Environment.GetEnvironmentVariable("NETNOTE_PERF") == "1";

    private readonly Dictionary<string, double> _times = [];

    private void Report(string what, TimeSpan time)
    {
        _times[what] = time.TotalMilliseconds;
        TestContext.Current.SendDiagnosticMessage($"PERF {what,-34} {time.TotalMilliseconds,8:F1} ms");
    }

    // Generous limits (about 3x the measured times, headless and in Release): a change that makes these
    // clearly slower fails the perf run instead of going unnoticed
    private static readonly Dictionary<string, double> Budgets = new()
    {
        [$"open a {BigPageBlocks}-block page"] = 600,
        ["Enter in the middle"] = 150,
        ["Backspace merge in the middle"] = 150,
        ["Tab (nest) in the middle"] = 200,
        ["undo (Ctrl+Z)"] = 150,
        ["switch to a small page"] = 150,
    };

    private static long LiveBytes()
    {
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        return GC.GetTotalMemory(true);
    }

    private static async Task<TimeSpan> TimeAsync(Func<Task> action)
    {
        var watch = Stopwatch.StartNew();
        await action();
        return watch.Elapsed;
    }

    [AvaloniaFact]
    public async Task Measure()
    {
        if (!Enabled)
            return;

        await using var app = await AppUnderTest.StartAsync();
        var bigPageId = await SeedAsync(app);

        Report("startup: load page tree", await TimeAsync(() => app.Main.StartCommand.ExecuteAsync(null)));

        var open = await TimeAsync(async () =>
        {
            await app.Main.Sidebar.RevealAsync(bigPageId);
            await app.WaitFastAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false, Blocks.Count: BigPageBlocks });
        });
        Report($"open a {BigPageBlocks}-block page", open);

        // Leaving a page must give its memory back: what a small page weighs mustn't grow with each visit to the big one
        var baselines = new List<double>();
        for (var round = 0; round < 6; round++)
        {
            await app.Main.Sidebar.RevealAsync(app.Main.Sidebar.RootPages[round].Id);
            await app.WaitFastAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false } e && e.Page.Id != bigPageId);
            await app.SettleAsync();
            baselines.Add(LiveBytes() / 1048576.0);
            await app.Main.Sidebar.RevealAsync(bigPageId);
            await app.WaitFastAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false, Blocks.Count: BigPageBlocks });
            await app.SettleAsync();
        }

        TestContext.Current.SendDiagnosticMessage(
            $"PERF memory (managed, live) on a small page after each visit to the big one: {string.Join(" ", baselines.Select(b => b.ToString("F1")))} MB");
        Assert.True(baselines[^1] - baselines[1] < 2, "memory grows with every page visited");

        var middle = app.Editor.Blocks[BigPageBlocks / 2];
        await app.FocusAsync(middle);

        // One keystroke: from the key to the ViewModel having handled it (save happens later).
        // 20 warm-up keys first, then the average of 100.
        for (var i = 0; i < 20; i++)
        {
            app.Window.KeyTextInput("x");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        var keys = Stopwatch.StartNew();
        for (var i = 0; i < 100; i++)
        {
            app.Window.KeyTextInput("x");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        Report("keystroke (average of 100)", keys.Elapsed / 100);
        TestContext.Current.SendDiagnosticMessage($"PERF   rows rebuilt while typing: {NetNote.Views.Behaviors.BlockKeyboard.RowRebuilds}");
        Assert.Equal(0, NetNote.Views.Behaviors.BlockKeyboard.RowRebuilds); // the page must never jump while typing
        var vm = Stopwatch.StartNew();
        for (var i = 0; i < 100; i++)
            middle.Content += "y";
        Report("  of which the ViewModel's part", vm.Elapsed / 100);

        Report("autosave of one block", await TimeAsync(() => middle.FlushAsync()));

        // Warm-up: the first run of any code path includes compiling it (JIT); the real app is NativeAOT
        app.PressNow(Key.Enter);
        await app.WaitFastAsync(() => app.Editor.Blocks.Count == BigPageBlocks + 1, timeoutMs: 10000,
            describe: () => $"count={app.Editor.Blocks.Count} focus={(app.Window.FocusManager?.GetFocusedElement() as Avalonia.Controls.Control)?.GetType().Name}/{(app.Window.FocusManager?.GetFocusedElement() as Avalonia.Controls.Control)?.DataContext} errors={string.Join(" | ", app.Dialogs.Errors)}");
        await app.SettleAsync();
        app.PressNow(Key.Back);
        await app.WaitFastAsync(() => app.Editor.Blocks.Count == BigPageBlocks);
        await app.SettleAsync();

        Report("Enter in the middle", await TimeAsync(async () =>
        {
            app.PressNow(Key.Enter);
            await app.WaitFastAsync(() => app.Editor.Blocks.Count == BigPageBlocks + 1);
        }));
        await app.SettleAsync();

        await app.FocusAsync(app.Editor.Blocks[BigPageBlocks / 2 + 1], caret: 0);
        Report("Backspace merge in the middle", await TimeAsync(async () =>
        {
            app.PressNow(Key.Back);
            await app.WaitFastAsync(() => app.Editor.Blocks.Count == BigPageBlocks);
        }));

        var nested = app.Editor.Blocks[BigPageBlocks / 2 + 10];
        await app.FocusAsync(nested);
        Report("Tab (nest) in the middle", await TimeAsync(async () =>
        {
            app.PressNow(Key.Tab);
            await app.WaitFastAsync(() => nested.Depth == 1);
        }));

        await app.SettleAsync();
        Report("undo (Ctrl+Z)", await TimeAsync(async () =>
        {
            app.PressNow(Key.Z, RawInputModifiers.Control);
            await app.WaitFastAsync(() => nested.Depth == 0);
        }));

        await app.SettleAsync();
        await app.PressAsync(Key.F, RawInputModifiers.Control);
        Report("find in page (type 4 letters)", await TimeAsync(async () =>
        {
            foreach (var c in "word")
            {
                app.Window.KeyTextInput(c.ToString());
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }
            await app.WaitFastAsync(() => app.Editor.Find.Status.Contains("of"));
        }));
        await app.PressAsync(Key.Escape);

        Report("search (Ctrl+K, 1 query)", await TimeAsync(async () =>
        {
            app.Main.Search.OpenCommand.Execute(null);
            app.Main.Search.Query = "word42";
            await app.WaitFastAsync(() => app.Main.Search.Results.Count > 0);
        }));
        app.Main.Search.CloseCommand.Execute(null);

        Report("switch to a small page", await TimeAsync(async () =>
        {
            await app.Main.Sidebar.RevealAsync(app.Main.Sidebar.RootPages[0].Id);
            await app.WaitFastAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false } e && e.Page.Id != bigPageId);
        }));

        foreach (var (what, limit) in Budgets)
            Assert.True(_times[what] <= limit, $"{what}: {_times[what]:F0} ms, over the {limit} ms budget");
    }

    // A page like one imported from Notion: several tables (a database each), not thousands of lines. Every cell used to be created
    // at once, visible or not: a 70 x 5 table took seconds and froze the window
    [AvaloniaFact]
    public async Task OpenATableHeavyPage()
    {
        if (!Enabled)
            return;

        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var words = new[] { "Open", "Done", "Waiting", "Late" };
        for (var t = 0; t < 4; t++)
        {
            var table = await app.Db.Blocks.CreateAsync(editor.Page.Id, NetNote.Core.Enums.BlockType.Table);
            var rows = new List<string[]> { new[] { "Name", "Qty", "Status", "Due", "Done", "Notes", "Owner", "Ref", "Place", "Extra" } };
            for (var r = 1; r < 60; r++)
                rows.Add([$"Item {r}", $"{r * 3}", words[r % 4], $"2027-0{1 + r % 9}-1{r % 9}", r % 2 == 0 ? "TRUE" : "FALSE", "a short note", $"Person {r % 7}", $"R-{r}", "Lisbon", ""]);
            await app.Db.Blocks.UpdateTableAsync(table.Id, rows.ToArray());
        }
        var other = await app.NewPageAsync(); // somewhere else first, so opening the big page is a real page switch
        await app.SettleAsync();

        var watch = Stopwatch.StartNew();
        await app.Main.Sidebar.RevealAsync(editor.Page.Id);
        var revealed = watch.Elapsed;
        await app.WaitFastAsync(() => app.Main.Editor is { LoadCommand.IsRunning: false } e && e.Page.Id == editor.Page.Id && e.Blocks.Count == 4);
        var loaded = watch.Elapsed;
        await app.SettleAsync();
        var cells = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(app.Window).OfType<Avalonia.Controls.Border>().Count(b => b.Classes.Contains("cell"));
        var visuals = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(app.Window).Count();
        TestContext.Current.SendDiagnosticMessage($"PERF   split: reveal {revealed.TotalMilliseconds:F0} ms, + load {(loaded - revealed).TotalMilliseconds:F0} ms, + settle {(watch.Elapsed - loaded).TotalMilliseconds:F0} ms; {cells} cells, {visuals} visuals");
        Report("open a page with four 60 x 10 tables", watch.Elapsed);
        Assert.NotNull(other);
        Assert.True(watch.Elapsed.TotalMilliseconds <= 2000, $"{watch.Elapsed.TotalMilliseconds:F0} ms, over the 2000 ms budget");
    }

    // Straight SQL in one transaction: seeding through the services would take minutes, and isn't what's measured
    private static async Task<Guid> SeedAsync(AppUnderTest app)
    {
        await using var connection = await app.Db.OpenAsync();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
        const long now = 1_767_225_600_000;

        string? pageKey = null;
        Guid? firstChild = null;
        for (var p = 0; p < TopLevelPages; p++)
        {
            var parent = Guid.CreateVersion7();
            pageKey = SortKey.After(pageKey);
            await InsertPageAsync(parent, null, $"Area {p}", pageKey);

            string? childKey = null;
            for (var c = 0; c < SubpagesEach; c++)
            {
                var child = Guid.CreateVersion7();
                childKey = SortKey.After(childKey);
                await InsertPageAsync(child, parent, $"Note {p}-{c}", childKey);
                firstChild ??= child;
            }
        }

        var big = Guid.CreateVersion7();
        pageKey = SortKey.After(pageKey);
        await InsertPageAsync(big, null, "Big page", pageKey);

        string? blockKey = null;
        var types = new[] { "Paragraph", "Paragraph", "BulletedList", "Todo", "Heading", "Paragraph", "NumberedList", "Quote" };
        for (var b = 0; b < BigPageBlocks; b++)
        {
            blockKey = SortKey.After(blockKey);
            var type = types[b % types.Length];
            var props = type switch { "Todo" => """{"checked":false}""", "Heading" => """{"level":2}""", _ => "{}" };
            await connection.ExecuteAsync(
                """
                INSERT INTO blocks (id, page_id, parent_block_id, type, content, props, sort_key, created_at, updated_at, deleted_at, device_id)
                VALUES (@Id, @PageId, NULL, @Type, @Content, @Props, @SortKey, @Now, @Now, NULL, 'perf')
                """,
                new
                {
                    Id = Guid.CreateVersion7().ToString("D"), PageId = big.ToString("D"), Type = type,
                    Content = $"Block {b}: some **text** with a word{b % 100} and more words to wrap the line a bit",
                    Props = props, SortKey = blockKey, Now = now
                },
                transaction);
        }

        await transaction.CommitAsync();
        return big;

        Task InsertPageAsync(Guid id, Guid? parent, string title, string sortKey) => connection.ExecuteAsync(
            """
            INSERT INTO pages (id, parent_id, title, sort_key, created_at, updated_at, deleted_at, device_id, icon, is_favorite)
            VALUES (@Id, @ParentId, @Title, @SortKey, @Now, @Now, NULL, 'perf', NULL, 0)
            """,
            new { Id = id.ToString("D"), ParentId = parent?.ToString("D"), Title = title, SortKey = sortKey, Now = now },
            transaction);
    }
}
