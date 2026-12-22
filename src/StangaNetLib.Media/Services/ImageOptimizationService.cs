using Microsoft.Extensions.Options;
using SkiaSharp;
using StangaNetLib.Core.Common;
using StangaNetLib.Media.Abstractions;
using StangaNetLib.Media.Models;
using StangaNetLib.Media.Settings;
using StangaNetLib.Media.Validation;

namespace StangaNetLib.Media.Services;

internal sealed class ImageOptimizationService(IOptions<ImageSettings> options)
    : IImageOptimizationService
{
    private readonly ImageSettings _settings = options.Value;

    // Only these container formats ever reach the decoder. Anything else (TIFF, BMP, ICO, HEIF, ...)
    // is rejected up front, so decoder bugs in unused formats cannot be triggered by untrusted input.
    private static readonly Dictionary<string, SKEncodedImageFormat> DecodableFormats =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = SKEncodedImageFormat.Jpeg,
            ["image/png"]  = SKEncodedImageFormat.Png,
            ["image/webp"] = SKEncodedImageFormat.Webp,
            ["image/gif"]  = SKEncodedImageFormat.Gif,
        };

    // Mipmapped linear sampling: high-quality downscaling without aliasing on large reduction factors.
    private static readonly SKSamplingOptions DownscaleSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    // ─── IImageOptimizationService ───────────────────────────────────────────

    public Task<Result<ImageVariants>> ProcessAsync(
        byte[]            imageData,
        CancellationToken ct = default)
    {
        try
        {
            var contentType = DetectContentType(imageData);
            var validation = PhotoValidator.Validate(
                imageData,
                fileName: "upload",
                contentType: contentType,
                maxSizeBytes: _settings.MaxUploadSizeBytes,
                allowedMimeTypes: _settings.AllowedMimeTypes);
            if (validation.IsFailure)
                return Task.FromResult(Result<ImageVariants>.Failure(validation.Error));

            // Decode once; every variant is derived from the same source bitmap.
            using var source = Decode(imageData, contentType, _settings.MaxSourcePixels);

            var thumbnail = FitAndEncodeJpeg(source, _settings.ThumbnailSize, _settings.ThumbnailQuality, ct);
            var medium    = FitAndEncodeJpeg(source, _settings.MediumSize,    _settings.CompressionQuality, ct);
            var large     = FitAndEncodeJpeg(source, _settings.LargeSize,     _settings.CompressionQuality, ct);
            ct.ThrowIfCancellationRequested();
            var original  = EncodeJpeg(source, _settings.CompressionQuality);

            ImageVariant? webp = null;
            if (_settings.EnableWebP)
                webp = FitAndEncodeWebP(source, _settings.MediumSize, _settings.WebPQuality, ct);

            return Task.FromResult(Result<ImageVariants>.Success(new ImageVariants
            {
                Thumbnail = thumbnail,
                Medium    = medium,
                Large     = large,
                Original  = original,
                WebP      = webp,
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult<Result<ImageVariants>>(new Error("Media.ProcessingFailed", ex.Message));
        }
    }

    public Task<Result<ImageVariant>> ResizeAsync(
        byte[]            imageData,
        int               maxDimension,
        int               quality,
        CancellationToken ct = default)
        => Run(imageData, source => FitAndEncodeJpeg(source, maxDimension, quality, ct));

    public Task<Result<ImageVariant>> ConvertToWebPAsync(
        byte[]            imageData,
        int               quality,
        int               maxDimension = 0,
        CancellationToken ct = default)
        => Run(imageData, source => FitAndEncodeWebP(source, maxDimension, quality, ct));

    public Task<Result<ImageVariant>> CreateThumbnailAsync(
        byte[]            imageData,
        CancellationToken ct = default)
        => Run(imageData, source => FitAndEncodeWebP(source, _settings.ThumbnailSize, _settings.WebPQuality, ct));

    // ─── pipeline ────────────────────────────────────────────────────────────

    private Task<Result<ImageVariant>> Run(byte[] imageData, Func<SKBitmap, ImageVariant> produce)
    {
        try
        {
            var contentType = DetectContentType(imageData);
            if (!DecodableFormats.ContainsKey(contentType)
                || !_settings.AllowedMimeTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            {
                return Task.FromResult<Result<ImageVariant>>(new Error(
                    "Media.ProcessingFailed",
                    $"Unsupported image format. Allowed: {string.Join(", ", _settings.AllowedMimeTypes)}."));
            }

            using var source = Decode(imageData, contentType, _settings.MaxSourcePixels);
            return Task.FromResult(Result<ImageVariant>.Success(produce(source)));
        }
        catch (Exception ex)
        {
            return Task.FromResult<Result<ImageVariant>>(new Error("Media.ProcessingFailed", ex.Message));
        }
    }

    /// <summary>
    /// Decodes <paramref name="data"/> after checking that the codec Skia picks matches the format
    /// detected from the magic bytes (defense in depth against polyglot or mislabelled files), and that the
    /// declared dimensions stay within <paramref name="maxPixels"/> (decompression bombs).
    /// </summary>
    private static SKBitmap Decode(byte[] data, string contentType, long maxPixels)
    {
        if (!DecodableFormats.TryGetValue(contentType, out var expected))
            throw new InvalidOperationException($"Unsupported image format '{contentType}'.");

        using var skData = SKData.CreateCopy(data);
        using var codec  = SKCodec.Create(skData)
            ?? throw new InvalidOperationException("Image data could not be decoded.");
        if (codec.EncodedFormat != expected)
            throw new InvalidOperationException(
                $"Image content ({codec.EncodedFormat}) does not match the detected format '{contentType}'.");

        // Header dimensions, read before any pixel buffer is allocated.
        if (codec.Info.Width <= 0 || codec.Info.Height <= 0)
            throw new InvalidOperationException("Image has invalid dimensions.");
        if (maxPixels > 0 && (long)codec.Info.Width * codec.Info.Height > maxPixels)
            throw new InvalidOperationException(
                $"Image is {codec.Info.Width}x{codec.Info.Height}, above the {maxPixels:N0}-pixel limit.");

        var info   = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            throw new InvalidOperationException($"Image data could not be decoded ({result}).");
        }

        var oriented = ApplyOrientation(bitmap, codec.EncodedOrigin);
        if (!ReferenceEquals(oriented, bitmap))
            bitmap.Dispose();
        return oriented;
    }

    /// <summary>
    /// Applies the EXIF orientation so the pixels are upright (phone photos are usually stored sideways with an
    /// orientation tag). Returns <paramref name="bitmap"/> itself when no transform is needed. The encoders do not
    /// write EXIF, so the output never carries an orientation tag that would rotate it a second time.
    /// </summary>
    private static SKBitmap ApplyOrientation(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft)
            return bitmap;

        int w = bitmap.Width, h = bitmap.Height;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var info = new SKImageInfo(swap ? h : w, swap ? w : h, bitmap.ColorType, bitmap.AlphaType);
        var oriented = new SKBitmap(info);
        using (var canvas = new SKCanvas(oriented))
        {
            canvas.Clear(SKColors.Transparent);
            switch (origin)
            {
                case SKEncodedOrigin.TopRight:      // mirrored horizontally
                    canvas.Translate(w, 0);
                    canvas.Scale(-1, 1);
                    break;
                case SKEncodedOrigin.BottomRight:   // rotated 180°
                    canvas.Translate(w, h);
                    canvas.RotateDegrees(180);
                    break;
                case SKEncodedOrigin.BottomLeft:    // mirrored vertically
                    canvas.Translate(0, h);
                    canvas.Scale(1, -1);
                    break;
                case SKEncodedOrigin.LeftTop:       // transposed
                    canvas.RotateDegrees(90);
                    canvas.Scale(1, -1);
                    break;
                case SKEncodedOrigin.RightTop:      // needs 90° clockwise
                    canvas.Translate(h, 0);
                    canvas.RotateDegrees(90);
                    break;
                case SKEncodedOrigin.RightBottom:   // transversed
                    canvas.Translate(h, w);
                    canvas.RotateDegrees(90);
                    canvas.Scale(-1, 1);
                    break;
                case SKEncodedOrigin.LeftBottom:    // needs 90° counter-clockwise
                    canvas.Translate(0, w);
                    canvas.RotateDegrees(270);
                    break;
            }

            canvas.DrawBitmap(bitmap, 0, 0, SKSamplingOptions.Default, null);
        }

        return oriented;
    }

    // ─── variants ────────────────────────────────────────────────────────────

    private static ImageVariant FitAndEncodeJpeg(SKBitmap source, int maxDimension, int quality, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var resized = FitWithin(source, maxDimension);
        return EncodeJpeg(resized ?? source, quality);
    }

    private static ImageVariant FitAndEncodeWebP(SKBitmap source, int maxDimension, int quality, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var resized = FitWithin(source, maxDimension);
        var bitmap = resized ?? source;

        using var pixmap = bitmap.PeekPixels();
        using var data   = pixmap.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, ClampQuality(quality)))
            ?? throw new InvalidOperationException("WebP encoding failed.");
        var bytes = data.ToArray();

        return new ImageVariant(
            Data:        bytes,
            ContentType: "image/webp",
            Extension:   ".webp",
            Width:       bitmap.Width,
            Height:      bitmap.Height,
            SizeBytes:   bytes.Length);
    }

    private static ImageVariant EncodeJpeg(SKBitmap bitmap, int quality)
    {
        // JPEG has no alpha channel: flatten onto white so transparent areas do not turn black.
        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var opaque = new SKBitmap(info);
        using (var canvas = new SKCanvas(opaque))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(bitmap, 0, 0, SKSamplingOptions.Default, null);
        }

        using var pixmap = opaque.PeekPixels();
        using var data   = pixmap.Encode(new SKJpegEncoderOptions(
                               ClampQuality(quality),
                               SKJpegEncoderDownsample.Downsample420,
                               SKJpegEncoderAlphaOption.Ignore))
            ?? throw new InvalidOperationException("JPEG encoding failed.");
        var bytes = data.ToArray();

        return new ImageVariant(
            Data:        bytes,
            ContentType: "image/jpeg",
            Extension:   ".jpg",
            Width:       bitmap.Width,
            Height:      bitmap.Height,
            SizeBytes:   bytes.Length);
    }

    /// <summary>
    /// Returns a copy scaled so the longest side fits within <paramref name="maxDimension"/>,
    /// or <see langword="null"/> when no resize is needed (never upscales).
    /// </summary>
    private static SKBitmap? FitWithin(SKBitmap source, int maxDimension)
    {
        if (maxDimension <= 0 || (source.Width <= maxDimension && source.Height <= maxDimension))
            return null;

        var scale  = Math.Min((double)maxDimension / source.Width, (double)maxDimension / source.Height);
        var width  = Math.Clamp((int)Math.Round(source.Width * scale), 1, maxDimension);
        var height = Math.Clamp((int)Math.Round(source.Height * scale), 1, maxDimension);

        return source.Resize(new SKImageInfo(width, height, source.ColorType, source.AlphaType), DownscaleSampling)
            ?? throw new InvalidOperationException("Image resize failed.");
    }

    private static int ClampQuality(int quality) => Math.Clamp(quality, 0, 100);

    private static string DetectContentType(byte[] data)
    {
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return "image/jpeg";
        if (data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return "image/png";
        if (data.Length >= 12 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            return "image/webp";
        if (data.Length >= 6 && data.AsSpan(0, 6).SequenceEqual("GIF89a"u8)
            || data.Length >= 6 && data.AsSpan(0, 6).SequenceEqual("GIF87a"u8))
            return "image/gif";
        return "application/octet-stream";
    }
}
