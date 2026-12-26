namespace NetNote.Core.Models;

public enum ProjectStatus { Planned, Active, OnHold, Done }

/// <summary>
/// A page marked as a project: its status, deadline and time budget. The project's work is the page
/// and its subpages: their to-dos and the time logged on them.
/// </summary>
public sealed record Project(
    Guid PageId,
    ProjectStatus Status,
    DateOnly? Deadline,
    TimeSpan? Budget,
    string DeviceId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeletedAt)
{
    public bool IsDeleted => DeletedAt is not null;
}

/// <summary>Where a project stands: its to-dos, its time, its deadline.</summary>
public sealed record ProjectSummary(
    Project Project,
    string Title,
    string? Icon,
    int TasksDone,
    int TasksTotal,
    int TasksOverdue,
    TimeSpan TimeTotal,
    TimeSpan TimeThisWeek,
    TaskItem? NextTask)
{
    public int TasksOpen => TasksTotal - TasksDone;

    /// <summary>Done out of all to-dos, 0 to 1 (0 when there are none).</summary>
    public double Progress => TasksTotal == 0 ? 0 : (double)TasksDone / TasksTotal;
}
