using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Formatting;
using NetNote.Core.Models;
using NetNote.Core.Services;

namespace NetNote.ViewModels;

/// <summary>
/// The tasks view (Ctrl+T): every to-do of every page, grouped by when it's due. Ticking one off here
/// saves it in its page; clicking it opens the page at that to-do.
/// </summary>
public partial class TasksViewModel(TaskService tasks, BlockService blocks) : ViewModelBase
{
    /// <summary>Opens a task in its page; set by the main window.</summary>
    public Func<TaskItem, Task> OpenTaskAsync { get; set; } = _ => Task.CompletedTask;

    public ObservableCollection<TaskGroupViewModel> Groups { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    [RelayCommand]
    private async Task LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var groups = await Task.Run(() => tasks.GetTasksAsync(today));

        Groups.Clear();
        foreach (var (group, items) in groups)
            Groups.Add(new TaskGroupViewModel(Title(group), group == TaskGroup.Overdue,
                items.Select(t => new TaskItemViewModel(t, blocks, today, OpenTaskAsync))));
        IsEmpty = Groups.Count == 0;
    }

    private static string Title(TaskGroup group) => group switch
    {
        TaskGroup.Overdue => "Overdue",
        TaskGroup.Today => "Today",
        TaskGroup.Upcoming => $"Next {TaskService.UpcomingDays} days",
        TaskGroup.Later => "Later",
        TaskGroup.NoDate => "No date",
        _ => "Done today"
    };
}

public sealed class TaskGroupViewModel(string title, bool isOverdue, IEnumerable<TaskItemViewModel> tasks)
{
    public string Title { get; } = title;
    public bool IsOverdue { get; } = isOverdue;
    public ObservableCollection<TaskItemViewModel> Tasks { get; } = new(tasks);
}

/// <summary>A to-do in a list outside its page (the tasks view, a Journal day).</summary>
public partial class TaskItemViewModel : ViewModelBase
{
    private readonly BlockService _blocks;
    private readonly Func<TaskItem, Task> _open;
    private readonly bool _initialized;

    public TaskItem Task { get; }

    /// <summary>The to-do's text as it reads (Markdown markers left out).</summary>
    public string Text { get; }

    public string PageTitle => Task.PageTitle;
    public string? PageIcon => Task.PageIcon;
    public bool HasPageIcon => PageIcon is not null;

    public string DueLabel { get; }
    public bool HasDue => DueLabel.Length > 0;
    public bool IsOverdue { get; }

    [ObservableProperty] public partial bool IsDone { get; set; }

    public TaskItemViewModel(TaskItem task, BlockService blocks, DateOnly today, Func<TaskItem, Task> open)
    {
        Task = task;
        _blocks = blocks;
        _open = open;
        Text = InlineMarkdown.ToPlainText(task.Block.Content);
        DueLabel = task.Due is { } due ? DueDates.Describe(due, today) : "";
        IsOverdue = task.Due < today && !task.IsDone;
        IsDone = task.IsDone;
        _initialized = true;
    }

    // Ticking the checkbox here saves it in the page
    partial void OnIsDoneChanged(bool value)
    {
        if (_initialized)
            SaveDoneCommand.Execute(value);
    }

    [RelayCommand]
    private Task SaveDoneAsync(bool done) => System.Threading.Tasks.Task.Run(() => _blocks.SetCheckedAsync(Task.Block.Id, done));

    [RelayCommand]
    private Task OpenAsync() => _open(Task);
}
