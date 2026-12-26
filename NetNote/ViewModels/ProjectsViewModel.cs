using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Formatting;
using NetNote.Core.Models;
using NetNote.Core.Services;

namespace NetNote.ViewModels;

/// <summary>
/// The projects view (Ctrl+P): every page marked as a project, grouped by status, with its progress,
/// open and overdue to-dos, time and deadline. Clicking one opens its page.
/// </summary>
public partial class ProjectsViewModel(ProjectService projects) : ViewModelBase
{
    /// <summary>Opens a project's page; set by the main window.</summary>
    public Func<Guid, Task> OpenProjectAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>Creates a page that is a project and opens it; set by the main window.</summary>
    public Func<Task> CreateProjectAsync { get; set; } = () => Task.CompletedTask;

    [RelayCommand]
    private Task NewProjectAsync() => CreateProjectAsync();

    public ObservableCollection<ProjectGroupViewModel> Groups { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    [RelayCommand]
    private async Task LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var summaries = await Task.Run(() => projects.GetSummariesAsync(today));

        Groups.Clear();
        foreach (var group in summaries.GroupBy(s => s.Project.Status))
            Groups.Add(new ProjectGroupViewModel(ProjectService.Describe(group.Key),
                group.Select(s => new ProjectRowViewModel(s, today, OpenProjectAsync))));
        IsEmpty = Groups.Count == 0;
    }
}

public sealed class ProjectGroupViewModel(string title, IEnumerable<ProjectRowViewModel> projects)
{
    public string Title { get; } = title;
    public ObservableCollection<ProjectRowViewModel> Projects { get; } = new(projects);
}

/// <summary>Where a project stands, as text: a row in the projects view, the strip under a project's title.</summary>
public partial class ProjectRowViewModel(ProjectSummary summary, DateOnly today, Func<Guid, Task> open) : ViewModelBase
{
    public ProjectSummary Summary { get; } = summary;

    public string Title => Summary.Title;
    public string? Icon => Summary.Icon;
    public bool HasIcon => Icon is not null;
    public string Status => ProjectService.Describe(Summary.Project.Status);

    /// <summary>0 to 100, for the progress bar.</summary>
    public double ProgressPercent => Summary.Progress * 100;

    /// <summary>"3 of 5 to-dos", or "No to-dos yet".</summary>
    public string ProgressText => Summary.TasksTotal == 0 ? "No to-dos yet" : $"{Summary.TasksDone} of {Summary.TasksTotal} to-dos";

    public string OpenText => Summary.TasksOpen == 1 ? "1 open" : $"{Summary.TasksOpen} open";
    public bool HasOpen => Summary.TasksOpen > 0;
    public string OverdueText => $"{Summary.TasksOverdue} overdue";
    public bool HasOverdue => Summary.TasksOverdue > 0;

    /// <summary>"12h 05m of 40h" with a budget, "12h 05m" without; "No time yet" before any.</summary>
    public string TimeText => (Summary.TimeTotal, Summary.Project.Budget) switch
    {
        ({ } total, { } budget) => $"{TimeService.Format(total)} of {FormatBudget(budget)}",
        ({ } total, null) when total > TimeSpan.Zero => TimeService.Format(total),
        _ => "No time yet"
    };

    /// <summary>"40h" for whole hours, else like any duration ("7h 30m").</summary>
    public static string FormatBudget(TimeSpan budget) =>
        budget.Minutes == 0 && budget.TotalHours >= 1 ? $"{(int)budget.TotalHours}h" : TimeService.Format(budget);

    public bool IsOverBudget => Summary.Project.Budget is { } budget && Summary.TimeTotal > budget;

    /// <summary>The budget used, 0 to 100 (capped), for a second bar; 0 without a budget.</summary>
    public double BudgetPercent => Summary.Project.Budget is { } budget && budget > TimeSpan.Zero
        ? Math.Min(100, Summary.TimeTotal / budget * 100) : 0;

    public bool HasBudget => Summary.Project.Budget is not null;

    public string WeekText => Summary.TimeThisWeek > TimeSpan.Zero ? $"{TimeService.Format(Summary.TimeThisWeek)} this week" : "";
    public bool HasWeek => WeekText.Length > 0;

