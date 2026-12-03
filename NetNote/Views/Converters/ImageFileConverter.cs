using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace NetNote.Views.Converters;

/// <summary>
/// Turns an image file path into a Bitmap for the Image control.
/// Large images are decoded at a reduced size: a 4000px photo would otherwise use ~64 MB of memory
/// just to be shown 760px wide.
/// </summary>
public sealed class ImageFileConverter : IValueConverter
{
    public static readonly ImageFileConverter Instance = new();

    // Editor column width, times 2 so it stays sharp on high-DPI screens
    private const int MaxDecodeWidth = 1520;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || !File.Exists(path))
            return null;

        try
        {
            using var stream = File.OpenRead(path);
            var bitmap = new Bitmap(stream);
            if (bitmap.PixelSize.Width <= MaxDecodeWidth)
                return bitmap;

            // Too big: decode again, scaled down
            bitmap.Dispose();
            stream.Position = 0;
            return Bitmap.DecodeToWidth(stream, MaxDecodeWidth);
        }
        catch (Exception)
        {
            return null; // unreadable or corrupt file: show nothing rather than crash the page
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
