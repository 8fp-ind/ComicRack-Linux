# ComicRack Linux 1.0 — final qualification notes

**Status: final-numbered 1.0.0 qualification build.** The owner reported successful RC1 testing on December 11, 2026. Public stable release approval is pending. Essential features are frozen. See [RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md) for release blockers and [FEATURE-COVERAGE.md](FEATURE-COVERAGE.md) for detailed implementation history.

## What's included

- Native Avalonia Linux desktop; Wine is not required.
- Local comic library, recursive scans, incremental rescans, searchable metadata, cover/stack browsing, filters, saved workspaces, static and smart reading lists.
- Reader for supported CBZ/ZIP, CBR/RAR, CB7/7z, CBT/TAR and PDF files; single/double-page layout, zoom, right-to-left reading, bookmarks and saved reading position.
- Manual and batch metadata editing, Comic Vine search and reviewed matching across multiple series, library-only overrides, embedded ComicInfo updates in supported ZIP/TAR/7z archives, and verified CBZ conversion.
- Data Manager rules and previews, Organizer templates and verified copy/relink/recovery operations, and library backups.
- Supported original ComicRack XML library/list import and a subset of original Organizer, Data Manager and workspace settings.
- Portable Python and C# plugin support with documented limitations.

## Install and upgrade

Target: x86-64 Linux Mint 21.3 or 22.3. Automated userspace tests are not a substitute for actual desktop validation. Download the successful 1.0 qualification package artifact from GitHub Actions, extract its ZIP and verify the checksum:

```sh
sha256sum -c SHA256SUMS
sudo apt install ./comicrack-linux-preview_1.0.0_amd64.deb
comicrack-linux --version
```

The expected application version is `1.0.0`. The DEB retains the `comicrack-linux-preview` package identity for an in-place upgrade from 0.1.0 or RC1; no parallel installation or library migration is intended. The normal data directory is `${XDG_DATA_HOME:-$HOME/.local/share}/comicrack-linux`. Back it up with the application closed before upgrading. The DEB installs required system dependencies; AppImage users need system PDF and 7z tools for those functions.

To remove the qualification build without intentionally removing your library:

```sh
sudo apt remove comicrack-linux-preview
```

## Known limitations

- Full Windows Forms/GDI plugin and legacy binary ABI compatibility is not included; execute only trusted scripts. Plugin workers are not a security sandbox.
- Some original smart-list matchers, workspace settings and Organizer/Data Manager semantics are unsupported. Arbitrary executable Python Calc is not automatically evaluated by Data Manager.
- RAR/PDF embedded metadata editing is not supported. Use library-only edits or explicit CBZ conversion. Special/encrypted archives may be unsupported.
- Comic Vine requires a valid personal API key and is subject to provider availability and rate limits. The owner reported overall acceptance; individual live-service results were not supplied.
- League of Comic Geeks, variant-cover retrieval and scan whitening are deferred until after 1.0.

## Release verification

The final tag and stable package must not be published until the exact candidate revision passes automated tests, physical-desktop acceptance, representative library import/rescan, live metadata verification and source/dependency redistribution clearance. The build's NOTICE/BUILD-INFO.txt records its source and workflow. Preserve all notices. These notes do not establish permission to redistribute the original code.
