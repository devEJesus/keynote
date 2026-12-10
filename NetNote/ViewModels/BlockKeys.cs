namespace NetNote.ViewModels;

/// <summary>The editor keys a block reacts to. The view translates real key presses into these.</summary>
public enum BlockKey
{
    Enter,      // without Shift (Shift+Enter is a line break inside the block)
    Backspace,
    Up,
    Down,
    Escape,
    MoveUp,     // Alt+Up: move the block up
    MoveDown,   // Alt+Down
    Undo,       // Ctrl+Z (not handled = the TextBox's own text undo)
    Redo,       // Ctrl+Y, Ctrl+Shift+Z
    Indent,     // Tab: nest under the block above
    Outdent     // Shift+Tab
}

/// <summary>Where the caret is in the block's text when a key is pressed.</summary>
/// <param name="Index">Caret position (0 = before the first character).</param>
/// <param name="HasSelection">True if some text is selected.</param>
/// <param name="OnFirstLine">True if the caret is on the first visual line (wrapped lines count).</param>
/// <param name="OnLastLine">True if the caret is on the last visual line.</param>
public readonly record struct BlockCaret(int Index, bool HasSelection, bool OnFirstLine, bool OnLastLine);

/// <summary>
/// Implemented by the block ViewModel. The view calls it on key presses;
/// the ViewModel decides what happens (split, merge, move focus, menu navigation).
/// </summary>
public interface IBlockKeyHandler
{
    /// <summary>Returns true if the key was handled (the TextBox then ignores it).</summary>
    bool OnKey(BlockKey key, BlockCaret caret);

    void OnFocusLost();
}
