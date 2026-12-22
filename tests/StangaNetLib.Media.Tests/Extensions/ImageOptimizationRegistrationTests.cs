using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StangaNetLib.Media.Abstractions;
using StangaNetLib.Media.Extensions;
using StangaNetLib.Media.Settings;

namespace StangaNetLib.Media.Tests.Extensions;

/// <summary>2.4.0: image optimization without photo storage.</summary>
public sealed class ImageOptimizationRegistrationTests
{
    [Fact]
    public void AddStangaNetLibMediaImageOptimization_RegistersOnlyImageService_WithSettings()
    {
        var services = new ServiceCollection();
        services.AddStangaNetLibMediaImageOptimization(o => o.ThumbnailSize = 64);
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IImageOptimizationService>().Should().NotBeNull();
        provider.GetService<IPhotoStorageService>().Should().BeNull();
        provider.GetRequiredService<IOptions<ImageSettings>>().Value.ThumbnailSize.Should().Be(64);
    }

    [Fact]
    public async Task AddStangaNetLibMediaImageOptimization_AppliesSettingsToTheService()
    {
        var services = new ServiceCollection();
        services.AddStangaNetLibMediaImageOptimization(o => o.ThumbnailSize = 64);
        using var provider = services.BuildServiceProvider();

        var thumbnail = await provider.GetRequiredService<IImageOptimizationService>()
            .CreateThumbnailAsync(TestImages.Jpeg(640, 320), TestContext.Current.CancellationToken);

        thumbnail.Value!.Width.Should().Be(64);
    }

    [Fact]
    public void InvalidSettings_FailValidation()
    {
        var services = new ServiceCollection();
        services.AddStangaNetLibMediaImageOptimization(o => o.MaxSourcePixels = -1);
        using var provider = services.BuildServiceProvider();

        var act = () => provider.GetRequiredService<IOptions<ImageSettings>>().Value;

        act.Should().Throw<OptionsValidationException>().WithMessage("*MaxSourcePixels*");
    }

    [Fact]
    public void CalledTwice_RegistersOneService()
    {
        var services = new ServiceCollection();
        services.AddStangaNetLibMediaImageOptimization();
        services.AddStangaNetLibMediaImageOptimization();

        services.Count(d => d.ServiceType == typeof(IImageOptimizationService)).Should().Be(1);
    }
}
