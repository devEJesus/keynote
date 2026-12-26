using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using NetNote.Core.Abstractions;
using NetNote.Core.Models;

namespace NetNote.Data.Repositories;

public sealed class ProjectRepository(ISqliteConnectionFactory connectionFactory) : IProjectRepository
{
    private const string Entity = "project";

    private const string SelectColumns = """
        r.page_id AS PageId, r.status AS Status, r.deadline AS Deadline, r.budget_minutes AS BudgetMinutes,
        r.device_id AS DeviceId, r.created_at AS CreatedAt, r.updated_at AS UpdatedAt, r.deleted_at AS DeletedAt
        """;

    public async Task<Project?> GetAsync(Guid pageId, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        var row = await connection.QuerySingleOrDefaultAsync<ProjectRow>(
            $"SELECT {SelectColumns}, '' AS Title, NULL AS Icon FROM projects r WHERE r.page_id = @PageId",
            new { PageId = pageId, ct }).ConfigureAwait(false);
        return row?.ToProject();
    }

    public async Task<IReadOnlyList<(Project Project, string Title, string? Icon)>> GetAllAsync(CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);

        // No parameters object: see PageRepository.GetDeletedAsync
        var rows = await connection.QueryAsync<ProjectRow>(
            $"""
            SELECT {SelectColumns}, p.title AS Title, p.icon AS Icon
            FROM projects r JOIN pages p ON p.id = r.page_id
            WHERE r.deleted_at IS NULL AND p.deleted_at IS NULL
            """).ConfigureAwait(false);

        return rows.Select(r => (r.ToProject(), r.Title, r.Icon)).ToList();
    }

    public async Task SaveAsync(Project project, CancellationToken ct = default)
    {
        await using var connection = await connectionFactory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        var existing = (await connection.QuerySingleOrDefaultAsync<ProjectRow>(
            $"SELECT {SelectColumns}, '' AS Title, NULL AS Icon FROM projects r WHERE r.page_id = @PageId",
            new { project.PageId, ct }, transaction).ConfigureAwait(false))?.ToProject();

        var row = ProjectRow.From(project);
        var changes = new List<(string Field, object? Value)>();
        if (existing is null || existing.Status != project.Status) changes.Add(("status", row.Status));
        if (existing is null || existing.Deadline != project.Deadline) changes.Add(("deadline", row.Deadline));
        if (existing is null || existing.Budget != project.Budget) changes.Add(("budget_minutes", row.BudgetMinutes));
        if (existing is null) changes.Add(("created_at", project.CreatedAt));
        if (existing is null || existing.DeletedAt != project.DeletedAt) changes.Add(("deleted_at", project.DeletedAt));
        if (changes.Count == 0)
            return;

        await connection.ExecuteAsync(
            """
            INSERT INTO projects (page_id, status, deadline, budget_minutes, created_at, updated_at, deleted_at, device_id)
            VALUES (@PageId, @Status, @Deadline, @BudgetMinutes, @CreatedAt, @UpdatedAt, @DeletedAt, @DeviceId)
            ON CONFLICT (page_id) DO UPDATE SET
                status = excluded.status, deadline = excluded.deadline, budget_minutes = excluded.budget_minutes,
                updated_at = excluded.updated_at, deleted_at = excluded.deleted_at, device_id = excluded.device_id
            """,
            new
            {
                row.PageId, row.Status, row.Deadline, row.BudgetMinutes, row.CreatedAt, row.UpdatedAt, row.DeletedAt,
                row.DeviceId, ct
            },
            transaction).ConfigureAwait(false);

        await ChangeLog.WriteAsync(connection, transaction, Entity, project.PageId, changes, project.UpdatedAt, project.DeviceId, ct)
            .ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    // Internal, not private: Dapper.AOT generates code that needs to see it.
    // Stored as plain values: status by name, the deadline as yyyy-MM-dd, the budget in minutes.
    internal sealed class ProjectRow
    {
        public Guid PageId { get; init; }
        public string Status { get; init; } = "";
        public string? Deadline { get; init; }
        public long? BudgetMinutes { get; init; }
        public string DeviceId { get; init; } = "";
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }
        public DateTimeOffset? DeletedAt { get; init; }
        public string Title { get; init; } = "";
        public string? Icon { get; init; }

        public Project ToProject() => new(
            PageId,
            Enum.TryParse<ProjectStatus>(Status, out var status) ? status : ProjectStatus.Active,
            Deadline is { } d && DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date : null,
            BudgetMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
            DeviceId, CreatedAt, UpdatedAt, DeletedAt);

        public static ProjectRow From(Project project) => new()
        {
            PageId = project.PageId,
            Status = project.Status.ToString(),
            Deadline = project.Deadline?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            BudgetMinutes = project.Budget is { } budget ? (long)budget.TotalMinutes : null,
            DeviceId = project.DeviceId,
            CreatedAt = project.CreatedAt,
            UpdatedAt = project.UpdatedAt,
            DeletedAt = project.DeletedAt
        };
    }
}
