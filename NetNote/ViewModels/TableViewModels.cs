using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Formulas;

namespace NetNote.ViewModels;

/// <summary>One row of a table block.</summary>
public sealed partial class TableRowViewModel(IEnumerable<TableCellViewModel> cells) : ViewModelBase
{
    public ObservableCollection<TableCellViewModel> Cells { get; } = new(cells);

    /// <summary>The row's number for formulas (1 = the header row), shown at its left.</summary>
    [ObservableProperty] public partial int Number { get; set; }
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
        if (_initialized)
            _owner.OnTableChanged();
    }

    [RelayCommand] private void InsertRowAbove() => _owner.InsertTableRow(this, offset: 0);
    [RelayCommand] private void InsertRowBelow() => _owner.InsertTableRow(this, offset: 1);
    [RelayCommand] private void DeleteRow() => _owner.DeleteTableRow(this);
    [RelayCommand] private void InsertColumnLeft() => _owner.InsertTableColumn(this, offset: 0);
    [RelayCommand] private void InsertColumnRight() => _owner.InsertTableColumn(this, offset: 1);
    [RelayCommand] private void DeleteColumn() => _owner.DeleteTableColumn(this);
    [RelayCommand] private void SortAscending() => _owner.SortTable(this, ascending: true);
    [RelayCommand] private void SortDescending() => _owner.SortTable(this, ascending: false);
}
