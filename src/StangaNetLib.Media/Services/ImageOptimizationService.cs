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
            using var source = Decode(imageData, contentType);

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

            using var source = Decode(imageData, contentType);
            return Task.FromResult(Result<ImageVariant>.Success(produce(source)));
        }
        catch (Exception ex)
        {
            return Task.FromResult<Result<ImageVariant>>(new Error("Media.ProcessingFailed", ex.Message));
        }
    }

    /// <summary>
    /// Decodes <paramref name="data"/> after checking that the codec Skia picks matches the format
    /// detected from the magic bytes (defense in depth against polyglot or mislabelled files).
    /// </summary>
    private static SKBitmap Decode(byte[] data, string contentType)
    {
        if (!DecodableFormats.TryGetValue(contentType, out var expected))
            throw new InvalidOperationException($"Unsupported image format '{contentType}'.");

        using var skData = SKData.CreateCopy(data);
        using var codec  = SKCodec.Create(skData)
            ?? throw new InvalidOperationException("Image data could not be decoded.");
        if (codec.EncodedFormat != expected)
            throw new InvalidOperationException(
                $"Image content ({codec.EncodedFormat}) does not match the detected format '{contentType}'.");

        var info   = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            throw new InvalidOperationException($"Image data could not be decoded ({result}).");
        }

        return bitmap;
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
