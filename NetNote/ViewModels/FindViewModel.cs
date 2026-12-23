using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace NetNote.ViewModels;

/// <summary>
/// Find in page (Ctrl+F): matches update as you type; Enter / Down go to the next match, Up to the previous.
/// The focus stays in the find box; the block with the current match is highlighted and scrolled into view.
/// Esc closes the bar and selects the match in its block.
/// </summary>
public partial class FindViewModel(PageEditorViewModel editor) : ViewModelBase, IBlockKeyHandler
{
    private sealed record Match(BlockViewModel Block, int Start);

    private List<Match> _matches = [];
    private int _current;

    [ObservableProperty] public partial bool IsOpen { get; private set; }

    [ObservableProperty] public partial string Query { get; set; } = "";

    /// <summary>"2 of 5", "No results", or empty while nothing is typed.</summary>
    [ObservableProperty] public partial string Status { get; private set; } = "";

    /// <summary>Set to focus the find box (see FocusRequest).</summary>
    [ObservableProperty] public partial int? FocusCaret { get; set; }

    [RelayCommand]
    private void Open()
    {
        IsOpen = true;
        FocusCaret = -1; // select what's there, so typing replaces it
        Update();
    }

    [RelayCommand]
    private void Close()
    {
        if (!IsOpen)
            return;

        UpdateNowIfPending();
        IsOpen = false;
        if (CurrentMatch is { } match)
        {
            match.Block.IsFindMatch = false;
            match.Block.SelectionRequest = new TextSelection(match.Start, match.Start + Query.Length);
        }
    }

    [RelayCommand]
    private Task NextAsync() => GoAsync(+1);

    [RelayCommand]
    private Task PreviousAsync() => GoAsync(-1);

    // Searching and scrolling on every letter is wasted work while typing: wait for a short pause
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(120);
    private CancellationTokenSource? _pendingUpdate;

    partial void OnQueryChanged(string value)
    {
        _pendingUpdate?.Cancel();
        _pendingUpdate = new CancellationTokenSource();
        UpdateLater(_pendingUpdate.Token);
    }

    // async void: nothing awaits it; errors reach the app's error handler
    private async void UpdateLater(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TypingPause, ct);
        }
        catch (OperationCanceledException)
        {
            return; // typed again
        }

        Update();
    }

    private Match? CurrentMatch => _matches.Count > 0 ? _matches[_current] : null;

    private void Update()
    {
        if (CurrentMatch is { } old)
            old.Block.IsFindMatch = false;

        _matches = Query.Length == 0 ? [] : FindAll(Query);
        _current = 0;
        _ = ShowCurrentAsync();
    }

    private List<Match> FindAll(string query)
    {
        var matches = new List<Match>();
        foreach (var block in editor.Blocks.Where(b => b.HasText))
        {
            // Ordinal: far faster than culture-aware matching, and the same for what people search in notes
            for (var i = block.Content.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                 i >= 0;
                 i = block.Content.IndexOf(query, i + query.Length, StringComparison.OrdinalIgnoreCase))
                matches.Add(new Match(block, i));
        }

        return matches;
    }

    // Enter or Esc right after typing: the search waiting for the typing pause runs now, so the key acts on
    // the matches of what was typed (and the late search can't reset the position afterwards)
    private void UpdateNowIfPending()
    {
        if (_pendingUpdate is not { IsCancellationRequested: false } pending)
            return;

        pending.Cancel();
        Update();
    }

    private Task GoAsync(int step)
    {
        UpdateNowIfPending();
        if (_matches.Count == 0)
            return Task.CompletedTask;

        CurrentMatch!.Block.IsFindMatch = false;
        _current = (_current + step + _matches.Count) % _matches.Count; // wraps around
        return ShowCurrentAsync();
    }

    private async Task ShowCurrentAsync()
    {
        Status = Query.Length == 0 ? "" : _matches.Count == 0 ? "No results" : $"{_current + 1} of {_matches.Count}";
        if (CurrentMatch is not { } match)
            return;

        await editor.RevealAsync(match.Block); // inside a collapsed toggle: open it
        match.Block.IsFindMatch = true;
        editor.ScrollRequest = editor.Blocks.IndexOf(match.Block);
    }

    // ---------- Keys in the find box ----------

    public bool OnKey(BlockKey key, BlockCaret caret)
    {
        switch (key)
        {
            case BlockKey.Enter or BlockKey.Down:
                NextCommand.Execute(null);
                return true;
            case BlockKey.Up:
                PreviousCommand.Execute(null);
                return true;
            case BlockKey.Escape:
                Close();
                return true;
            default:
                return false;
        }
    }

    public void OnFocusLost()
    {
    }
}
