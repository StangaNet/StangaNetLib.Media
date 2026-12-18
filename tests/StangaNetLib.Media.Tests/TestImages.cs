using SkiaSharp;

namespace StangaNetLib.Media.Tests;

/// <summary>Builds small in-memory images for tests (no external files needed).</summary>
internal static class TestImages
{
    public static byte[] Jpeg(int width, int height) => Encode(width, height, SKEncodedImageFormat.Jpeg, SKColors.CornflowerBlue);

    public static byte[] Png(int width, int height, SKColor? color = null)
        => Encode(width, height, SKEncodedImageFormat.Png, color ?? SKColors.Transparent);

    /// <summary>A valid 1×1 GIF89a (Skia can decode GIF but has no GIF encoder).</summary>
    public static byte[] Gif() =>
    [
        0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x00, 0x01, 0x00, 0x80, 0x00, 0x00, 0xFF, 0xFF, 0xFF,
        0x00, 0x00, 0x00, 0x21, 0xF9, 0x04, 0x01, 0x00, 0x00, 0x00, 0x00, 0x2C, 0x00, 0x00, 0x00, 0x00,
        0x01, 0x00, 0x01, 0x00, 0x00, 0x02, 0x02, 0x44, 0x01, 0x00, 0x3B,
    ];

    private static byte[] Encode(int width, int height, SKEncodedImageFormat format, SKColor color)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(color);
        using var data = bitmap.Encode(format, 90)
            ?? throw new InvalidOperationException($"Skia cannot encode {format} in this environment.");
        return data.ToArray();
    }
}
