using System.Globalization;
using Avalonia.Data.Converters;

namespace NetNote.Views.Converters;

/// <summary>A number minus the converter parameter (a width less the room a neighbour takes). Usage: <c>ConverterParameter=22</c>.</summary>
public sealed class SubtractConverter : IValueConverter
{
    public static readonly SubtractConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var number = value is double d ? d : 0;
        var amount = parameter is not null ? System.Convert.ToDouble(parameter, CultureInfo.InvariantCulture) : 0;
        return Math.Max(0, number - amount);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
