using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace NetNote.Views.Converters;

/// <summary>
/// The side margins that let a wide table use the room the text column leaves unused, like Notion's wide tables: half of what is
/// left of the window (its width, minus the gutters) when the text column is narrower. Values: the window's width, the text
/// column's width, the table's column count; none of it for a table with few columns, which stays in the column.
/// </summary>
public sealed class BreakoutMarginConverter : IMultiValueConverter
{
    public static readonly BreakoutMarginConverter Instance = new();

    private const int ColumnsToBreakOut = 6;
    private const double Gutter = 24;

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [double window, double column, int columns] || columns < ColumnsToBreakOut)
            return new Thickness(0, 6);

        var side = Math.Max(0, (window - 2 * Gutter - column) / 2);
        return new Thickness(-side, 6);
    }
}
