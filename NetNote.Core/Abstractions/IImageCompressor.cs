namespace NetNote.Core.Abstractions;

/// <summary>
/// Shrinks images before they're stored: scaled down to a maximum size and re-encoded,
/// so a 12 MB phone photo doesn't stay 12 MB in NetNote.
/// </summary>
public interface IImageCompressor
{
    /// <summary>Reads an image file and returns the bytes to store, with the matching extension (e.g. ".webp").</summary>
    Task<CompressedImage> CompressAsync(string sourcePath, CancellationToken ct = default);
}

/// <param name="Data">The encoded image.</param>
/// <param name="Extension">File extension for <paramref name="Data"/>, including the dot.</param>
public sealed record CompressedImage(byte[] Data, string Extension);
