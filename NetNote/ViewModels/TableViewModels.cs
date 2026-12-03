using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace NetNote.ViewModels;

/// <summary>One row of a table block.</summary>
public sealed class TableRowViewModel(IEnumerable<TableCellViewModel> cells)
{
    public ObservableCollection<TableCellViewModel> Cells { get; } = new(cells);
}

/// <summary>
/// One cell of a table block. Edits are reported to the owning block, which saves the whole table
/// (debounced, like text). Row/column commands are for the cell's right-click menu.
/// </summary>
public partial class TableCellViewModel : ViewModelBase
{
    private readonly BlockViewModel _owner;
    private readonly bool _initialized;

    [ObservableProperty] public partial string Text { get; set; }

    /// <summary>True for cells in the first row; the view shows them bold.</summary>
    [ObservableProperty] public partial bool IsHeader { get; set; }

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
}
