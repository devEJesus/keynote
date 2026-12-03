using NetNote.Core.Abstractions;
using SkiaSharp;

namespace NetNote.Imaging;

/// <summary>
/// Compresses images with SkiaSharp (already part of the app: Avalonia draws with it).
/// Images are scaled down so the longest side is at most <see cref="MaxSize"/> px,
/// turned upright (phone photos store their rotation separately), and saved as WebP.
/// </summary>
public sealed class SkiaImageCompressor : IImageCompressor
{
    // Plenty for a 760px-wide editor column on a high-DPI screen, and for viewing the image larger later
    private const int MaxSize = 2048;

    // WebP quality 0-100: 80 looks like the original for photos at a fraction of the size
    private const int Quality = 80;

    // Decoding and encoding are CPU work: run them off the caller's thread
    public Task<CompressedImage> CompressAsync(string sourcePath, CancellationToken ct = default) =>
        Task.Run(() => Compress(sourcePath), ct);

    private static CompressedImage Compress(string sourcePath)
    {
        var original = File.ReadAllBytes(sourcePath);
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();

        // GIFs are kept as they are: re-encoding would lose the animation
        if (extension == ".gif")
            return new CompressedImage(original, extension);

        using var codec = SKCodec.Create(new SKMemoryStream(original))
                          ?? throw new InvalidOperationException($"Not a readable image: {Path.GetFileName(sourcePath)}.");
        using var decoded = SKBitmap.Decode(codec)
                            ?? throw new InvalidOperationException($"Could not decode {Path.GetFileName(sourcePath)}.");

        using var rotated = Upright(decoded, codec.EncodedOrigin); // null if already upright
        var upright = rotated ?? decoded;

        var scale = Math.Min(1.0, (double)MaxSize / Math.Max(upright.Width, upright.Height));
        using var resized = scale < 1.0
            ? upright.Resize(
                new SKImageInfo((int)Math.Round(upright.Width * scale), (int)Math.Round(upright.Height * scale)),
                new SKSamplingOptions(SKCubicResampler.Mitchell))
            : null;

        using var image = SKImage.FromBitmap(resized ?? upright);
        using var encoded = image.Encode(SKEncodedImageFormat.Webp, Quality);
        var compressed = encoded.ToArray();

        // A small, already-compressed file can come out bigger: then keep the original
        // (unless it had to be rotated or resized, which only the new version has)
        var unchanged = rotated is null && resized is null;
        return unchanged && compressed.Length >= original.Length
            ? new CompressedImage(original, extension)
            : new CompressedImage(compressed, ".webp");
    }

    /// <summary>
    /// Phone cameras save photos sideways and store "rotate me" in the file's EXIF data.
    /// Returns a rotated copy, or null if no rotation is needed.
    /// </summary>
    private static SKBitmap? Upright(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        var (degrees, swapSides) = origin switch
        {
            SKEncodedOrigin.BottomRight => (180, false),
            SKEncodedOrigin.RightTop => (90, true),
            SKEncodedOrigin.LeftBottom => (270, true),
            _ => (0, false) // already upright (mirrored variants are rare and left as they are)
        };

        if (degrees == 0)
            return null;

        var width = swapSides ? bitmap.Height : bitmap.Width;
        var height = swapSides ? bitmap.Width : bitmap.Height;
        var result = new SKBitmap(width, height, bitmap.ColorType, bitmap.AlphaType);

        using var canvas = new SKCanvas(result);
        canvas.Translate(width / 2f, height / 2f); // rotate around the center of the new image
        canvas.RotateDegrees(degrees);
        canvas.Translate(-bitmap.Width / 2f, -bitmap.Height / 2f);
        canvas.DrawBitmap(bitmap, 0, 0);

        return result;
    }
}
