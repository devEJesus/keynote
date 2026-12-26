using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Spreadsheet keys in a table cell: arrows move between cells (left/right at the edge of the text), Tab and
/// Shift+Tab go to the next/previous cell, Enter goes down (adding a row at the end), Ctrl+Enter inserts a row
/// below, Esc leaves the table, and Ctrl+V pastes a block of cells copied from a spreadsheet.
/// </summary>
public static class CellKeyboard
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("IsEnabled", typeof(CellKeyboard));

    public static bool GetIsEnabled(TextBox box) => box.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(TextBox box, bool value) => box.SetValue(IsEnabledProperty, value);

    static CellKeyboard()
    {
        IsEnabledProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            // Tunnel: before the TextBox uses the arrows, Tab and Enter itself
            box.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
            if (e.NewValue is true)
                box.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        });
    }

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: TableCellViewModel cell } box)
            return;

        var text = box.Text ?? "";
        var caret = box.CaretIndex;
        var nothingSelected = box.SelectionStart == box.SelectionEnd;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var plain = e.KeyModifiers == KeyModifiers.None;

        // The "[[" picker under the cell takes the arrows, Enter and Esc while it's open
        if (plain && cell.OnLinkMenuKey(
                e.Key switch { Key.Up => TableMove.Up, Key.Down => TableMove.Down, _ => null },
                enter: e.Key == Key.Enter, escape: e.Key == Key.Escape))
        {
            e.Handled = true;
            return;
        }

        e.Handled = e.Key switch
        {
            Key.Up when plain => cell.Move(TableMove.Up),
            Key.Down when plain => cell.Move(TableMove.Down),
            Key.Left when plain && nothingSelected && caret == 0 => cell.Move(TableMove.Left),
            Key.Right when plain && nothingSelected && caret == text.Length => cell.Move(TableMove.Right),
            Key.Tab when !ctrl => cell.Move(shift ? TableMove.Previous : TableMove.Next),
            Key.Enter when ctrl => cell.InsertRowBelowAndFocus(),
            Key.Enter when shift => cell.Move(TableMove.Up),
            Key.Enter => cell.Move(TableMove.DownOrNewRow),
            Key.Escape => Leave(box),
            Key.V when ctrl && !shift => Paste(box, cell),
            _ => false
        };
    }

    private static bool Leave(TextBox box)
    {
        (TopLevel.GetTopLevel(box)?.FocusManager as FocusManager)?.Focus(null); // nothing focused: out of the table
        return true;
    }

    // Several cells (tabs or lines in the text, as spreadsheets copy them) fill the table from this cell;
    // plain text goes in at the caret as usual
    private static bool Paste(TextBox box, TableCellViewModel cell)
    {
        _ = PasteAsync(box, cell);
        return true;
    }

    private static async Task PasteAsync(TextBox box, TableCellViewModel cell)
    {
        if (await cell.PasteAsync() is not { } single)
            return;

        var text = box.Text ?? "";
        var start = Math.Min(box.SelectionStart, box.SelectionEnd);
        var end = Math.Max(box.SelectionStart, box.SelectionEnd);
        box.Text = text[..start] + single + text[end..];
        box.CaretIndex = start + single.Length;
    }
}