    /// <summary>"Due in 5 days", "Due today", "3 days late"; empty without a deadline.</summary>
    public string DeadlineText => Summary.Project.Deadline is not { } deadline
        ? ""
        : (deadline.DayNumber - today.DayNumber) switch
        {
            0 => "Due today",
            1 => "Due tomorrow",
            > 1 and var days when days <= 14 => $"Due in {days} days",
            > 1 => $"Due {deadline:MMM d}",
            -1 => "1 day late",
            var days => $"{-days} days late"
        };

    public bool HasDeadline => Summary.Project.Deadline is not null;

    /// <summary>Past its deadline and not done.</summary>
    public bool IsLate => Summary.Project.Deadline < today && Summary.Project.Status != ProjectStatus.Done;

    /// <summary>"Next: Logo (2 days ago)": the open to-do due soonest.</summary>
    public string NextTaskText => Summary.NextTask is { } task
        ? $"Next: {InlineMarkdown.ToPlainText(task.Block.Content)} ({DueDates.Describe(task.Due!.Value, today)})"
        : "";

    public bool HasNextTask => Summary.NextTask is not null;

    [RelayCommand]
    private Task OpenAsync() => open(Summary.Project.PageId);
}

/// <summary>
/// The strip under a project page's title: where it stands, and its status, deadline and budget to change.
/// </summary>
public partial class ProjectStripViewModel : ViewModelBase
{
    private readonly ProjectService _projects;
    private readonly Func<Task> _changed;
    private bool _loading;

    public Project Project { get; private set; }

    [ObservableProperty] public partial ProjectRowViewModel? Row { get; private set; }

    public string Status => ProjectService.Describe(Project.Status);

    /// <summary>The deadline, for the date picker; picking a date (or clearing it) saves it.</summary>
    [ObservableProperty] public partial DateTime? Deadline { get; set; }

    /// <summary>The budget as typed ("40h", "90m"); saved with Enter.</summary>
    [ObservableProperty] public partial string BudgetInput { get; set; } = "";

    public IReadOnlyList<ProjectStatus> Statuses { get; } = Enum.GetValues<ProjectStatus>();

    public ProjectStripViewModel(ProjectService projects, Project project, Func<Task> changed)
    {
        _projects = projects;
        _changed = changed;
        Project = project;
        ShowSettings();
    }

    /// <summary>The numbers again (after a to-do was ticked, time was logged...).</summary>
    public void Show(ProjectSummary summary)
    {
        Project = summary.Project;
        ShowSettings();
        Row = new ProjectRowViewModel(summary, DateOnly.FromDateTime(DateTime.Now), _ => Task.CompletedTask);
    }

    private void ShowSettings()
    {
        _loading = true;
        Deadline = Project.Deadline?.ToDateTime(TimeOnly.MinValue);
        BudgetInput = Project.Budget is { } budget ? ProjectRowViewModel.FormatBudget(budget) : "";
        OnPropertyChanged(nameof(Status));
        _loading = false;
    }

    [RelayCommand]
    private async Task SetStatusAsync(ProjectStatus status)
    {
        Project = await Task.Run(() => _projects.SetStatusAsync(Project, status));
        OnPropertyChanged(nameof(Status));
        await _changed();
    }

    partial void OnDeadlineChanged(DateTime? value)
    {
        if (!_loading)
            SaveDeadlineCommand.Execute(value);
    }

    [RelayCommand]
    private async Task SaveDeadlineAsync(DateTime? value)
    {
        Project = await Task.Run(() => _projects.SetDeadlineAsync(Project, value is { } d ? DateOnly.FromDateTime(d) : null));
        await _changed();
    }

    /// <summary>Saves the typed budget; an empty box removes it, text that isn't a duration is ignored.</summary>
    [RelayCommand]
    private async Task SaveBudgetAsync()
    {
        var text = BudgetInput.Trim();
        TimeSpan? budget = text.Length == 0 ? null : TimeService.ParseDuration(text);
        if (text.Length > 0 && budget is null)
            return;

        Project = await Task.Run(() => _projects.SetBudgetAsync(Project, budget));
        await _changed();
    }
}
