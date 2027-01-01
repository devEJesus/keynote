using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace NetNote.ViewModels;

public sealed record Shortcut(string Keys, string Description)
{
    /// <summary>Each key combination on its own ("Ctrl+Z  Ctrl+Y" → two), for the key chips.</summary>
    public IReadOnlyList<string> KeyParts { get; } = Keys.Split("  ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed record ShortcutGroup(string Title, IReadOnlyList<Shortcut> Shortcuts);

/// <summary>The keyboard shortcut overlay (Ctrl+/ or F1). The list lives here, in one place.</summary>
public partial class ShortcutsViewModel : ViewModelBase
{
    public static IReadOnlyList<ShortcutGroup> Groups { get; } =
    [
        new("Writing",
        [
            new("Enter", "New block (in code: new line)"),
            new("Shift+Enter", "Line break inside the block"),
            new("/", "Change the block type"),
            new("Backspace at start", "Back to text, out one level, or merge with the block above"),
            new("↑  ↓", "Move between blocks"),
            new("Alt+↑  Alt+↓", "Move the block up or down"),
            new("Tab  Shift+Tab", "Nest the block under the one above / move it out"),
            new("Drag ⠿", "Move the block anywhere"),
            new("Ctrl+Z  Ctrl+Y", "Undo / redo block changes"),
            new("Ctrl+V", "Paste: Markdown becomes blocks, an image becomes an image block"),
        ]),
        new("Selecting blocks",
        [
            new("Esc", "Select the current block"),
            new("Shift+↑  Shift+↓", "Select more blocks (from the first/last line)"),
            new("Shift+click", "Select from the current block to the clicked one"),
            new("Delete  Ctrl+C  Ctrl+X", "Delete / copy / cut the selected blocks (as Markdown)"),
            new("Tab  Shift+Tab", "Nest / un-nest the selected blocks"),
            new("Enter  Esc", "Edit the block / clear the selection"),
        ]),
        new("Formatting",
        [
            new("Ctrl+B", "Bold (**text**)"),
            new("Ctrl+I", "Italic (_text_)"),
            new("Ctrl+E", "`Code`"),
            new("Ctrl+U", "Underline"),
            new("Ctrl+Shift+X", "~~Strikethrough~~"),
            new("[text](https://...)", "Link; a click opens it"),
            new("[[  @", "Link to a page (type to filter, Enter to insert; a new title creates the page). In a to-do, @ also sets the due date"),
            new("Select text", "A toolbar: bold, italic, code, strikethrough, text colour and highlight, link to a page or a web address"),
        ]),
        new("Markdown, at the start of a block",
        [
            new("#  ##  ###", "Heading 1, 2, 3 (then a space)"),
            new("-  *  +", "Bulleted list (then a space)"),
            new("1.", "Numbered list (then a space)"),
            new("[]", "To-do (then a space)"),
            new(">", "Quote (then a space)"),
            new("---", "Divider"),
            new("```", "Code"),
        ]),
        new("Pages",
        [
            new("Ctrl+K", "Search (empty: recent pages)"),
            new("Ctrl+D", "Today's page in the Journal"),
            new("Ctrl+Alt+Space", "Quick note into today's page, from any program (Settings > Quick note)"),
            new("Ctrl+T", "Tasks: every to-do, by due date"),
            new("Ctrl+P", "Projects: each project and where it stands"),
            new("Ctrl+,", "Settings"),
            new("@fri  @tomorrow", "In a to-do (then a space): its due date; also @today, @next-week, @2027-01-15"),
            new("Ctrl+F", "Find in page (Enter: next, Up: previous, Esc: close)"),
            new("Alt+←  Alt+→", "Back / forward (also the mouse's side buttons)"),
            new("F2", "Rename the page (sidebar)"),
            new("Delete", "Delete the page (sidebar)"),
            new("Alt+↑  Alt+↓", "Move the page (sidebar)"),
        ]),
        new("Tables",
        [
            new("Tab", "Next cell"),
            new("Right-click", "Insert or delete rows and columns, sort by a column"),
            new("=B2*C2", "Formula: cells by column letter and row number"),
            new("=SUM(B2:B9)", "Also AVERAGE, MIN, MAX, COUNT, ROUND(x, 2), ABS"),
        ]),
    ];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CloseCommand))]
    public partial bool IsOpen { get; private set; }

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    // Only while open: the window's Esc key binding uses this command, and a key binding whose command
    // can run takes the key. Always runnable, it would swallow every Esc in the app (menus, find, search).
    [RelayCommand(CanExecute = nameof(IsOpen))]
    private void Close() => IsOpen = false;
}
