using Dapper;
using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Enums;
using NetNote.Core.Models;
using NetNote.Data.Migrations;

namespace NetNote.Tests;

public class MigrationTests
{
    [Fact]
    public async Task FreshDatabase_IsAtLatestVersion()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var connection = await db.OpenAsync();

        var version = await connection.ExecuteScalarAsync<long>("PRAGMA user_version");

        Assert.Equal(Migrations.All.Length, version);
    }

    [Fact]
    public async Task RunningAgain_ChangesNothing()
    {
        await using var db = await TestDatabase.CreateAsync();

        // Would fail with "table already exists" if a migration ran twice
        await db.Services.GetRequiredService<MigrationRunner>().RunAsync();
    }

    [Fact]
    public async Task UpgradeFromVersion2_AddsPropsWithEmptyDefault()
    {
        // A database as it was before migration 3: blocks without the props column
        await using var db = await TestDatabase.CreateAsync(migrate: false);
        var pageId = Guid.CreateVersion7();
        await using (var connection = await db.OpenAsync())
        {
            await connection.ExecuteAsync(Migrations.All[0]);
            await connection.ExecuteAsync(Migrations.All[1]);
            await connection.ExecuteAsync("PRAGMA user_version = 2");
            await connection.ExecuteAsync(
                """
                INSERT INTO blocks (id, page_id, parent_block_id, type, content, sort_key,
                                    created_at, updated_at, deleted_at, device_id)
                VALUES (@Id, @PageId, NULL, 'Paragraph', 'old block', 'V', 1, 1, NULL, 'old-device')
                """,
                new { Id = Guid.CreateVersion7().ToString("D"), PageId = pageId.ToString("D") });
        }

        await db.Services.GetRequiredService<MigrationRunner>().RunAsync();

        var block = Assert.Single(await db.Blocks.GetByPageAsync(pageId));
        Assert.Equal("old block", block.Content);
        Assert.Equal(BlockType.Paragraph, block.Type);
        Assert.Equal(BlockProps.Empty, block.Props);
    }
}
