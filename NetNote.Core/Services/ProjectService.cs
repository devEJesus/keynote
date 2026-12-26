using NetNote.Core.Abstractions;
using NetNote.Core.Models;

namespace NetNote.Core.Services;

/// <summary>
/// Projects: pages marked as one, with a status, a deadline and a time budget. A project's progress is
/// the to-dos of the page and its subpages; its time is the time logged on them.
/// </summary>
public sealed class ProjectService(
    IProjectRepository projects, IBlockRepository blocks, ITimeRepository time, IClock clock, IDeviceInfo device)
{
    /// <summary>The page's project, or null if it isn't one.</summary>
    public async Task<Project?> GetAsync(Guid pageId, CancellationToken ct = default) =>
        await projects.GetAsync(pageId, ct) is { IsDeleted: false } project ? project : null;

    /// <summary>Makes a page a project (Active), or brings back the one it was, with its settings.</summary>
    public async Task<Project> MarkAsync(Guid pageId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var project = await projects.GetAsync(pageId, ct) switch
        {
            null => new Project(pageId, ProjectStatus.Active, null, null, device.Id, now, now, null),
            { IsDeleted: false } existing => existing,
            { } removed => removed with { DeletedAt = null, UpdatedAt = now, DeviceId = device.Id }
        };
        await projects.SaveAsync(project, ct);
        return project;
    }

    /// <summary>The page stops being a project (the page itself is untouched).</summary>
    public Task UnmarkAsync(Project project, CancellationToken ct = default) =>
        SaveAsync(project with { DeletedAt = clock.UtcNow }, ct);

    public Task<Project> SetStatusAsync(Project project, ProjectStatus status, CancellationToken ct = default) =>
        SaveAsync(project with { Status = status }, ct);

    public Task<Project> SetDeadlineAsync(Project project, DateOnly? deadline, CancellationToken ct = default) =>
        SaveAsync(project with { Deadline = deadline }, ct);

    /// <summary>The hours planned for the project; null or zero = no budget.</summary>
    public Task<Project> SetBudgetAsync(Project project, TimeSpan? budget, CancellationToken ct = default) =>
        SaveAsync(project with { Budget = budget > TimeSpan.Zero ? budget : null }, ct);

    private async Task<Project> SaveAsync(Project project, CancellationToken ct)
    {
        var saved = project with { UpdatedAt = clock.UtcNow, DeviceId = device.Id };
        await projects.SaveAsync(saved, ct);
        return saved;
    }

    /// <summary>Every project with where it stands, by status (Active first) then deadline.</summary>
    public async Task<IReadOnlyList<ProjectSummary>> GetSummariesAsync(DateOnly today, CancellationToken ct = default)
    {
        var all = await projects.GetAllAsync(ct);
        var summaries = new List<ProjectSummary>(all.Count);
        foreach (var (project, title, icon) in all)
            summaries.Add(await SummarizeAsync(project, title, icon, today, ct));

        return summaries
            .OrderBy(s => StatusOrder(s.Project.Status))
            .ThenBy(s => s.Project.Deadline ?? DateOnly.MaxValue)
            .ThenBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Where one project stands (for the strip under its page title).</summary>
    public async Task<ProjectSummary> SummarizeAsync(
        Project project, string title, string? icon, DateOnly today, CancellationToken ct = default)
    {
        var tasks = await blocks.GetTasksInTreeAsync(project.PageId, ct);
        var entries = await time.GetForPageTreeAsync(project.PageId, ct);
        return Summarize(project, title, icon, tasks, entries, today, clock.UtcNow);
    }

    /// <summary>The numbers of a project from its to-dos and time entries. "This week" starts on Monday.</summary>
    public static ProjectSummary Summarize(
        Project project, string title, string? icon, IReadOnlyList<TaskItem> tasks, IReadOnlyList<TimeEntry> entries,
        DateOnly today, DateTimeOffset now)
    {
        var done = tasks.Count(t => t.IsDone);
        var overdue = tasks.Count(t => !t.IsDone && t.Due < today);

        // The open to-do due soonest (overdue first); without dates, none is "next"
        var next = tasks.Where(t => !t.IsDone && t.Due is not null).OrderBy(t => t.Due).FirstOrDefault();

        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var weekStart = new DateTimeOffset(monday.ToDateTime(TimeOnly.MinValue), now.ToLocalTime().Offset);
        var total = TimeSpan.Zero;
        var week = TimeSpan.Zero;
        foreach (var entry in entries)
        {
            total += entry.Duration(now);
            var end = entry.EndedAt ?? now;
            var start = entry.StartedAt < weekStart ? weekStart : entry.StartedAt;
            if (end > start)
                week += end - start;
        }

        return new ProjectSummary(project, title, icon, done, tasks.Count, overdue, total, week, next);
    }

    public static int StatusOrder(ProjectStatus status) => status switch
    {
        ProjectStatus.Active => 0,
        ProjectStatus.Planned => 1,
        ProjectStatus.OnHold => 2,
        _ => 3
    };

    public static string Describe(ProjectStatus status) => status switch
    {
        ProjectStatus.Planned => "Planned",
        ProjectStatus.Active => "Active",
        ProjectStatus.OnHold => "On hold",
        _ => "Done"
    };
}
