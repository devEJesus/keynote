using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Formatting;
using NetNote.Core.Formulas;

namespace NetNote.ViewModels;

/// <summary>Where the keyboard goes from a cell.</summary>
public enum TableMove { Up, Down, Left, Right, Next, Previous, DownOrNewRow }

/// <summary>One row of a table block; its number at the left opens its menu.</summary>
public sealed partial class TableRowViewModel(BlockViewModel owner, IEnumerable<TableCellViewModel> cells) : ViewModelBase
{
    public ObservableCollection<TableCellViewModel> Cells { get; } = new(cells);

    /// <summary>The row's number for formulas (1 = the header row), shown at its left.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHeader))]
    public partial int Number { get; set; }

    /// <summary>The first row: tinted, and not highlighted under the pointer.</summary>
    public bool IsHeader => Number == 1;

    private int Index => Number - 1;

    [RelayCommand] private void InsertAbove() => owner.InsertRowAt(Index);
    [RelayCommand] private void InsertBelow() => owner.InsertRowAt(Index + 1);
    [RelayCommand] private void Delete() => owner.DeleteRowAt(Index);
    [RelayCommand] private void MoveUp() => owner.MoveRow(Index, -1);
    [RelayCommand] private void MoveDown() => owner.MoveRow(Index, +1);
}

/// <summary>A column of a table block: its letter over the table opens its menu.</summary>
public sealed partial class TableColumnViewModel(BlockViewModel owner, int index) : ViewModelBase
{
    public int Index { get; } = index;
    public string Name { get; } = FormulaEngine.ColumnName(index);

    /// <summary>What the column holds, from its cells (see ColumnKinds).</summary>
    [ObservableProperty] public partial ColumnKind Kind { get; set; }

    internal BlockViewModel Owner => owner;

    [RelayCommand] private void InsertLeft() => owner.InsertColumnAt(Index);
    [RelayCommand] private void InsertRight() => owner.InsertColumnAt(Index + 1);
    [RelayCommand] private void Delete() => owner.DeleteColumnAt(Index);
    [RelayCommand] private void MoveLeft() => owner.MoveColumn(Index, -1);
    [RelayCommand] private void MoveRight() => owner.MoveColumn(Index, +1);
    [RelayCommand] private void ResetWidths() => owner.ResetColumnWidthsCommand.Execute(null);
    [RelayCommand] private void SortAscending() => owner.SortTableBy(Index, ascending: true);
    [RelayCommand] private void SortDescending() => owner.SortTableBy(Index, ascending: false);
}

