namespace NetNote.ViewModels;

/// <summary>
/// Decides what dragging a page onto another does. The view (PageDragDrop) only tracks the mouse;
/// the rules live in the ViewModel.
/// </summary>
public interface IPageDropHandler
{
    /// <summary>True if <paramref name="dragged"/> may be dropped on <paramref name="target"/> (null = top level).</summary>
    bool CanDrop(PageNodeViewModel dragged, PageNodeViewModel? target);

    void Drop(PageNodeViewModel dragged, PageNodeViewModel? target);
}
