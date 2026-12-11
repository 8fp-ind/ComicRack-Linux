# ComicRack Linux — 1.0 release checklist

## Release decision

A development preview is not a stable release. Do not publish a 1.0 tag until the release gates are satisfied on a single revision. The build record in NOTICE/BUILD-INFO.txt identifies the source and workflow. This checklist does not establish legal permission.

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