/// <summary>
/// One cell of a table block. Edits are reported to the owning block, which saves the whole table
/// (debounced, like text). Row/column commands are for the cell's right-click menu.
/// </summary>
public partial class TableCellViewModel : ViewModelBase
{
    private readonly BlockViewModel _owner;
    private readonly bool _initialized;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormula), nameof(IsFormatted), nameof(Presentation), nameof(ShowsPlainText))]
    public partial string Text { get; set; }

    /// <summary>Text with a link or formatting (not a formula): shown formatted while the cell isn't edited.</summary>
    public bool IsFormatted => !IsFormula && InlineMarkdown.HasFormatting(Text);

    /// <summary>The text starts with "=": the cell shows <see cref="Display"/> (its result) unless it's being edited.</summary>
    public bool IsFormula => FormulaEngine.IsFormula(Text);

    /// <summary>What the cell shows when not edited: a formula's result or error, otherwise its text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsError), nameof(IsTagCell), nameof(Tone), nameof(IsDateCell), nameof(DateLabel),
        nameof(IsCheckCell), nameof(IsChecked), nameof(CanToggle), nameof(ShowsLook), nameof(Presentation), nameof(ShowsPlainText))]
    public partial string Display { get; set; } = "";

    // ---------- How the cell looks: the kind of its column (see ColumnKinds) decides ----------

    /// <summary>What the cell's column holds; set by the table whenever it works out its cells.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTagCell), nameof(IsDateCell), nameof(IsCheckCell), nameof(CanToggle), nameof(ShowsLook),
        nameof(IsRightAligned), nameof(TypeGlyph), nameof(HasTypeGlyph), nameof(Presentation), nameof(ShowsPlainText))]
    public partial ColumnKind Kind { get; set; }

    /// <summary>A word in a column of repeating words: shown as a coloured tag.</summary>
    public bool IsTagCell => !IsHeader && Kind == ColumnKind.Tag && Display.Trim().Length > 0;

    /// <summary>The tag's colour: the same word always gets the same one.</summary>
    public string Tone => ColumnKinds.ToneOf(Display);

    public bool IsDateCell => !IsHeader && Kind == ColumnKind.Date && DateLabel is not null;

    /// <summary>"Feb 5, 2024" for 2024-02-05.</summary>
    public string? DateLabel => Kind == ColumnKind.Date ? ColumnKinds.DateLabel(Display) : null;

    /// <summary>TRUE or FALSE in a column of them: shown as a checkbox.</summary>
    public bool IsCheckCell => !IsHeader && Kind == ColumnKind.Checkbox && ColumnKinds.IsCheck(Display.Trim());

    public bool IsChecked => Display.Trim().Equals("TRUE", StringComparison.OrdinalIgnoreCase);

    /// <summary>A checkbox you can click (a formula's TRUE/FALSE is only shown).</summary>
    public bool CanToggle => IsCheckCell && !IsFormula;

    /// <summary>The cell shows something other than its text: a tag, a date, a checkbox.</summary>
    public bool ShowsLook => IsTagCell || IsDateCell || IsCheckCell;

    /// <summary>Numbers line up on the right, header included.</summary>
    public bool IsRightAligned => Kind == ColumnKind.Number;

    /// <summary>A header says what its column holds with a small icon (text columns have none).</summary>
    public string TypeGlyph => !IsHeader ? "" : Kind switch
    {
        ColumnKind.Checkbox => "\uE73A",
        ColumnKind.Date => "\uE787",
        ColumnKind.Tag => "\uE8EC",
        _ => ""
    };

    public bool HasTypeGlyph => TypeGlyph.Length > 0;

    // ---------- What the cell is made of ----------

    /// <summary>
    /// True from the moment the cell is asked to take the cursor (a click, an arrow key, Tab...) until it loses it. Only then does the
    /// cell have a text box: a table has hundreds of cells, and every control costs time to create, so the others show plain text.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Presentation))]
    public partial bool IsEditing { get; set; }

    private CellPlain? _plain;
    private CellEditor? _editor;
    private CellOverlay? _overlay;
    private CellFormatted? _formatted;
    private CellLook? _look;
    private CellCheck? _check;
    private CellHeaderGlyph? _header;

    /// <summary>
    /// What the view builds the cell from, by its kind: plain text (nearly every cell), a text box while the cell is edited, or the
    /// text with something over it (formatted text or a link, a formula's result, a tag, a date, a checkbox, a header's icon).
    /// Each is a small set of controls: a cell is a few controls, not the twenty it would be with everything in it, and a table has
    /// hundreds of cells.
    /// </summary>
    public CellPresentation Presentation =>
        IsEditing ? _editor ??= new CellEditor(this)
        : IsFormatted && !ShowsLook && !HasTypeGlyph ? _formatted ??= new CellFormatted(this)
        : ShowsLook && !IsFormatted && !IsFormula && !CanToggle && !HasTypeGlyph ? _look ??= new CellLook(this)
        : CanToggle && !IsFormatted && !HasTypeGlyph ? _check ??= new CellCheck(this)
        : HasTypeGlyph && !IsFormatted && !IsFormula && !ShowsLook ? _header ??= new CellHeaderGlyph(this)
        : IsFormatted || IsFormula || ShowsLook || CanToggle || HasTypeGlyph ? _overlay ??= new CellOverlay(this)
        : _plain ??= new CellPlain(this);

    /// <summary>The text shows as it is (not formatted, not a formula's result, not a tag, a date or a checkbox).</summary>
    public bool ShowsPlainText => !IsFormatted && !IsFormula && !ShowsLook;

    /// <summary>Puts the cursor in the cell, at a position in its text (the end by default).</summary>
    internal void BeginEdit(int? caret = null) => FocusCaret = Math.Clamp(caret ?? Text.Length, 0, Text.Length);

    // Asking for the cursor is what makes the text box
    partial void OnFocusCaretChanged(int? value)
    {
        if (value is not null)
            IsEditing = true;
    }

    /// <summary>The "[[" page menu of the cell while it is open: its controls exist only then.</summary>
    public TableCellViewModel? LinkMenuPart => IsLinkMenuOpen ? this : null;

    [RelayCommand]
    private void ToggleCheck()
    {
        if (CanToggle)
            Text = IsChecked ? "FALSE" : "TRUE";
    }

    public bool IsError => IsFormula && Display.StartsWith('#');

    /// <summary>True for cells in the first row; the view shows them bold.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTagCell), nameof(IsDateCell), nameof(IsCheckCell), nameof(CanToggle), nameof(ShowsLook),
        nameof(TypeGlyph), nameof(HasTypeGlyph), nameof(Presentation), nameof(ShowsPlainText))]
    public partial bool IsHeader { get; set; }

    /// <summary>The cell's name in formulas ("C2").</summary>
    public string Name => _owner.NameOf(this);

    /// <summary>True when the formula being edited uses this cell: the cell gets an outline.</summary>
    [ObservableProperty] public partial bool IsReferenced { get; set; }

    internal bool IsInSameTable(TableCellViewModel other) => ReferenceEquals(_owner, other._owner);

    /// <summary>
    /// True when the caret of a formula is where a cell can go: right after "=", "(", ",", ":" or an operator.
    /// Clicking a cell then inserts its name (see CellPicker).
    /// </summary>
    public static bool AcceptsReference(string text, int caret)
    {
        if (!FormulaEngine.IsFormula(text) && text != "=")
            return false;

        var i = Math.Min(caret, text.Length) - 1;
        while (i >= 0 && text[i] == ' ')
            i--;
        return i >= 0 && "=(,:+-*/&<>^".Contains(text[i]);
    }

    /// <summary>True while the cell is being edited: the table's formula bar shows it.</summary>
    [ObservableProperty] public partial bool IsActive { get; set; }

    partial void OnIsActiveChanged(bool value) => _owner.OnCellActiveChanged(this, value);

    /// <summary>Set to focus this cell with the caret at this position (see FocusRequest).</summary>
    [ObservableProperty] public partial int? FocusCaret { get; set; }

    public TableCellViewModel(BlockViewModel owner, string text)
    {
        _owner = owner;
        Text = text;
        _initialized = true;
    }

    partial void OnTextChanged(string value)
    {
        if (_initialized && !_quiet)
        {
            _owner.OnTableChanged();
            UpdateLinkMenu();
        }
    }

    // ---------- "[[" in a cell: a page picker under it ----------

    public ObservableCollection<LinkItemViewModel> LinkItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkMenuPart))]
    public partial bool IsLinkMenuOpen { get; set; }

    /// <summary>Set to put the caret at this position after a link was inserted (see FocusRequest).</summary>
    private int _linkStart = -1;
    private int _linkHighlight;
    private CancellationTokenSource? _pendingSearch;

    private void UpdateLinkMenu()
    {
        var (start, length) = BlockViewModel.OpenLinkStart(Text);
        if (start < 0 || length != 2) // in cells only "[[" ("@" is common in cell text)
        {
            CloseLinkMenu();
            return;
        }

        _linkStart = start;
        _ = SearchAsync(Text[(start + 2)..]);
    }

    private async Task SearchAsync(string query)
    {
        _pendingSearch?.Cancel();
        var cts = _pendingSearch = new CancellationTokenSource();
        var pages = await _owner.FindPagesAsync(query);
        if (cts.IsCancellationRequested || _linkStart < 0)
            return;

        LinkItems.Clear();
        foreach (var page in pages.Take(8))
            LinkItems.Add(LinkItemViewModel.Custom(page.Title, page.Icon, page.Icon is null ? "\uE7C3" : null, null, page,
                () => { InsertLink(page); return Task.CompletedTask; }));
        var title = query.Trim();
        if (title.Length > 0 && !pages.Any(p => string.Equals(p.Title, title, StringComparison.CurrentCultureIgnoreCase)))
            LinkItems.Add(LinkItemViewModel.Custom($"Create \"{title}\"", null, "\uE710", "New subpage", null, async () =>
            {
                if (await _owner.CreateSubpageAsync(title) is { } created)
                    InsertLink(created);
            }));

        IsLinkMenuOpen = LinkItems.Count > 0;
        Highlight(0);
    }

    private void Highlight(int index)
    {
        if (LinkItems.Count == 0)
            return;
        _linkHighlight = (index % LinkItems.Count + LinkItems.Count) % LinkItems.Count;
        for (var i = 0; i < LinkItems.Count; i++)
            LinkItems[i].IsHighlighted = i == _linkHighlight;
    }

    private void CloseLinkMenu()
    {
        _pendingSearch?.Cancel();
        _linkStart = -1;
        IsLinkMenuOpen = false;
        LinkItems.Clear();
    }

    private void InsertLink(Core.Models.Page page)
    {
        if (_linkStart < 0)
            return;

        var link = PageLinks.Markdown(page.Title, page.Id);
        var start = _linkStart;
        CloseLinkMenu();
        Text = Text[..start] + link;
        FocusCaret = Text.Length;
    }

    /// <summary>Arrows, Enter and Esc while the picker is open. True if the key was used.</summary>
    public bool OnLinkMenuKey(TableMove? move, bool enter, bool escape)
    {
        if (!IsLinkMenuOpen)
            return false;
        if (escape)
            CloseLinkMenu();
        else if (enter)
            LinkItems[_linkHighlight].ChooseCommand.Execute(null);
        else if (move == TableMove.Up)
            Highlight(_linkHighlight - 1);
        else if (move == TableMove.Down)
            Highlight(_linkHighlight + 1);
        else
            return false;
        return true;
    }

    /// <summary>The cell menu's "Link to page": "[[" at the end of the text, which opens the picker.</summary>
    [RelayCommand]
    private void LinkToPage()
    {
        Text += "[[";
        FocusCaret = Text.Length;
    }

    /// <summary>A click on a link shown in the cell (the text as shown, from 0).</summary>
    public bool OpenLinkAtShown(int shownIndex)
    {
        if (InlineMarkdown.LinkAt(Text, InlineMarkdown.ToMarkdownIndex(Text, shownIndex)) is not { } url)
            return false;
        _owner.OpenUrl(url);
        return true;
    }

    private bool _quiet;

    /// <summary>Sets the text without recalculating the table (the caller does it once for many cells).</summary>
    internal void SetTextQuietly(string text)
    {
        _quiet = true;
        Text = text;
        _quiet = false;
    }

    /// <summary>Moves the caret to a neighbouring cell. False when there's none (the key does its usual thing).</summary>
    public bool Move(TableMove move) => _owner.MoveFromCell(this, move);

    public bool InsertRowBelowAndFocus()
    {
        _owner.InsertTableRow(this, offset: 1);
        return true;
    }

    /// <summary>
    /// Pastes the clipboard: cells copied from a spreadsheet (tabs, lines) fill the table from here and null is
    /// returned; otherwise the text is returned, for the cell to insert at its caret.
    /// </summary>
    public Task<string?> PasteAsync() => _owner.PasteIntoTableAsync(this);

    [RelayCommand] private void InsertRowAbove() => _owner.InsertTableRow(this, offset: 0);
    [RelayCommand] private void InsertRowBelow() => _owner.InsertTableRow(this, offset: 1);
    [RelayCommand] private void DeleteRow() => _owner.DeleteTableRow(this);
    [RelayCommand] private void InsertColumnLeft() => _owner.InsertTableColumn(this, offset: 0);
    [RelayCommand] private void InsertColumnRight() => _owner.InsertTableColumn(this, offset: 1);
    [RelayCommand] private void DeleteColumn() => _owner.DeleteTableColumn(this);
    [RelayCommand] private void SortAscending() => _owner.SortTable(this, ascending: true);
    [RelayCommand] private void SortDescending() => _owner.SortTable(this, ascending: false);
}

