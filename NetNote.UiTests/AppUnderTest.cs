using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Abstractions;
using NetNote.Core.Services;
using NetNote.Dialogs;
using NetNote.Settings;
using NetNote.Tests;
using NetNote.ViewModels;
using NetNote.Views;

namespace NetNote.UiTests;

/// <summary>
/// The real main window and ViewModels over a temp database, plus helpers to type and wait.
/// Only the parts that need a desktop (dialogs, clipboard, settings file, theme) are fakes.
/// </summary>
public sealed class AppUnderTest : IAsyncDisposable
{
    public TestDatabase Db { get; }
    public MainWindow Window { get; }
    public MainViewModel Main { get; }
    public FakeDialogs Dialogs { get; } = new();
    public FakeClipboard Clipboard { get; } = new();

    /// <summary>How long the person has been away from the computer, as the timer sees it.</summary>
    public FakeIdle Idle { get; } = new();
    public FakeHotkey Hotkey { get; } = new();

    private readonly ServiceProvider _viewModels;

    /// <summary>The app's services and ViewModels in this test (fakes included).</summary>
    public IServiceProvider Services => _viewModels;

    // The app's own theme (colours, tones), applied once for all tests like the app does at startup
    private static readonly NetNote.Settings.ThemeService Theme = new();

    private AppUnderTest(TestDatabase db)
    {
        Db = db;
        Theme.Apply(new NetNote.Settings.AppSettings());

        // The app's ViewModels, wired like App.axaml.cs does, but over the test database's services
        var services = new ServiceCollection();
        foreach (var type in new[]
                 {
                     typeof(PageService), typeof(BlockService), typeof(SearchService), typeof(ExportService),
                     typeof(BackupService), typeof(TemplateService), typeof(ImportService), typeof(HistoryService),
                     typeof(TimeService), typeof(TaskService), typeof(ProjectService), typeof(QuickCaptureService), typeof(IClock)
                 })
            services.AddSingleton(type, db.Services.GetRequiredService(type));
        services.AddSingleton<IDialogService>(Dialogs);
        services.AddSingleton<IClipboardService>(Clipboard);
        services.AddSingleton<ISettingsStore, FakeSettings>();
        services.AddSingleton<IThemeService, FakeTheme>();
        services.AddTransient<SettingsViewModel>();
        services.AddSingleton<IIdleSource>(Idle);
        services.AddSingleton<IGlobalHotkey>(Hotkey);
        services.AddSingleton<QuickCaptureCoordinator>();
        services.AddSingleton<IQuickCapture>(sp => sp.GetRequiredService<QuickCaptureCoordinator>());
        services.AddSingleton<TimeTrackerViewModel>();
        services.AddSingleton<NetNote.Updates.IUpdateService, FakeUpdates>();
        services.AddSingleton<UpdatesViewModel>();
        services.AddTransient<SidebarViewModel>();
        services.AddTransient<MainViewModel>();
        _viewModels = services.BuildServiceProvider();

        Main = _viewModels.GetRequiredService<MainViewModel>();
        Window = new MainWindow { DataContext = Main, Width = 1000, Height = 700 };
        Window.Show();
    }

    public static async Task<AppUnderTest> StartAsync()
    {
        var app = new AppUnderTest(await TestDatabase.CreateAsync());
        await app.Main.StartCommand.ExecuteAsync(null);
        await app.SettleAsync();
        return app;
    }

    public PageEditorViewModel Editor => Main.Editor ?? throw new InvalidOperationException("No page is open.");

