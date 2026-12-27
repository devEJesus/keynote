using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NetNote.Core.Enums;
using NetNote.Core.Formulas;
using NetNote.ViewModels;

namespace NetNote.UiTests;

/// <summary>Tables that look like data: checkboxes, tags, dates, aligned numbers.</summary>
public class TableLookTests
{
    private static async Task<(AppUnderTest App, BlockViewModel Table)> TableAsync()
    {
        var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var block = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        await app.Db.Blocks.UpdateTableAsync(block.Id,
        [
            ["Task", "Done", "Subject", "Due", "Hours"],
            ["Essay", "FALSE", "Math", "2024-05-20", "6"],
            ["Quiz", "TRUE", "Art", "2024-02-07", "2"],
            ["Exam", "FALSE", "Math", "2024-03-10", "=B3*1+4"],
            ["Lab", "FALSE", "Art", "", "3"]
        ]);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();
        return (app, editor.Blocks[0]);
    }

    [AvaloniaFact]
    public async Task ColumnsAndCells_TakeTheLookOfWhatTheyHold()
    {
        var (app, table) = await TableAsync();
        await using var _ = app;

        Assert.Equal([ColumnKind.Text, ColumnKind.Checkbox, ColumnKind.Tag, ColumnKind.Date, ColumnKind.Number],
            table.TableColumns.Select(c => c.Kind));

        var essay = table.TableRows[1].Cells;
        Assert.True(essay[1].IsCheckCell);
        Assert.True(essay[2].IsTagCell);
        Assert.Equal("Math", table.TableRows[3].Cells[2].Display);
        Assert.Equal(essay[2].Tone, table.TableRows[3].Cells[2].Tone); // the same word, the same colour
        Assert.NotEqual(essay[2].Tone, table.TableRows[2].Cells[2].Tone);
        Assert.True(essay[3].IsDateCell);
        Assert.Matches(@"\w+ 20, 2024", essay[3].DateLabel);
        Assert.False(table.TableRows[4].Cells[3].IsDateCell); // an empty cell has no chip
        Assert.True(essay[4].IsRightAligned);
        Assert.False(essay[0].IsTagCell);

        // The header says what its column holds, and is none of those things itself
        var header = table.TableRows[0].Cells;
        Assert.True(header[1].HasTypeGlyph);
        Assert.False(header[0].HasTypeGlyph);
        Assert.False(header[2].IsTagCell);
    }

    [AvaloniaFact]
    public async Task TheCheckbox_IsOnScreen_AndClickingItWritesTrueOrFalse()
    {
        var (app, table) = await TableAsync();
        await using var _ = app;
        var cell = table.TableRows[1].Cells[1];

        var boxes = app.Window.GetVisualDescendants().OfType<CheckBox>().Where(b => b.Classes.Contains("cellCheck") && b.IsEffectivelyVisible).ToList();
        Assert.Equal(4, boxes.Count); // one per data row
        Assert.Equal([false, true, false, false], boxes.Select(b => b.IsChecked == true));

        Assert.True(cell.CanToggle);
        cell.ToggleCheckCommand.Execute(null);
        Assert.Equal("TRUE", cell.Text);
        await app.WaitUntilAsync(() => app.Db.Blocks.GetByPageAsync(app.Editor.Page.Id).Result.Single().Props.Rows![1][1] == "TRUE");

        cell.ToggleCheckCommand.Execute(null);
        Assert.Equal("FALSE", cell.Text);
    }

    [AvaloniaFact]
    public async Task ACheckboxColumn_OfFormulas_IsOnlyShown_NotClickable()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var block = await app.Db.Blocks.CreateAsync(editor.Page.Id, BlockType.Table);
        await app.Db.Blocks.UpdateTableAsync(block.Id, [["N", "Big"], ["a", "=5>3"], ["b", "=1>3"]]);
        await editor.LoadCommand.ExecuteAsync(null);
        await app.SettleAsync();

        var cell = editor.Blocks[0].TableRows[1].Cells[1];
        Assert.True(cell.IsCheckCell);
        Assert.False(cell.CanToggle);
        cell.ToggleCheckCommand.Execute(null);
        Assert.Equal("=5>3", cell.Text); // unchanged
    }

    [AvaloniaFact]
    public async Task TheTagsAndChips_AreOnScreen_WithTheirTone()
    {
        var (app, table) = await TableAsync();
        await using var _ = app;

        var tags = app.Window.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("tag") && b.IsEffectivelyVisible).ToList();
        Assert.Equal(4 + 3, tags.Count); // four subjects, three dates
        Assert.All(tags, t => Assert.Contains(t.Classes, c => c.StartsWith("tone-")));
        Assert.Contains(tags, t => t.Classes.Contains("tone-" + table.TableRows[1].Cells[2].Tone));
    }

    [AvaloniaFact]
    public async Task EditingACell_ChangesWhatTheColumnLooksLike()
    {
        var (app, table) = await TableAsync();
        await using var _ = app;

        table.TableRows[2].Cells[3].Text = "soon"; // one value that isn't a date
        Assert.Equal(ColumnKind.Text, table.TableColumns[3].Kind);
        Assert.False(table.TableRows[1].Cells[3].IsDateCell);

        table.TableRows[2].Cells[3].Text = "2024-02-08";
        Assert.Equal(ColumnKind.Date, table.TableColumns[3].Kind);
    }
}
