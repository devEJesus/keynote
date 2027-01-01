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
    Outdent,    // Shift+Tab
    Bold,       // Ctrl+B
    Italic,     // Ctrl+I
    InlineCode, // Ctrl+E
    Strike,     // Ctrl+Shift+X
    Underline,  // Ctrl+U
    Paste,      // Ctrl+V, Shift+Insert
    SelectUp,   // Shift+Up: on the first line, starts selecting blocks
    SelectDown  // Shift+Down: on the last line
}

/// <summary>Where the caret is in the block's text when a key is pressed.</summary>
/// <param name="Index">Caret position (0 = before the first character).</param>
/// <param name="HasSelection">True if some text is selected.</param>
/// <param name="OnFirstLine">True if the caret is on the first visual line (wrapped lines count).</param>
/// <param name="OnLastLine">True if the caret is on the last visual line.</param>
/// <param name="SelectionStart">Start of the selected text (equals the end when nothing is selected).</param>
/// <param name="SelectionEnd">End of the selected text.</param>
public readonly record struct BlockCaret(
    int Index, bool HasSelection, bool OnFirstLine, bool OnLastLine, int SelectionStart = 0, int SelectionEnd = 0);

/// <summary>A range of text to select (see FocusRequest.Selection).</summary>
public readonly record struct TextSelection(int Start, int End);

/// <summary>Clicks on a block's shown (not edited) text; positions are in the text as shown, without Markdown.</summary>
public interface IEditOnClickHandler
{
    void BeginEditAtShown(int shownIndex);

    void OpenLinkAtShown(int shownIndex);

    /// <summary>True if the shown text has a link at this position (a click opens it instead of editing).</summary>
    bool HasLinkAtShown(int shownIndex);

    /// <summary>The page a link at this position goes to, for its preview; null for other links or none.</summary>
    Guid? PageLinkAtShown(int shownIndex);

    /// <summary>What a page link's preview shows; null if the page is gone.</summary>
    Task<PagePreview?> PreviewPageAsync(Guid pageId);
}

/// <summary>A page link's hover card: the page's icon, title and first lines.</summary>
public sealed record PagePreview(string Title, string? Icon, string Snippet);

/// <summary>Implemented by blocks whose text can contain links: Ctrl+click opens the one under the caret.</summary>
public interface ILinkHandler
{
    void OpenLinkAt(int index);
}

/// <summary>
/// Implemented by the block ViewModel. The view calls it on key presses;
/// the ViewModel decides what happens (split, merge, move focus, menu navigation).
/// </summary>
public interface IBlockKeyHandler
{
    /// <summary>Returns true if the key was handled (the TextBox then ignores it).</summary>
    bool OnKey(BlockKey key, BlockCaret caret);

    void OnFocusLost();

    /// <summary>The TextBox got the keyboard focus.</summary>
    void OnFocused() { }

    /// <summary>
    /// The focused TextBox was taken off the screen while in use (the virtualized list rebuilt its rows):
    /// put the focus back, with this caret/selection, in the TextBox that shows the same item now.
    /// </summary>
    void RestoreFocus(int selectionStart, int selectionEnd) { }
}
