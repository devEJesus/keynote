namespace NetNote.ViewModels;

/// <summary>
/// Decides what dragging a block to a new position does (the page editor implements it).
/// The view (BlockDragDrop) only tracks the mouse and works out the position.
/// </summary>
public interface IBlockDropHandler
{
    /// <summary>
    /// True if <paramref name="dragged"/> may be dropped at <paramref name="insertIndex"/>:
    /// the gap before the block at that index (0 = top, Count = after the last block).
    /// </summary>
    bool CanDrop(BlockViewModel dragged, int insertIndex);

    void Drop(BlockViewModel dragged, int insertIndex);
}
