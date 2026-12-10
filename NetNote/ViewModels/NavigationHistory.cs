namespace NetNote.ViewModels;

/// <summary>
/// Back/Forward between pages, like a browser: opening a page remembers the one you left;
/// going back remembers it for Forward; opening a new page after going back clears Forward.
/// </summary>
public sealed class NavigationHistory
{
    private const int MaxEntries = 100;

    // Used as stacks: the last item is the most recent
    private readonly List<Guid> _back = [];
    private readonly List<Guid> _forward = [];

    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    /// <summary>The user opened another page (not with Back/Forward), leaving <paramref name="from"/>.</summary>
    public void Visit(Guid from)
    {
        Push(_back, from);
        _forward.Clear();
    }

    public Guid? TakeBack() => Pop(_back);
    public Guid? TakeForward() => Pop(_forward);

    /// <summary>Went back from <paramref name="from"/>: Forward returns to it.</summary>
    public void RememberForward(Guid from) => Push(_forward, from);

    /// <summary>Went forward from <paramref name="from"/>: Back returns to it.</summary>
    public void RememberBack(Guid from) => Push(_back, from);

    private static void Push(List<Guid> stack, Guid id)
    {
        if (stack.Count > 0 && stack[^1] == id)
            return; // no "back to the same page"

        stack.Add(id);
        if (stack.Count > MaxEntries)
            stack.RemoveAt(0); // forget the oldest
    }

    private static Guid? Pop(List<Guid> stack)
    {
        if (stack.Count == 0)
            return null;

        var id = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return id;
    }
}
