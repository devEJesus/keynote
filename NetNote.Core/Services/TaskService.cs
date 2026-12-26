using NetNote.Core.Abstractions;
using NetNote.Core.Models;

namespace NetNote.Core.Services;

public enum TaskGroup { Overdue, Today, Upcoming, Later, NoDate, Done }

/// <summary>
/// Every to-do of every page, in one place: grouped by when it's due (overdue, today, the next 7 days,
/// later, no date), plus the ones ticked off today so they don't vanish the moment they're checked.
/// </summary>
public sealed class TaskService(IBlockRepository blocks, IClock clock)
{
    public const int UpcomingDays = 7;

    public async Task<IReadOnlyList<(TaskGroup Group, IReadOnlyList<TaskItem> Tasks)>> GetTasksAsync(
        DateOnly today, CancellationToken ct = default)
    {
        // "Done today": checked since the start of the local day
        var startOfDay = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), clock.UtcNow.ToLocalTime().Offset);
        var tasks = await blocks.GetTasksAsync(startOfDay, ct);

        return tasks
            .GroupBy(t => GroupOf(t, today))
            .OrderBy(g => g.Key)
            .Select(g => (g.Key, (IReadOnlyList<TaskItem>)g.OrderBy(t => t.Due ?? DateOnly.MaxValue).ThenBy(t => t.PageTitle).ToList()))
            .ToList();
    }

    /// <summary>To-dos due on one day (e.g. for that day's Journal page), done or not.</summary>
    public async Task<IReadOnlyList<TaskItem>> GetDueOnAsync(DateOnly day, CancellationToken ct = default)
    {
        var tasks = await blocks.GetTasksAsync(DateTimeOffset.MinValue, ct);
        return tasks.Where(t => t.Due == day).ToList();
    }

    public static TaskGroup GroupOf(TaskItem task, DateOnly today) => task switch
    {
        { IsDone: true } => TaskGroup.Done,
        { Due: null } => TaskGroup.NoDate,
        { Due: { } due } when due < today => TaskGroup.Overdue,
        { Due: { } due } when due == today => TaskGroup.Today,
        { Due: { } due } when due.DayNumber - today.DayNumber <= UpcomingDays => TaskGroup.Upcoming,
        _ => TaskGroup.Later
    };
}
