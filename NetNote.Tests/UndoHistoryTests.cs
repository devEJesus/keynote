using NetNote.ViewModels;

namespace NetNote.Tests;

public class UndoHistoryTests
{
    // A counter that actions add to (redo) and subtract from (undo)
    private int _value;

    private UndoAction Add(int amount, UndoHistory history) => new(
        Undo: () => { _value -= amount; history.Record(Add(999, history)); return Task.CompletedTask; },
        Redo: () => { _value += amount; return Task.CompletedTask; });

    [Fact]
    public async Task UndoThenRedo_RestoresInOrder()
    {
        var history = new UndoHistory();
        _value += 1; history.Record(Add(1, history));
        _value += 2; history.Record(Add(2, history)); // _value is 3

        Assert.True(await history.UndoAsync());       // undoes +2
        Assert.Equal(1, _value);
        Assert.True(await history.UndoAsync());       // undoes +1
        Assert.Equal(0, _value);
        Assert.False(await history.UndoAsync());      // nothing left

        Assert.True(await history.RedoAsync());       // redoes +1 first
        Assert.Equal(1, _value);
    }

    [Fact]
    public async Task RecordingDuringReplay_IsIgnored()
    {
        var history = new UndoHistory();
        history.Record(Add(1, history)); // its Undo tries to record another action

        await history.UndoAsync();

        Assert.False(history.CanUndo); // nothing was added while undoing
        Assert.True(history.CanRedo);
    }

    [Fact]
    public async Task NewActionOrTyping_ClearsRedo()
    {
        var history = new UndoHistory();
        history.Record(Add(1, history));
        await history.UndoAsync();
        Assert.True(history.CanRedo);

        history.ClearRedo();

        Assert.False(history.CanRedo);
    }

    [Fact]
    public async Task FailedUndo_IsDropped()
    {
        var history = new UndoHistory();
        history.Record(new UndoAction(() => throw new InvalidOperationException(), () => Task.CompletedTask));

        await Assert.ThrowsAsync<InvalidOperationException>(history.UndoAsync);

        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
        Assert.False(history.IsReplaying);
    }
}
