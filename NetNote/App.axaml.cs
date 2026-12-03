using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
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
using NetNote.ViewModels;
using NetNote.Views;

namespace NetNote;

public partial class App : Application
{
    public IServiceProvider Services { get; private set; } = default!;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var dbPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetNote", "netnote.db");

        var services = new ServiceCollection();

        services.AddNetNoteData(dbPath);                       // factory, type handlers, repositories
        services.AddSingleton<IClock, SystemClock>();          // your implementations (in the app)
        services.AddSingleton<IDeviceInfo, LocalDeviceInfo>();
        services.AddSingleton<PageService>();
        services.AddSingleton<BlockService>();
        services.AddSingleton<IImageCompressor, SkiaImageCompressor>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddTransient<SidebarViewModel>();
        services.AddTransient<MainViewModel>();

        Services = services.BuildServiceProvider();

        // Bring the database schema up to date before any screen reads from it.
        // Task.Run avoids blocking the UI thread's sync context (no deadlock risk).
        var migrations = Services.GetRequiredService<MigrationRunner>();
        Task.Run(() => migrations.RunAsync()).GetAwaiter().GetResult();

        // Errors from commands (e.g. a failed database call) end up here instead of crashing the app
        Dispatcher.UIThread.UnhandledException += OnUnhandledException;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // keep the template's DisableAvaloniaDataAnnotationValidation() call here if it has one
            var mainViewModel = Services.GetRequiredService<MainViewModel>();
            desktop.MainWindow = new MainWindow { DataContext = mainViewModel };

            // Start loading the page tree; the window shows immediately and fills in when ready
            mainViewModel.Sidebar.LoadCommand.Execute(null);
        }

        base.OnFrameworkInitializationCompleted();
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