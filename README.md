# StangaNetLib.Media

[![.NET CI](https://github.com/StangaNet/StangaNetLib.Media/actions/workflows/main.yml/badge.svg)](https://github.com/StangaNet/StangaNetLib.Media/actions/workflows/main.yml)
![NuGet](https://img.shields.io/badge/nuget-2.3.0-blue)
![.NET](https://img.shields.io/badge/.NET-10.0%20%7C%2011.0-512BD4)

Image optimization (multi-variant JPEG/WebP), magic-byte photo validation, and photo storage abstractions (local, Azure Blob, or [`StangaNetLib.Storage`](https://github.com/StangaNet/StangaNetLib.Storage)-backed). Operations return `Result` / `Result<T>` from [`StangaNetLib.Core`](https://github.com/StangaNet/StangaNetLib.Core).

## Design Philosophy

- **Domain-centric**: optimization, validation, and photo storage as capabilities.
- **Functional failures**: expected outcomes map to `Result` / `Result<T>`.
- **Local-first**: `AddStangaNetLibMediaLocal` / Storage Local — Azure is optional, not required.
- **Pluggable storage**: local, Azure Blob, null, or any `IBlobStorageService`.
- **Modern .NET**: `net10.0` / `net11.0` with SkiaSharp (MIT).

## Installation

The package is hosted on **GitHub Packages** (pulls Storage / Core from the same feed).

```xml
<!-- NuGet.config — source key must match your packageSourceCredentials -->
<configuration>
  <packageSources>
    <add key="StangaNet" value="https://nuget.pkg.github.com/StangaNet/index.json" />
  </packageSources>
</configuration>
```

```xml
<!-- .csproj -->
<PackageReference Include="StangaNetLib.Media" Version="2.3.0" />
```

## Supported frameworks

| Package version | Target frameworks | Status |
|---|---|---|
| 2.x | `net10.0`, `net11.0` | Active |
| 1.x (last: 1.1.1) | `net8.0`, `net9.0`, `net10.0` | Deprecated — no further updates, including security fixes |

.NET 8 and .NET 9 reached end of support on November 10, 2026. Projects that still target them can keep using `StangaNetLib.Media` 1.1.1; every new release targets .NET 10 and .NET 11 only.

See [CHANGELOG.md](./CHANGELOG.md) for release history.

## How it's built

The 1.x line of this library was written by hand. From 2.0.0, it is developed together with several AI models (cloud-hosted and locally-run), and every change is reviewed by the maintainer before a release.

The 2.x line is an experimental environment: Semantic Versioning is respected, but the library is not guaranteed for critical production use. See [AI in StangaNet development](https://github.com/StangaNet/.github/blob/main/AI.md).

## Core Components

| Namespace | Components | Purpose |
|---|---|---|
| `StangaNetLib.Media.Abstractions` | `IImageOptimizationService`, `IPhotoStorageService` | Public contracts |
| `StangaNetLib.Media.Models` | `ImageVariants`, `PhotoUploadResult`, `PhotoUrls`, … | Domain models |
| `StangaNetLib.Media.Services` | `ImageOptimizationService` | Multi-size JPEG/WebP |
| `StangaNetLib.Media.Storage` | Local / Azure / Storage-backed / Null | Photo persistence |
| `StangaNetLib.Media.Validation` | `PhotoValidator` | Magic-byte and size checks |
| `StangaNetLib.Media.Settings` | `ImageSettings`, storage options + validators | Configuration |
| `StangaNetLib.Media.Extensions` | `AddStangaNetLibMedia`, … | DI |

## Project Structure

```
StangaNetLib.Media/
├── assets/
│   └── package-icon.png
├── build/
│   └── StangaNetLib.Media.props
├── src/
│   └── StangaNetLib.Media/
│       ├── Abstractions/
│       ├── Extensions/
│       ├── Models/
│       ├── Services/
│       ├── Settings/
│       ├── Storage/
│       └── Validation/
└── tests/
    └── StangaNetLib.Media.Tests/
```

## Quick Start

```csharp
builder.Services.AddStangaNetLibMedia(builder.Configuration);
```

```csharp
public class PhotoService(
    IImageOptimizationService optimizer,
    IPhotoStorageService storage)
{
    public async Task<Result<PhotoUploadResult>> UploadAsync(Stream image, CancellationToken ct)
    {
        var variants = await optimizer.OptimizeAsync(image, ct);
        if (variants.IsFailure)
            return Result.Failure<PhotoUploadResult>(variants.Error);

        return await storage.UploadAsync(variants.Value, ct);
    }
}
```

## Image processing only

Applications that store files themselves can register just the image service, without `IPhotoStorageService` or storage settings:

```csharp
services.AddStangaNetLibMediaImageOptimization(o =>
{
    o.AllowedMimeTypes = ["image/jpeg", "image/png", "image/webp", "image/gif"];
    o.MaxSourcePixels = 40_000_000;
});
```

Settings are validated at startup; calling it more than once registers one service.

## Decompression bombs

A small, highly compressed file can declare huge dimensions and force a multi-gigabyte pixel buffer. Every method reads the width and height from the image header first and rejects the image with `Media.ProcessingFailed` when `width × height` exceeds `ImageSettings.MaxSourcePixels` (default 100,000,000; `0` disables the check). Nothing is decoded before the check.

## Orientation and thumbnails

Phone cameras usually store photos sideways and add an EXIF orientation tag. Since 2.2.0 every method (`ProcessAsync`, `ResizeAsync`, `ConvertToWebPAsync`, `CreateThumbnailAsync`) applies that tag before resizing, so the output pixels are upright. The encoders write no EXIF, so the result is never rotated a second time by a viewer.

When only a preview is needed, `CreateThumbnailAsync` returns one WebP image fitted within `ImageSettings.ThumbnailSize` at `ImageSettings.WebPQuality`, without producing the four JPEG variants of `ProcessAsync`:

```csharp
var thumbnail = await images.CreateThumbnailAsync(bytes, ct);
if (thumbnail.IsSuccess)
    await storage.SaveAsync($"thumbs/{id}.webp", thumbnail.Value.Data, ct);
```

`CreateThumbnailAsync` is a default interface method: custom `IImageOptimizationService` implementations keep compiling and throw `NotSupportedException` until they implement it.

## CI/CD

On push/PR to `main` and `workflow_dispatch`, the shared StangaNet workflow:

1. Restores, builds, and tests on .NET 10 and .NET 11
2. Packs the NuGet package (with symbols)
3. Publishes to GitHub Packages outside pull requests
4. Uploads the `.nupkg` as a build artifact
