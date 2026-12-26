using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Abstractions;
using NetNote.Data.Files;
using NetNote.Data.Migrations;
using NetNote.Data.Repositories;

namespace NetNote.Data;

public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddNetNoteData(this IServiceCollection services, string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        services.AddSingleton<MigrationRunner>();
        services.AddSingleton<ISqliteConnectionFactory>(new SqliteConnectionFactory(databasePath));

        // Repositories hold no state (they open a connection per call),
        // so a singleton is fine.
        services.AddSingleton<IPageRepository, PageRepository>();
        services.AddSingleton<IBlockRepository, BlockRepository>();
        services.AddSingleton<ISearchRepository, SearchRepository>();
        services.AddSingleton<IHistoryRepository, HistoryRepository>();
        services.AddSingleton<ITimeRepository, TimeRepository>();
        services.AddSingleton<IProjectRepository, ProjectRepository>();

        // Files (images, ...) live in a "files" folder next to the database, backups in "backups"
        var dataDirectory = Path.GetDirectoryName(Path.GetFullPath(databasePath))!;
        services.AddSingleton<IFileStore>(new LocalFileStore(Path.Combine(dataDirectory, "files")));
        services.AddSingleton<IBackupStore>(provider => new SqliteBackupStore(
            provider.GetRequiredService<ISqliteConnectionFactory>(), Path.Combine(dataDirectory, "backups")));

        return services;
    }
}