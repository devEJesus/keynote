using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Formulas;

namespace NetNote.ViewModels;

/// <summary>Where the keyboard goes from a cell.</summary>
public enum TableMove { Up, Down, Left, Right, Next, Previous, DownOrNewRow }

/// <summary>One row of a table block; its number at the left opens its menu.</summary>
public sealed partial class TableRowViewModel(BlockViewModel owner, IEnumerable<TableCellViewModel> cells) : ViewModelBase
{
    public ObservableCollection<TableCellViewModel> Cells { get; } = new(cells);

    /// <summary>The row's number for formulas (1 = the header row), shown at its left.</summary>
    [ObservableProperty] public partial int Number { get; set; }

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

    [RelayCommand] private void InsertLeft() => owner.InsertColumnAt(Index);
    [RelayCommand] private void InsertRight() => owner.InsertColumnAt(Index + 1);
    [RelayCommand] private void Delete() => owner.DeleteColumnAt(Index);
    [RelayCommand] private void MoveLeft() => owner.MoveColumn(Index, -1);
    [RelayCommand] private void MoveRight() => owner.MoveColumn(Index, +1);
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
    [NotifyPropertyChangedFor(nameof(IsFormula))]
    public partial string Text { get; set; }

    /// <summary>The text starts with "=": the cell shows <see cref="Display"/> (its result) unless it's being edited.</summary>
    public bool IsFormula => FormulaEngine.IsFormula(Text);

    /// <summary>What the cell shows when not edited: a formula's result or error, otherwise its text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsError))]
    public partial string Display { get; set; } = "";

    public bool IsError => IsFormula && Display.StartsWith('#');

    /// <summary>True for cells in the first row; the view shows them bold.</summary>
    [ObservableProperty] public partial bool IsHeader { get; set; }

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
            _owner.OnTableChanged();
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
