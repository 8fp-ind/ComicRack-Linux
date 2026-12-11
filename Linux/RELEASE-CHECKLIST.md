# ComicRack Linux — 1.0 release checklist

## Release decision

A development preview is not a stable release. Do not publish a 1.0 tag until the release gates are satisfied on a single revision. The build record in NOTICE/BUILD-INFO.txt identifies the source and workflow. This checklist does not establish legal permission.

## Three final development groups

### Group 3 — Feature completion

The native implementation now covers all six functional areas. See [FEATURE-COVERAGE.md](FEATURE-COVERAGE.md) for the concrete acceptance matrix and remaining legacy exceptions. Do not interpret native feature coverage as full original compatibility. Validation of the latest revision is still required.

- Organizer: named profiles, conditional/regex naming, counters, date and month formats, automatic issue padding, series bounds, required fields, issue/series value selection, in-place filename patterns, verified copy/relink/move/finalize, undo and CSV preview. Exact legacy transformation semantics, original folder exclusion mapping and exact localized legacy behavior remain partial; native date/month locale selection and offset preservation are implemented pending latest verification. Native source exclusions, nested selected-value folders and explicitly remembered choices are implemented; exact imported preferences remain partial.
- Data Manager: ordered nested profile imports, graphical hierarchy editor, safe calculation functions, collection and date metadata, original supported preferences, batch previews, error reporting and undo. Actual imported open count and furthest reading position are supported in Data Manager and script snapshots pending latest verification. Arbitrary Python Calc and several original host-only metadata fields remain unsupported.
- Desktop: configurable columns and saved workspaces, facets, natural sorting, list/cover/stack browsers, reader and metadata tools. Native left/right/hidden pane placement and width, plus supported original DisplayWorkspace columns/sort/pane visibility import are implemented; exact Windows docking, display settings and remaining view configuration are partial and latest CI is required.
- Archives: native reading, ZIP, ordinary uncompressed TAR and 7z edits with backups, verified conversion to CBZ with optional supported local metadata, including PDF rendering. The original SevenZipEngine metadata update format switch supports CBZ/CB7/CBT, now covered by native writers; run 48804209025 passed all four jobs. RAR/PDF embedded writes are outside that original format switch; use library-only edits or editable CBZ copies. Special TAR/7z features remain limited.
- Plugins: all 17 native hook adapters, portable Python/C# and a limited managed binary bridge; representative scripts and GUI adapters tested. Reading history and collection-status adapters are expanded; full Windows Forms/GDI, original host ABI and binary parity remain explicit gaps.
- Comic Vine: multi-run publisher-aware matching, exact-volume verification, credits, review, cancellation, retry and local key handling. Live API validation is a Group 2 requirement. Deferred variant covers and scan whitening remain outside scope.

### Group 2 — Testing, reliability and optimization

- Complete reproducible automated core/desktop/Mint/package verification on the same revision.
- Validate upgrade, uninstall, backup/restore, metadata changes, archive integrity and organizer recovery.
- Run synthetic scale tests and representative actual library and live metadata tests; distinguish simulated results from real-world results.

### Group 1 — Final release

- Resolve distribution permissions and corresponding-source/notice requirements.
- Finish physical desktop validation, real-world library migration and supported plugin verification.
- Verify DEB/AppImage checksums and source provenance, finalize user instructions and release notes, and tag only the verified release revision.

## Required verification

- Core tests, desktop GUI smoke tests, Debian package, AppImage and both Mint userspace jobs must pass on the release revision.
- On a physical Linux Mint desktop, install the DEB; launch from the menu and by opening a comic; verify single/double-page reading, resize, bookmarks and saved reading position.
- Make a separate backup of an actual library and original comics. Import a representative ComicRack database into the native application. Verify paths, IDs, reading lists, metadata and reading state; test 10,000–50,000 real records and a rescan.
- Test Data Manager previews, undo and profile import on copies. Verify Organizer copy, relink, recoverable move and finalization on disposable copies, not unique originals.
- In Tools > Test Comic Vine connection, use a valid personal API key. Confirm a successful connection, then match two distinct runs and review/apply metadata to the library only. Test cancellation and reopening. Never include the key in a bug report or CI log.
- Verify upgrade and uninstall preserve user data; test restore from backup. The container tests exercise reinstall and removal preservation, not a migration from every historic release.
- Verify representative original plugins and document unsupported Windows Forms/GDI/host features; do not claim full compatibility until established.
- Verify all source and dependency redistribution permissions, notices and corresponding-source obligations before public stable distribution.

## License provenance

The repository root LICENSE.txt contains GPL version 2. ComicRack/Output/License.txt contains a separate freeware notice limiting distribution form. The upstream README describes decompiled code. The native core directly compiles upstream ComicNameInfo.cs, YesNo.cs and MangaYesNo.cs. These facts do not establish that the original copyright owner authorized all redistribution. Preserve both notices; obtain qualified review or explicit rights-holder permission before stable public release. No statement here resolves the conflict.

## Test report

Record date, exact source commit, operating system and desktop version, package checksum, each test result, and remaining defects. Do not include API keys, personal comic filenames or library contents in public reports.
