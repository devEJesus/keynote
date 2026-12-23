namespace NetNote.ViewModels;

/// <summary>Selecting several blocks with the mouse (the page editor implements it).</summary>
public interface IBlockSelectionHandler
{
    /// <summary>Shift+click: select from the current block (or the selection's start) to this one.</summary>
    void SelectTo(BlockViewModel block);
}
