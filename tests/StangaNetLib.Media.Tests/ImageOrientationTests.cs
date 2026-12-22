using FluentAssertions;
using Microsoft.Extensions.Options;
using SkiaSharp;
using StangaNetLib.Media.Abstractions;
using StangaNetLib.Media.Services;
using StangaNetLib.Media.Settings;

namespace StangaNetLib.Media.Tests;

/// <summary>2.2.0: EXIF orientation is applied, and CreateThumbnailAsync produces one WebP thumbnail.</summary>
public sealed class ImageOrientationTests
{
    private readonly ImageOptimizationService _sut = new(Options.Create(new ImageSettings()));

    // Stored 40×20: left half red, right half blue.
    private static byte[] RedLeftBlueRight(ushort orientation)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(40, 20, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            using var red = new SKPaint { Color = SKColors.Red };
            using var blue = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(0, 0, 20, 20, red);
            canvas.DrawRect(20, 0, 20, 20, blue);
        }

        using var pixmap = bitmap.PeekPixels();
        using var data = pixmap.Encode(new SKJpegEncoderOptions(95, SKJpegEncoderDownsample.Downsample444, SKJpegEncoderAlphaOption.Ignore));
        return WithExifOrientation(data!.ToArray(), orientation);
    }

    // Inserts an APP1 Exif segment holding only the Orientation tag (0x0112) right after SOI.
    private static byte[] WithExifOrientation(byte[] jpeg, ushort orientation)
    {
        byte[] payload =
        [
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,         // big-endian TIFF header, IFD0 at offset 8
            0, 1,                                             // one entry
            0x01, 0x12, 0, 3, 0, 0, 0, 1,                     // Orientation, SHORT, count 1
            (byte)(orientation >> 8), (byte)orientation, 0, 0,
            0, 0, 0, 0,                                       // no next IFD
        ];
        var length = payload.Length + 2;
        return [.. jpeg[..2], 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload, .. jpeg[2..]];
    }

    private static SKBitmap DecodeOutput(byte[] data) => SKBitmap.Decode(data);

    private static bool IsRed(SKColor c) => c.Red > 180 && c.Blue < 80;

    private static bool IsBlue(SKColor c) => c.Blue > 180 && c.Red < 80;

    [Fact]
    public async Task Orientation6_IsRotatedClockwise()
    {
        var result = await _sut.ResizeAsync(RedLeftBlueRight(6), 0, 95, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Width.Should().Be(20);
        result.Value.Height.Should().Be(40);
        using var output = DecodeOutput(result.Value.Data);
        IsRed(output.GetPixel(10, 8)).Should().BeTrue("the stored left edge becomes the top");
        IsBlue(output.GetPixel(10, 32)).Should().BeTrue();
    }

    [Fact]
    public async Task Orientation8_IsRotatedCounterClockwise()
    {
        var result = await _sut.ResizeAsync(RedLeftBlueRight(8), 0, 95, TestContext.Current.CancellationToken);

        result.Value!.Width.Should().Be(20);
        result.Value.Height.Should().Be(40);
        using var output = DecodeOutput(result.Value.Data);
        IsBlue(output.GetPixel(10, 8)).Should().BeTrue("the stored right edge becomes the top");
        IsRed(output.GetPixel(10, 32)).Should().BeTrue();
    }

    [Fact]
    public async Task Orientation3_IsRotated180()
    {
        var result = await _sut.ResizeAsync(RedLeftBlueRight(3), 0, 95, TestContext.Current.CancellationToken);

        result.Value!.Width.Should().Be(40);
        using var output = DecodeOutput(result.Value.Data);
        IsBlue(output.GetPixel(8, 10)).Should().BeTrue();
        IsRed(output.GetPixel(32, 10)).Should().BeTrue();
    }

    [Fact]
    public async Task Orientation2_IsMirroredHorizontally()
    {
        var result = await _sut.ResizeAsync(RedLeftBlueRight(2), 0, 95, TestContext.Current.CancellationToken);

        using var output = DecodeOutput(result.Value!.Data);
        IsBlue(output.GetPixel(8, 10)).Should().BeTrue();
        IsRed(output.GetPixel(32, 10)).Should().BeTrue();
    }

    [Fact]
    public async Task Orientation1_IsUnchanged()
    {
        var result = await _sut.ResizeAsync(RedLeftBlueRight(1), 0, 95, TestContext.Current.CancellationToken);

        result.Value!.Width.Should().Be(40);
        using var output = DecodeOutput(result.Value.Data);
        IsRed(output.GetPixel(8, 10)).Should().BeTrue();
        IsBlue(output.GetPixel(32, 10)).Should().BeTrue();
    }

    [Fact]
    public async Task ProcessAsync_AppliesOrientationToEveryVariant()
    {
        var result = await _sut.ProcessAsync(RedLeftBlueRight(6), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        var variants = result.Value!;
        foreach (var variant in new[] { variants.Thumbnail, variants.Medium, variants.Large, variants.Original, variants.WebP! })
            variant.Height.Should().BeGreaterThan(variant.Width);
    }

    [Fact]
    public async Task CreateThumbnailAsync_ReturnsSingleWebPFittedToThumbnailSize()
    {
        var sut = new ImageOptimizationService(Options.Create(new ImageSettings { ThumbnailSize = 100 }));

        var result = await sut.CreateThumbnailAsync(TestImages.Jpeg(1200, 600), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ContentType.Should().Be("image/webp");
        result.Value.Width.Should().Be(100);
        result.Value.Height.Should().Be(50);
        result.Value.Data.AsSpan(8, 4).SequenceEqual("WEBP"u8).Should().BeTrue();
    }

    [Fact]
    public async Task CreateThumbnailAsync_SmallImage_IsNotUpscaled_AndOrientationApplied()
    {
        var result = await _sut.CreateThumbnailAsync(RedLeftBlueRight(6), TestContext.Current.CancellationToken);

        result.Value!.Width.Should().Be(20);
        result.Value.Height.Should().Be(40);
    }

    [Fact]
    public async Task CreateThumbnailAsync_UnsupportedFormat_Fails()
    {
        var result = await _sut.CreateThumbnailAsync([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("Media.ProcessingFailed");
    }

    [Fact]
    public async Task CreateThumbnailAsync_DefaultInterfaceMethod_ThrowsForCustomImplementations()
    {
        IImageOptimizationService custom = new LegacyService();

        var act = () => custom.CreateThumbnailAsync([1]);

        await act.Should().ThrowAsync<NotSupportedException>();
    }

    private sealed class LegacyService : IImageOptimizationService
    {
        public Task<StangaNetLib.Core.Common.Result<Models.ImageVariants>> ProcessAsync(byte[] imageData, CancellationToken ct = default)
            => throw new NotImplementedException();

        public Task<StangaNetLib.Core.Common.Result<Models.ImageVariant>> ResizeAsync(byte[] imageData, int maxDimension, int quality, CancellationToken ct = default)
            => throw new NotImplementedException();

        public Task<StangaNetLib.Core.Common.Result<Models.ImageVariant>> ConvertToWebPAsync(byte[] imageData, int quality, int maxDimension = 0, CancellationToken ct = default)
            => throw new NotImplementedException();
    }
}

/// <summary>2.3.0: decompression-bomb guard on declared dimensions.</summary>
public sealed class MaxSourcePixelsTests
{
    [Fact]
    public async Task ImageAboveMaxSourcePixels_IsRejectedBeforeDecoding_InEveryMethod()
    {
        var sut = new ImageOptimizationService(Options.Create(new ImageSettings { MaxSourcePixels = 1_000 }));
        var image = TestImages.Jpeg(100, 100); // 10,000 pixels
        var ct = TestContext.Current.CancellationToken;

        var results = new[]
        {
            (await sut.ResizeAsync(image, 50, 80, ct)).Error,
            (await sut.ConvertToWebPAsync(image, 80, 50, ct)).Error,
            (await sut.CreateThumbnailAsync(image, ct)).Error,
            (await sut.ProcessAsync(image, ct)).Error,
        };

        results.Should().OnlyContain(e => e != null && e.Code == "Media.ProcessingFailed" && e.Description.Contains("pixel limit"));
    }

    [Fact]
    public async Task ImageWithinLimit_OrLimitDisabled_IsProcessed()
    {
        var image = TestImages.Jpeg(100, 100);
        var ct = TestContext.Current.CancellationToken;

        var atLimit = await new ImageOptimizationService(Options.Create(new ImageSettings { MaxSourcePixels = 10_000 }))
            .ResizeAsync(image, 50, 80, ct);
        var disabled = await new ImageOptimizationService(Options.Create(new ImageSettings { MaxSourcePixels = 0 }))
            .ResizeAsync(image, 50, 80, ct);

        atLimit.IsSuccess.Should().BeTrue();
        disabled.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Default_Is100Megapixels()
        => new ImageSettings().MaxSourcePixels.Should().Be(100_000_000);
}
