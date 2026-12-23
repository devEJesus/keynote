namespace NetNote.ViewModels;

/// <summary>One step that can be undone and redone (e.g. "split a block").</summary>
public sealed record UndoAction(Func<Task> Undo, Func<Task> Redo);

/// <summary>
/// Undo/redo stacks. Recording a new action clears Redo, as in every editor.
/// While an action is being undone or redone, recording is ignored: the editor reuses its normal
/// operations to replay a step, and those must not record themselves again.
/// </summary>
public sealed class UndoHistory
{
    private const int MaxSteps = 200;

    // Used as stacks: the last item is the most recent
    private readonly List<UndoAction> _undo = [];
    private readonly List<UndoAction> _redo = [];

    /// <summary>True while an undo or redo runs.</summary>
    public bool IsReplaying { get; private set; }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Record(UndoAction action)
    {
        if (IsReplaying)
            return;

        _undo.Add(action);
        if (_undo.Count > MaxSteps)
            _undo.RemoveAt(0); // forget the oldest
        _redo.Clear();
    }

    /// <summary>Something new happened that isn't recorded yet (typing in progress): Redo no longer applies.</summary>
    public void ClearRedo()
    {
        if (!IsReplaying)
            _redo.Clear();
    }

    /// <summary>Forgets everything (e.g. after the page was restored to an older version).</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    public Task<bool> UndoAsync() => ReplayAsync(_undo, _redo, action => action.Undo());

    public Task<bool> RedoAsync() => ReplayAsync(_redo, _undo, action => action.Redo());

    // Takes the newest action from one stack, runs it, and moves it to the other stack
    private async Task<bool> ReplayAsync(List<UndoAction> from, List<UndoAction> to, Func<UndoAction, Task> run)
    {
        if (IsReplaying || from.Count == 0)
            return false;

        var action = from[^1];
        from.RemoveAt(from.Count - 1);

        IsReplaying = true;
        try
        {
            await run(action);
        }
        finally
        {
            IsReplaying = false;
        }

        to.Add(action); // only after it worked: a failed step is dropped rather than replayed half-done
        return true;
    }
}
