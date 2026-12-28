using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Abstractions;
using NetNote.Core.Services;
using NetNote.Data;
using NetNote.Data.Migrations;
using NetNote.Dialogs;
using NetNote.Imaging;
using NetNote.Services;
using NetNote.Settings;
using NetNote.ViewModels;
using NetNote.Views;

namespace NetNote;

public partial class App : Application
{
    public IServiceProvider Services { get; private set; } = default!;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Where the notes live: "NetNote" in the user's local app data, or the folder named by NETNOTE_DATA
        // (to try the app on a copy of the notes, or to keep them somewhere else)
        var appFolder = AppFolder.Path;
        var dbPath = Path.Combine(appFolder, "netnote.db");

        var services = new ServiceCollection();

        services.AddNetNoteData(dbPath);                       // factory, type handlers, repositories
        services.AddSingleton<IClock, SystemClock>();          // your implementations (in the app)
        services.AddSingleton<IDeviceInfo, LocalDeviceInfo>();
        services.AddSingleton<PageService>();
        services.AddSingleton<BlockService>();
        services.AddSingleton<SearchService>();
        services.AddSingleton<ExportService>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<TemplateService>();
        services.AddSingleton<ImportService>();
        services.AddSingleton<HistoryService>();
        services.AddSingleton<FileCleanupService>();
        services.AddSingleton<TimeService>();
        services.AddSingleton<TaskService>();
        services.AddSingleton<ProjectService>();
        services.AddSingleton<QuickCaptureService>();
        services.AddSingleton<IImageCompressor, SkiaImageCompressor>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<ISettingsStore>(_ => new JsonSettingsStore(Path.Combine(appFolder, "settings.json")));
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddTransient<SettingsViewModel>();
        services.AddSingleton<IIdleSource>(OperatingSystem.IsWindows() ? new WindowsIdleSource() : new NoIdleSource());
        services.AddSingleton<IGlobalHotkey>(OperatingSystem.IsWindows() ? new WindowsGlobalHotkey() : new NoGlobalHotkey());
        services.AddSingleton<QuickCaptureCoordinator>();
        services.AddSingleton<IQuickCapture>(sp => sp.GetRequiredService<QuickCaptureCoordinator>());
        services.AddSingleton<TimeTrackerViewModel>();
        services.AddSingleton<NetNote.Updates.IUpdateService, NetNote.Updates.VelopackUpdateService>();
        services.AddSingleton<UpdatesViewModel>();
        services.AddTransient<SidebarViewModel>();
        services.AddTransient<MainViewModel>();

        Services = services.BuildServiceProvider();

        // Bring the database schema up to date before any screen reads from it.
        // Task.Run avoids blocking the UI thread's sync context (no deadlock risk).
        var migrations = Services.GetRequiredService<MigrationRunner>();
        Task.Run(() => migrations.RunAsync()).GetAwaiter().GetResult();

        // The saved theme, before the window opens (so it doesn't flash in the other theme)
        Services.GetRequiredService<IThemeService>().Apply(Services.GetRequiredService<ISettingsStore>().Current);

        // Errors from commands (e.g. a failed database call) end up here instead of crashing the app
        Dispatcher.UIThread.UnhandledException += OnUnhandledException;

        // Today's backup, if there isn't one yet; in the background, so startup doesn't wait for it
        _ = BackUpIfDueAsync(Services.GetRequiredService<BackupService>());

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // keep the template's DisableAvaloniaDataAnnotationValidation() call here if it has one
            var settings = Services.GetRequiredService<ISettingsStore>();
            var mainViewModel = Services.GetRequiredService<MainViewModel>();
            var mainWindow = new MainWindow { DataContext = mainViewModel };
            WindowLayout.Restore(mainWindow, settings.Current); // size, position, sidebar width
            mainWindow.Closing += (_, e) => OnMainWindowClosing(mainWindow, mainViewModel, e);
            desktop.MainWindow = mainWindow;

            // Quick note: Ctrl+Alt+Space anywhere (needs the window's handle, so once it is open)
            var quickCapture = Services.GetRequiredService<QuickCaptureCoordinator>();
            quickCapture.Captured += page => _ = mainViewModel.ShowCapturedNoteAsync(page);
            mainWindow.Opened += (_, _) => quickCapture.Attach(mainWindow, settings.Current.QuickCapture);

            // Load the page tree and reopen the last page; the window shows immediately and fills in when ready
            mainViewModel.StartWith = settings.Current.StartWith;
            mainViewModel.StartCommand.Execute(settings.Current.LastPageId);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private bool _pendingEditsSaved;

    // Closing waits for pending edits to be saved: cancel the first close, save, then close for real.
    // async void: it's an event handler; errors still reach the dispatcher's error handler.
    private async void OnMainWindowClosing(MainWindow window, MainViewModel mainViewModel, WindowClosingEventArgs e)
    {
        if (_pendingEditsSaved)
            return;

        e.Cancel = true;
        try
        {
            await mainViewModel.Settings.FlushAsync(); // a settings change still waiting to be saved

            // Read the window's layout now, while it's still open
            var settings = Services.GetRequiredService<ISettingsStore>();
            var updated = WindowLayout.Capture(window, settings.Current) with
            {
                LastPageId = mainViewModel.CurrentPageId,
                // A timer still running is compared with this at the next start
                LastSeenAt = mainViewModel.Timer.IsRunning ? DateTimeOffset.UtcNow : settings.Current.LastSeenAt
            };

            await mainViewModel.FlushAsync();
            await settings.SaveAsync(updated);
            mainViewModel.Updates.OnAppClosing(); // a downloaded update installs once the app has closed
        }
        finally
        {
            _pendingEditsSaved = true; // close even if saving failed, rather than trapping the user
            window.Close();
        }
    }

    private async Task BackUpIfDueAsync(BackupService backup)
    {
        try
        {
            var settings = Services.GetRequiredService<ISettingsStore>().Current;
            if (settings.Backups != BackupFrequency.Off)
            {
                var everyDays = settings.Backups == BackupFrequency.Weekly ? 7 : 1;
                await Task.Run(() => backup.BackUpIfDueAsync(everyDays, settings.BackupsToKeep));
            }

            // Then remove image files that nothing refers to: not the database, its history, or any backup
            await Task.Run(() => Services.GetRequiredService<FileCleanupService>().DeleteUnusedAsync());
        }
        catch (Exception e)
        {
            // Not fatal (the notes are fine), but the user should know their backups aren't happening
            Trace.WriteLine(e);
            await Dispatcher.UIThread.InvokeAsync(() => Services.GetRequiredService<IDialogService>()
                .ShowErrorAsync("Backup failed", $"Today's automatic backup could not be made: {e.Message}"));
        }
    }

    private void OnUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Safe to keep running: ViewModels only change their state after a service call succeeds,
        // so a failed call leaves the UI as it was.
        e.Handled = true;
        Trace.WriteLine(e.Exception);

        _ = Services.GetRequiredService<IDialogService>()
            .ShowErrorAsync("Something went wrong", e.Exception.Message);
    }
}