using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Abstractions;
using NetNote.Core.Services;
using NetNote.Data;
using NetNote.Data.Migrations;

namespace NetNote.Tests;

/// <summary>
/// A real SQLite database in its own temp folder, with the same DI setup as the app
/// (fakes only for the clock, the device id and image compression). Deleted when disposed.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _directory;

    public ServiceProvider Services { get; }
    public string DatabasePath { get; }

    public PageService Pages => Services.GetRequiredService<PageService>();
    public BlockService Blocks => Services.GetRequiredService<BlockService>();
    public SearchService Search => Services.GetRequiredService<SearchService>();
    public ExportService Export => Services.GetRequiredService<ExportService>();
    public BackupService Backup => Services.GetRequiredService<BackupService>();
    public TemplateService Templates => Services.GetRequiredService<TemplateService>();
    public ImportService Import => Services.GetRequiredService<ImportService>();
    public HistoryService History => Services.GetRequiredService<HistoryService>();
    public FileCleanupService FileCleanup => Services.GetRequiredService<FileCleanupService>();
    public TimeService Time => Services.GetRequiredService<TimeService>();
    public TaskService Tasks => Services.GetRequiredService<TaskService>();
    public ProjectService Projects => Services.GetRequiredService<ProjectService>();
    public IClock Clock => Services.GetRequiredService<IClock>();

    /// <summary>Moves the fake clock on by a span (bigger than the 1 ms every read adds).</summary>
    public void Advance(TimeSpan by) => ((FakeClock)Clock).Advance(by);
    public IPageRepository PageRepository => Services.GetRequiredService<IPageRepository>();

    private TestDatabase()
    {
        _directory = Path.Combine(Path.GetTempPath(), "netnote-tests", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(_directory);
        DatabasePath = Path.Combine(_directory, "test.db");

        var services = new ServiceCollection();
        services.AddNetNoteData(DatabasePath);
        services.AddSingleton<IClock, FakeClock>();
        services.AddSingleton<IDeviceInfo, FakeDevice>();
        services.AddSingleton<IImageCompressor, FakeImageCompressor>();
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
        Services = services.BuildServiceProvider();
    }

    /// <summary>Creates a database; by default with all migrations applied.</summary>
    public static async Task<TestDatabase> CreateAsync(bool migrate = true)
    {
        var database = new TestDatabase();
        if (migrate)
            await database.Services.GetRequiredService<MigrationRunner>().RunAsync();
        return database;
    }

    public Task<SqliteConnection> OpenAsync() =>
        Services.GetRequiredService<ISqliteConnectionFactory>().OpenAsync();

    /// <summary>The folder holding the database (and its files and backups folders).</summary>
    public string Directory => _directory;

    /// <summary>A temp file path inside this database's folder (deleted with it).</summary>
    public string TempFile(string name) => Path.Combine(_directory, name);

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();

        // Pooled connections keep the file open; release them so the folder can be deleted.
        // A query still finishing in the background (a UI test that ends right after a click) can hold it
        // a moment longer: try again briefly.
        for (var attempt = 0; ; attempt++)
        {
            SqliteConnection.ClearAllPools();
            try
            {
                System.IO.Directory.Delete(_directory, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 20)
            {
                await Task.Delay(50);
            }
        }
    }
}

/// <summary>Each read moves 1 ms forward, so every change gets a distinct, predictable timestamp.</summary>
public sealed class FakeClock : IClock
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public DateTimeOffset UtcNow => _now = _now.AddMilliseconds(1);

    /// <summary>Moves the clock on (a pause, a night, a sleeping computer).</summary>
    public void Advance(TimeSpan by) => _now = _now.Add(by);
}

public sealed class FakeDevice : IDeviceInfo
{
    public string Id => "test-device";
}

/// <summary>Returns the file unchanged: compression itself is SkiaSharp's job and lives in the app.</summary>
public sealed class FakeImageCompressor : IImageCompressor
{
    public async Task<CompressedImage> CompressAsync(string sourcePath, CancellationToken ct = default) =>
        new(await File.ReadAllBytesAsync(sourcePath, ct), Path.GetExtension(sourcePath).ToLowerInvariant());
}