    /// <summary>Creates a page with the "+" command and waits until its editor is ready.</summary>
    public async Task<PageEditorViewModel> NewPageAsync()
    {
        await Main.Sidebar.CreatePageCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => Main.Editor is { LoadCommand.IsRunning: false });
        return Editor;
    }

    /// <summary>Adds the first block of an empty page and puts the cursor in it.</summary>
    public async Task<BlockViewModel> FirstBlockAsync()
    {
        await Editor.AddBlockCommand.ExecuteAsync(null);
        await SettleAsync();
        return Editor.Blocks[0];
    }

    // ---------- Input ----------

    /// <summary>Types text into whatever has the keyboard focus, like the keyboard would.</summary>
    public async Task TypeAsync(string text)
    {
        foreach (var c in text)
        {
            Window.KeyTextInput(c.ToString());
            await SettleAsync();
        }
    }

    public async Task PressAsync(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        await SettleAsync();
    }

    /// <summary>
    /// Puts the cursor in a table cell as a click or an arrow key does, and returns its text box: a cell shows text until then.
    /// </summary>
    public async Task<TextBox> EditCellAsync(NetNote.ViewModels.TableCellViewModel cell, int? caret = null)
    {
        cell.BeginEdit(caret);
        await WaitUntilAsync(() => Window.FocusManager?.GetFocusedElement() is TextBox { DataContext: NetNote.ViewModels.TableCellViewModel c } && ReferenceEquals(c, cell));
        await SettleAsync();
        return (TextBox)Window.FocusManager!.GetFocusedElement()!;
    }

    /// <summary>The control that is a table cell (its border): there for every cell that is created, edited or not.</summary>
    public Border CellBorder(NetNote.ViewModels.TableCellViewModel cell) =>
        Window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("cell") && ReferenceEquals(b.DataContext, cell));

    /// <summary>The TextBox that has the keyboard focus (fails if something else has it).</summary>
    public TextBox FocusedTextBox =>
        Window.FocusManager?.GetFocusedElement() as TextBox ?? throw new InvalidOperationException("No TextBox has the focus.");

    /// <summary>Puts the caret in a block's text at a position and waits for the focus to get there.</summary>
    public async Task FocusAsync(BlockViewModel block, int caret = int.MaxValue)
    {
        block.RequestFocus(caret);
        await WaitUntilAsync(() => Window.FocusManager?.GetFocusedElement() is TextBox { DataContext: var dc } && dc == block);
    }

    // ---------- Waiting ----------

    /// <summary>
    /// Lets queued UI work and background saves finish: commands run database calls on other threads
    /// and continue on the UI thread, so a test must give them time before checking results.
    /// </summary>
    public async Task SettleAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(15);
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <param name="describe">What the state actually is, for the failure message.</param>
    public async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000, Func<string>? describe = null)
    {
        var waited = 0;
        while (!condition())
        {
            if (waited > timeoutMs)
                throw new TimeoutException($"The UI didn't reach the expected state in time. {describe?.Invoke()}");
            await SettleAsync();
            waited += 100;
        }
    }

    /// <summary>
    /// Like <see cref="WaitUntilAsync"/> but checks as often as possible, without fixed pauses,
    /// so timings measure the app and not the test's waiting.
    /// </summary>
    public async Task WaitFastAsync(Func<bool> condition, int timeoutMs = 60000, Func<string>? describe = null)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
                return;
            if (watch.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"The UI didn't reach the expected state in time. {describe?.Invoke()}");
            await Task.Yield(); // lets finished background work post back to the UI thread
        }
    }

    /// <summary>A key press with no waiting afterwards (for timings).</summary>
    public void PressNow(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Window.KeyRelease(key, modifiers, PhysicalKey.None, null);
    }

    /// <summary>Saves pending edits, then reads the page's blocks from the database.</summary>
    public async Task<string[]> SavedContentsAsync()
    {
        await Editor.FlushAsync();
        return (await Db.Blocks.GetByPageAsync(Editor.Page.Id)).Select(b => b.Content).ToArray();
    }

    public string[] ShownContents => Editor.Blocks.Select(b => b.Content).ToArray();

    public T? Find<T>(Func<T, bool>? match = null) where T : Visual =>
        Window.GetVisualDescendants().OfType<T>().FirstOrDefault(match ?? (_ => true));

    public async ValueTask DisposeAsync()
    {
        // Let the open page finish loading (it reads the database) before the database goes
        if (Main.Editor?.LoadCommand.ExecutionTask is { IsCompleted: false } loading)
        {
            try { await loading; }
            catch (Exception) { /* the test's own result matters, not this */ }
        }

        // Edits still waiting for their autosave (it comes due half a second after typing) are saved now. Left alone, on a slow machine
        // the save ran after the database was deleted and failed some other test in its cleanup ("unable to open database file")
        try { await Main.FlushAsync(); }
        catch (Exception) { /* the test's own result matters, not this */ }

        Window.Close();
        await _viewModels.DisposeAsync();
        await Db.DisposeAsync();
    }
}