/// <summary>What a table cell is made of at the moment (see <see cref="TableCellViewModel.Presentation"/>); the view has a template for each kind.</summary>
public abstract class CellPresentation(TableCellViewModel cell)
{
    public TableCellViewModel Cell { get; } = cell;
}

/// <summary>The cell shows its text as it is.</summary>
public sealed class CellPlain(TableCellViewModel cell) : CellPresentation(cell);

/// <summary>The cell is being edited: it has a text box.</summary>
public sealed class CellEditor(TableCellViewModel cell) : CellPresentation(cell);

/// <summary>The cell shows something over (or instead of) its text.</summary>
public sealed class CellOverlay(TableCellViewModel cell) : CellPresentation(cell);

/// <summary>The cell shows formatted text or links, and nothing else.</summary>
public sealed class CellFormatted(TableCellViewModel cell) : CellPresentation(cell);

/// <summary>The cell shows a tag, a date or a check mark, and nothing else.</summary>
public sealed class CellLook(TableCellViewModel cell) : CellPresentation(cell);

/// <summary>The cell holds a checkbox you can click.</summary>
public sealed class CellCheck(TableCellViewModel cell) : CellPresentation(cell);

/// <summary>A header cell: its text, and the icon of what its column holds.</summary>
public sealed class CellHeaderGlyph(TableCellViewModel cell) : CellPresentation(cell);
