using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Abstractions;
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

        return services;
    }
}