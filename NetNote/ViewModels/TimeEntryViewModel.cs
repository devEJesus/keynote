using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Models;
using NetNote.Core.Services;

namespace NetNote.ViewModels;

/// <summary>One time entry in a page's list: when, how long (editable), and remove.</summary>
public partial class TimeEntryViewModel : ViewModelBase
{
    private readonly TimeService _time;
    private readonly Func<Task> _changed;

    public TimeEntry Entry { get; }

    /// <summary>"Wed Dec 23, 09:00–10:30", or "… running".</summary>
    public string When { get; }

    public bool IsRunning => Entry.IsRunning;

    /// <summary>The duration, editable: "1h 30m", "90m", "1:30"... Enter saves it (the start stays).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDurationValid))]
    public partial string Duration { get; set; }

    public bool IsDurationValid => TimeService.ParseDuration(Duration) is not null;

    /// <summary>What was done in this period; Enter saves it.</summary>
    [ObservableProperty] public partial string Note { get; set; }

    public TimeEntryViewModel(TimeEntry entry, TimeService time, DateTimeOffset now, Func<Task> changed)
    {
        Entry = entry;
        _time = time;
        _changed = changed;

        var start = entry.StartedAt.ToLocalTime();
        var end = entry.EndedAt?.ToLocalTime();
        When = $"{start.ToString("ddd MMM d, HH:mm", CultureInfo.CurrentCulture)}" +
               (end is { } e ? $"–{e.ToString("HH:mm", CultureInfo.CurrentCulture)}" : "  running");
        Duration = TimeService.Format(entry.Duration(now));
        Note = entry.Note ?? "";
    }

    [RelayCommand]
    private Task SaveNoteAsync() => Task.Run(() => _time.SetNoteAsync(Entry, Note));

    [RelayCommand]
    private async Task SaveDurationAsync()
    {
        if (IsRunning || TimeService.ParseDuration(Duration) is not { } duration)
            return; // a running entry is stopped with the timer; an unreadable duration isn't saved

        await Task.Run(() => _time.UpdateEntryAsync(Entry, Entry.StartedAt, Entry.StartedAt + duration));
        await _changed();
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        await Task.Run(() => _time.DeleteEntryAsync(Entry));
        await _changed();
    }
}
