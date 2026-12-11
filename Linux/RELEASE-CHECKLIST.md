# ComicRack Linux — 1.0 release checklist

## Release decision and scope freeze

The project owner's December 11, 2026 direction is to release a working native Linux 1.0 before pursuing exhaustive Windows compatibility. Essential features are implemented. Freeze new features; make only release-blocking bug fixes, reliability improvements, documentation and packaging changes. Do not publish a stable 1.0 tag before the remaining release gates pass. The build record in NOTICE/BUILD-INFO.txt identifies the exact source revision. This checklist does not establish legal permission.

## Group 3 — Essential feature implementation: complete

The required native workflows are implemented and the latest feature revision, 3610987502e35aa0ef1956e80282114babce10b8, passed core, desktop and both Mint userspace jobs in [run 48806865628](https://github.com/8fp-ind/ComicRack-Linux/actions/runs/48806865628).

- Library: scan/rescan, search, filters, cover/stack browsing, editable metadata, batch operations, reading and smart lists, database import, backup and restore.
- Reader: CBZ/ZIP, CBR/RAR, CB7/7z, CBT/TAR and supported PDF; navigation, zoom, single/double pages, bookmarks and persistent reading progress.
- Metadata: manual and batch edits, Comic Vine lookup/review, local overrides, and embedded writes with backups in supported ZIP/TAR/7z files.
- Organizer and Data Manager: native templates/profiles, preview, verified file operations, rules, undo and cancellation.
- Desktop and plugins: native Avalonia interface, saved workspaces, portable Python/C# support and documented compatibility limits.
- Packaging: installable x64 DEB and AppImage.

Feature completeness here means the native workflows above exist, not that every original Windows feature is reproduced. All remaining historical parity requests are explicitly deferred.

## Group 2 — Release-blocking testing and reliability: owner acceptance received

- [x] Core, graphical desktop, archive and plugin regression suites; latest feature revision passed.
- [x] Mint 21.3 and 22.3 userspace install, launch, reinstall and uninstall tests; package checksum and data preservation checks passed.
- [x] Synthetic 50,000-record library and preflight tests.
- [x] Strengthened package lifecycle acceptance: load a populated disposable library through the normal installed desktop startup, validate its saved list, metadata and reading state, and verify byte-identical library/comic contents before and after reinstall and removal in both Mint containers. Implemented in run [48809197928](https://github.com/8fp-ind/ComicRack-Linux/actions/runs/48809197928); all four automated jobs passed.
- [x] Owner tested the RC1 DEB and reported “all works” on December 11, 2026. This is owner-reported acceptance, not independent inspection of the machine.
- [x] Owner reported overall success after being asked to test opening comics, library import and Comic Vine retrieval. No individual live-service results or credentials were supplied; this is general owner acceptance, not a separately documented live test.
- [x] Owner reported overall success following the library-import acceptance request; exact import size, rescan and individual results were not supplied. The synthetic 50,000-record test remains the documented scale evidence. No blockers were reported.

## Group 1 — Final packaging and release: in progress

- [ ] Verify source/dependency redistribution rights and corresponding-source notices before public stable distribution.
- [x] RC1 versioning, package provenance, core/desktop/Mint tests and actual upgrade from 0.1.0 verified in [run 48810072054](https://github.com/8fp-ind/ComicRack-Linux/actions/runs/48810072054). The DEB and AppImage are available as verified release candidate artifacts.
- [ ] Prepare a final-numbered 1.0.0 qualification build for owner testing and rerun required automated tests, including an upgrade from RC1. Numbering alone is not release approval; no public stable tag until distribution clearance.
- [ ] Confirm the final package installs and starts on the real Mint system; publish release notes with limitations and tag only the verified revision.

## Release handoff — no further feature development required

The owner has reported successful RC1 testing. Final-numbered build qualification and distribution clearance remain. Automated fixtures cannot prove access to a personal Comic Vine account or the behavior of an actual private library. The owner used the RC1 installer; see the [verified RC1 DEB](https://github.com/8fp-ind/ComicRack-Linux/actions/runs/48810072054/artifacts/16536875899). Report pass/fail for the short procedure below, the output of `comicrack-linux --version`, and any errors with private paths removed. Do not send the API key or comic contents. The license provenance conflict below requires separate clearance. No stable tag is authorized by automated tests alone.

## Short real-desktop acceptance procedure

Use copies of comics and a separate database backup. Do not test destructive operations on unique originals.

1. Install the DEB and launch from the Mint menu. Open a comic from the file manager.
2. Add a small representative folder; scan, rescan, search, open CBZ/CBR, read a page, change layout/zoom, add a bookmark, close/reopen and confirm progress.
3. Import a copy of an existing ComicRack database; check representative metadata, reading lists, mapped paths and reading state. Confirm backup and restore.
4. Batch edit a few books, preview Data Manager rules and undo; write embedded metadata to disposable supported archives; verify pages still read. Preview Organizer, copy/relink disposable files and verify recovery.
5. Test Comic Vine using a personal key, review matches for two runs, apply locally, restart and verify saved settings and metadata. Do not share the key.
6. Report any failure, operating system/desktop version and exact source/package version. No personal comic filenames, contents or credentials in public reports.

## Post-1.0 backlog — not release gates

- Full Windows Forms/GDI, original plugin binary ABI and unrestricted host API parity.
- Arbitrary executable Python Calc within Data Manager profiles; existing bounded calculations and explicitly invoked scripts remain available.
- Exact legacy workspace/docking/display configuration, all historic matchers and original Organizer settings/locale/path semantics.
- Less common archive features, additional export formats, RAR/PDF embedded editing (not original embedded-write formats).
- Optional League of Comic Geeks variant cover provider and scan whitening/brightness enhancement.
- Additional polish, expanded plugin catalog and performance improvements beyond the tested release requirements.

See [FEATURE-COVERAGE.md](FEATURE-COVERAGE.md) for implementation history. Earlier entries describe the former full-parity scope and are not additional release gates.

## License provenance

The repository root LICENSE.txt contains GPL version 2. ComicRack/Output/License.txt contains a separate freeware notice limiting distribution form. The upstream README describes decompiled code. The native core directly compiles upstream ComicNameInfo.cs, YesNo.cs and MangaYesNo.cs. These facts do not establish that the original copyright owner authorized all redistribution. Preserve both notices; obtain qualified review or explicit rights-holder permission before stable public release. No statement here resolves the conflict.
