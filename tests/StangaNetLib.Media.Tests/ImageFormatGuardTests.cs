using FluentAssertions;
using Microsoft.Extensions.Options;
using SkiaSharp;
using StangaNetLib.Media.Services;
using StangaNetLib.Media.Settings;

namespace StangaNetLib.Media.Tests;

/// <summary>
/// Regression tests: ResizeAsync / ConvertToWebPAsync must only decode formats allowed by
/// <see cref="ImageSettings.AllowedMimeTypes"/> (previously any decodable format, including TIFF, reached the decoder).
/// </summary>
public sealed class ImageFormatGuardTests
{
    private static ImageOptimizationService BuildSut(ImageSettings? settings = null)
        => new(Options.Create(settings ?? new ImageSettings()));

    // Little-endian TIFF header followed by junk: must be rejected before any decoder runs.
    private static readonly byte[] TiffBytes = [0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

    // "BM" bitmap header.
    private static readonly byte[] BmpBytes = [0x42, 0x4D, 0x3A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x36, 0x00];

    public static TheoryData<byte[]> UnsupportedFormats => new() { TiffBytes, BmpBytes };

    [Theory]
    [MemberData(nameof(UnsupportedFormats))]
    public async Task ResizeAsync_UnsupportedFormat_IsRejectedBeforeDecoding(byte[] data)
    {
        var result = await BuildSut().ResizeAsync(data, maxDimension: 100, quality: 80, ct: TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Media.ProcessingFailed");
        result.Error.Description.Should().StartWith("Unsupported image format");
    }

    [Theory]
    [MemberData(nameof(UnsupportedFormats))]
    public async Task ConvertToWebPAsync_UnsupportedFormat_IsRejectedBeforeDecoding(byte[] data)
    {
        var result = await BuildSut().ConvertToWebPAsync(data, quality: 75, ct: TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Media.ProcessingFailed");
        result.Error.Description.Should().StartWith("Unsupported image format");
    }

    [Fact]
    public async Task ResizeAsync_FormatNotInAllowedMimeTypes_IsRejected()
    {
        // GIF is decodable but not allowed by default.
        var result = await BuildSut().ResizeAsync(TestImages.Gif(), maxDimension: 100, quality: 80, ct: TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Error.Description.Should().StartWith("Unsupported image format");
    }

    [Fact]
    public async Task ResizeAsync_FormatAddedToAllowedMimeTypes_IsAccepted()
    {
        var sut = BuildSut(new ImageSettings { AllowedMimeTypes = ["image/jpeg", "image/png", "image/webp", "image/gif"] });

        var result = await sut.ResizeAsync(TestImages.Gif(), maxDimension: 100, quality: 80, ct: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ContentType.Should().Be("image/jpeg");
        result.Value.Width.Should().Be(1);
        result.Value.Height.Should().Be(1);
    }

    [Fact]
    public async Task ResizeAsync_JpegMagicWithGarbageBody_FailsWithoutThrowing()
    {
        byte[] fake = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x02, 0x03];

        var result = await BuildSut().ResizeAsync(fake, maxDimension: 100, quality: 80, ct: TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Media.ProcessingFailed");
    }

    [Fact]
    public async Task ResizeAsync_PreservesAspectRatio()
    {
        var result = await BuildSut().ResizeAsync(TestImages.Jpeg(1000, 500), maxDimension: 200, quality: 80, ct: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Width.Should().Be(200);
        result.Value.Height.Should().Be(100);
    }

    [Fact]
    public async Task ProcessAsync_TransparentPng_FlattensOntoWhiteInJpegVariants()
    {
        var result = await BuildSut().ProcessAsync(TestImages.Png(20, 20), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        using var decoded = SKBitmap.Decode(result.Value!.Original.Data);
        var pixel = decoded.GetPixel(10, 10);
        pixel.Red.Should().BeGreaterThan(240);
        pixel.Green.Should().BeGreaterThan(240);
        pixel.Blue.Should().BeGreaterThan(240);
    }

    [Fact]
    public async Task ConvertToWebPAsync_TransparentPng_KeepsAlpha()
    {
        var result = await BuildSut().ConvertToWebPAsync(TestImages.Png(20, 20), quality: 90, ct: TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        using var decoded = SKBitmap.Decode(result.Value!.Data);
        decoded.GetPixel(10, 10).Alpha.Should().Be(0);
    }
}
