using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Abstractions;
using NetNote.Data.Files;
using NetNote.Data.Migrations;
using NetNote.Data.Repositories;
using NetNote.Data.TypeHandlers;

namespace NetNote.Data;

public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddNetNoteData(this IServiceCollection services, string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        // Teach Dapper how to convert Guid / DateTimeOffset <-> SQLite types.
        // Must run before the first query.
        DapperTypeHandlers.Register();

        services.AddSingleton<MigrationRunner>();
        services.AddSingleton<ISqliteConnectionFactory>(new SqliteConnectionFactory(databasePath));

        // Repositories hold no state (they open a connection per call),
        // so a singleton is fine.
        services.AddSingleton<IPageRepository, PageRepository>();
        services.AddSingleton<IBlockRepository, BlockRepository>();
        services.AddSingleton<ISearchRepository, SearchRepository>();

        // Files (images, ...) live in a "files" folder next to the database
        var filesDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "files");
        services.AddSingleton<IFileStore>(new LocalFileStore(filesDirectory));

        return services;
    }
}