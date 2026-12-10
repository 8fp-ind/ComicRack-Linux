# ComicRack native Linux port — development only

This directory is an incremental port of ComicRack Community Edition, not a replacement application or a complete Linux release. The Windows projects remain intact. Do not install this as a production comic manager.

## Build and smoke test
From the repository root, with .NET 10 SDK installed:
```sh
dotnet build Linux/ComicRack.Core.Tests/ComicRack.Core.Tests.csproj -c Release
dotnet run --project Linux/ComicRack.Core.Tests/ComicRack.Core.Tests.csproj -c Release --no-build
```
The GitHub Actions workflow Linux native core is intended to run the same commands on Ubuntu 24.04. A successful workflow is necessary but not sufficient for release.

## Initial code
- Original ComicNameInfo, YesNo and MangaYesNo sources are compiled by reference; the filename parser has minimal native text and configuration adapters. Configurable parser settings and parity with upstream text utilities remain to be tested.
- Signature detection recognizes ZIP, RAR4, RAR5, 7z and PDF independently of extension. Detection is not validation, decompression or rendering.
- ComicInfo XML can be edited in memory and serialized, preserving unknown elements and page records. ZIP metadata can be read regardless of file suffix. This does not yet modify comic archives on disk.
- Smoke tests cover these paths; do not claim they passed until a build run reports success.

## Release gates
- Port remaining upstream common utilities, localization, file watching and configuration; eliminate Windows dependencies from the engine.
- Read and validate all supported comic formats; preserve archives and metadata during edits, conversion and export. Test corrupt, encrypted, mislabeled and large files.
- Import original database and lists without loss, support smart lists and statistics, reading progress, grouping and duplicate detection, and verify reversible path mapping.
- Implement the original desktop layout in a native UI, keyboard shortcuts, full metadata editor and batch operations, asynchronous scraping with secure persisted credentials, cancellation and error recovery.
- Implement reader, bookmarks, page layout, zoom and caching; port file organizer and data manager, plugin/script host and compatibility APIs.
- Validate performance on 50,000+ entries and compatibility against representative ComicRack fixtures.
- Produce and test .deb and AppImage on Linux Mint; perform regression, upgrade and recovery testing. No version 1.0 tag until all required features pass.
- Resolve copyright and distribution permissions for the upstream decompiled source, dependencies, branding and bundled assets before distributing a release. See the upstream README; this port does not assert that those rights have been obtained.
