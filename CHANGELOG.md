# Changelog

All notable changes to **StangaNetLib.Media** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]


## [2.4.0] - 2026-12-22

### Added
- `AddStangaNetLibMediaImageOptimization(Action<ImageSettings>?)`: registers only `IImageOptimizationService` with settings validated at startup, without photo storage or storage settings.

### Changed
- `ImageSettingsValidator` rejects a negative `MaxSourcePixels`.

## [2.3.0] - 2026-12-22

### Added
- `ImageSettings.MaxSourcePixels` (default 100,000,000; `0` disables): images whose header declares more pixels are rejected with `Media.ProcessingFailed` before decoding, in every method.

### Security
- Decompression-bomb guard: a small file can no longer force a huge pixel allocation.

## [2.2.0] - 2026-12-22

### Added
- `IImageOptimizationService.CreateThumbnailAsync`: one WebP thumbnail fitted within `ImageSettings.ThumbnailSize` at `ImageSettings.WebPQuality`. Default interface method: custom implementations keep compiling and throw `NotSupportedException` until they implement it.

### Fixed
- EXIF orientation is now applied in every method, so photos stored sideways by phone cameras are no longer output rotated or mirrored.

## [2.1.0] - 2026-12-18

### Security
- `ResizeAsync` and `ConvertToWebPAsync` decode only formats listed in `ImageSettings.AllowedMimeTypes` (detected from magic bytes, then checked against the codec). Previously any decodable format — including TIFF — reached the decoder. Rejected input fails with `Media.ProcessingFailed`.
- Remove `SixLabors.ImageSharp` 3.1.12 and its high-severity TIFF decoder advisory (GHSA-v76p-62qx-wwq2).

### Changed
- Image processing uses SkiaSharp 4.159.0 (MIT) instead of ImageSharp; Linux native assets (`SkiaSharp.NativeAssets.Linux.NoDependencies`) ship with the package. Public API unchanged; encoded bytes differ slightly (mipmapped linear downscaling instead of Lanczos3).
- JPEG variants of images with transparency are flattened onto white instead of black.

### Deprecated
- `ImageSettings.EnableProgressiveJpeg` is ignored and marked `[Obsolete]`: the SkiaSharp JPEG encoder writes baseline JPEG only.

## [2.0.0] - 2026-12-18

### Removed
- **Breaking:** drop the `net8.0` and `net9.0` target frameworks — .NET 8 and .NET 9 reached end of support on 2026-11-10. Projects on .NET 8/9 can keep using 1.1.1; the 1.x line is deprecated and receives no further updates.

### Changed
- Target `net10.0` and `net11.0`; build with .NET SDK 11. No public API changes.
- Update dependencies: `Azure.Storage.Blobs` 12.27.0 → 12.30.2, `Microsoft.Extensions.Configuration.Abstractions` 8.0.0 → 10.0.16, `Microsoft.Extensions.DependencyInjection.Abstractions` 8.0.2 → 10.0.16, `Microsoft.Extensions.Options` 8.0.2 → 10.0.16, `Microsoft.Extensions.Options.ConfigurationExtensions` 8.0.0 → 10.0.16, `StangaNetLib.Storage` 1.1.1 → 2.0.0.
- Update test dependencies.

## [1.1.1] - 2026-12-18

### Changed
- Update dependencies: `Azure.Storage.Blobs` 12.22.2 → 12.27.0, `StangaNetLib.Storage` 1.0.1 → 1.1.1.
- Update test dependencies and align repository tooling (EditorConfig, .gitattributes, .gitignore, Directory.Build.props).

## [1.1.0] - 2026-10-23

### Added
- `PhotoValidator` is wired into `ImageOptimizationService.ProcessAsync` before decoding.
- Stricter WebP magic-byte check (`RIFF` + `WEBP` at offset 8).

### Changed
- Local photo storage documented as a supported local-only / self-hosted profile.

## [1.0.2] - 2026-10-23

### Changed
- Add `net10.0` target framework alongside `net8.0` and `net9.0`.
- Require .NET SDK 10 (global.json) to multi-target `net8.0` / `net9.0` / `net10.0`; opt in Microsoft.Testing.Platform as the `dotnet test` runner.

## [1.0.1] - 2026-10-18

### Fixed
- Depend on `StangaNetLib.Storage` 1.0.1 (ME 8.x graph). The feed's Storage 1.0.0 nuspec pulled ME 10.x / Azure.Storage.Blobs 12.29.x and caused NU1605 downgrade errors under `TreatWarningsAsErrors`.

## [1.0.0] - 2026-10-17

### Added
- Multi-variant image optimization (JPEG/WebP) via SixLabors.ImageSharp.
- Magic-byte photo validation and size checks (`PhotoValidator`).
- Photo storage: local filesystem, Azure Blob, null, and `StangaNetLib.Storage`-backed.
- DI registration (`AddStangaNetLibMedia` / local / storage-backed) with options validators.
- Dual targeting `net8.0` / `net9.0`, XML docs, symbols (`snupkg`), package icon, and MSBuild consumer metadata stamp.
- Depends on `StangaNetLib.Storage` 1.0.0 (brings `StangaNetLib.Core`); Microsoft.Extensions.* pinned to 8.x.
- SixLabors.ImageSharp 3.1.12 (last version without commercial license MSBuild gate).
- CI via shared StangaNet reusable workflow (push / PR / manual; publish outside PRs).

[Unreleased]: https://github.com/StangaNet/StangaNetLib.Media/compare/v2.4.0...HEAD
[2.4.0]: https://github.com/StangaNet/StangaNetLib.Media/compare/v2.3.0...v2.4.0
[2.3.0]: https://github.com/StangaNet/StangaNetLib.Media/compare/v2.2.0...v2.3.0
[2.2.0]: https://github.com/StangaNet/StangaNetLib.Media/compare/v2.1.0...v2.2.0
[2.1.0]: https://github.com/StangaNet/StangaNetLib.Media/compare/v2.0.0...v2.1.0
[2.0.0]: https://github.com/StangaNet/StangaNetLib.Media/compare/v1.1.1...v2.0.0
[1.1.1]: https://github.com/StangaNet/StangaNetLib.Media/compare/v1.1.0...v1.1.1
[1.1.0]: https://github.com/StangaNet/StangaNetLib.Media/compare/v1.0.2...v1.1.0
[1.0.2]: https://github.com/StangaNet/StangaNetLib.Media/compare/v1.0.1...v1.0.2
[1.0.1]: https://github.com/StangaNet/StangaNetLib.Media/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/StangaNet/StangaNetLib.Media/releases/tag/v1.0.0
