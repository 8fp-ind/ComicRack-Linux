# ComicRack native Linux port — development only

This directory is an incremental port of ComicRack Community Edition, not a replacement application or a complete Linux release. The Windows projects remain intact. Use only disposable copies of comic files; this is not a production comic manager.

## Build and smoke test
From the repository root, with .NET 10 SDK installed:
```sh
dotnet build Linux/ComicRack.Core.Tests/ComicRack.Core.Tests.csproj -c Release
dotnet run --project Linux/ComicRack.Core.Tests/ComicRack.Core.Tests.csproj -c Release --no-build
```
The GitHub Actions workflow Linux native core is intended to run the same commands on Ubuntu 24.04. A successful workflow is necessary but not sufficient for release.

## Desktop development preview (0.1.0)

The native Avalonia desktop application is in `ComicRack.Desktop`. Launch with:
```sh
dotnet run --project Linux/ComicRack.Desktop/ComicRack.Desktop.csproj
```
The Linux native core workflow builds, opens the desktop in a virtual X11 display, and publishes an x64 self-contained .deb and tar.gz as development artifacts. The first desktop build and window startup passed in run 48563698844. The package is targeted at Ubuntu 24.04 / Linux Mint 22-class dependencies; installation on an actual Mint system has not been verified. Artifacts expire after seven days.

Implemented preview capabilities:
- Recursively scan local folders for comic archives, preserve per-file error messages, merge by path and persist a JSON library under XDG_DATA_HOME (default ~/.local/share).
- Search and filter the library, multi-select comics, mark read/unread.
- Edit selected scalar metadata fields with explicit per-field checkboxes and original-file backups, for ZIP-based files only.
- Display archive image pages with navigation and saved reading position; PDF reading uses native Poppler tools; advanced reader controls are described below.
- Comic Vine lookup by series title or explicit volume ID, paginated issue matching, optional issue-detail credits, field selection, fill-empty mode, review and cancellable requests. Optional owner-only API key file (plaintext, not a keyring). Library-only saving supports any format; embedded writes support ZIP-based files with backups. Mock HTTP tests exercise request encoding, search, pagination and credit mapping; no live API-key integration test has been performed.
- Library persistence, matching and synthetic 50,000-record tests are included; check the most recent CI run for results. This does not establish interactive performance with 50,000 real comics.

Database and list migration now supports uncompressed ComicDatabase/ComicLibrary XML book records, explicit Windows-to-Linux root mapping, IDs, basic metadata, reading position and read threshold. Original per-book XML is retained in the local library; the source database is not modified. Existing local records win on path/ID collisions. Missing files and unsupported rule types are flagged. Static database lists and .cbl lists preserve issue order; .cbl matches by ID or unique series/number/year/volume/format. Basic smart lists support four text operators, AND/OR imported rules and negation. Unsupported groups, base-list dependencies, filters, limits and unknown operators are retained but not evaluated. Folder hierarchy is represented by flattened names. The UI can create and edit multi-rule smart lists (AND/OR, negation, case sensitivity, numeric range, regex, list membership and deterministic maximum results), and create, add to, remove from, reorder and delete static lists. The native rule engine supports nested rule groups, but nested upstream group migration and graphical nested-rule editing are not yet implemented. Full migration parity with real user databases is not verified.

The desktop library browser now has a multi-column details view, series and publisher filters, sort options and a selected-comic cover preview. The cover-browser window offers individual cover grids and series/volume/publisher stacks with 36 tiles per page and bounded asynchronous image loading. Clicking a stack selects its issues in the existing filtered details view for batch operations. It is not an exact reproduction of the original UI.

The expanded metadata editor exposes the upstream ComicInfo scalar fields, validates numeric and enum values, shows shared versus mixed field values, and offers explicit library-only overrides for any archive format. Library-only changes survive rescans and do not alter archives. Embedded writes remain ZIP-only with backups; structured page metadata, original database-only fields and full Data Manager semantics remain unfinished. A successful explicit embedded edit clears matching local overrides; interrupted batch edits may retain local overrides.

The organizer creates previewable copy destinations using customizable metadata templates, sanitizes path components, checks symlinked destination parents and refuses overwrite collisions. Optional SHA-256-verified relinking updates the original record's path while preserving IDs and list membership. It never moves or deletes originals. Exact duplicate candidate reporting groups equal-length files by SHA-256; inaccessible files are skipped. Symlinked destination folders, concurrent filesystem changes, and ownership/attribute preservation are not yet fully validated. Use a dedicated destination folder and test copies.

The reader now includes window fit, actual size, 150% and 200% zoom, two-page spreads, right-to-left order, keyboard navigation, page jumps, fullscreen and local bookmarks. Reading direction and bookmarks persist in the library. The desktop startup test does not exercise all reader interactions.

Batch CBZ conversion creates new ZIP archives through SharpCompress, preserves original files and entry contents, rejects unsafe paths, duplicate entry names and existing destinations, and imposes extraction limits. It does not preserve every archive attribute or perform image transcoding. ZIP, TAR and actual 7-Zip fixtures are covered; real RAR conversion tests are still needed. For true RAR files, use library-only metadata editing or convert a copy to CBZ before editing embedded metadata.

Original visual layout, full plugin compatibility, upstream smart-list rule parity, complete database migration, full Data Manager and Organizer functionality, and RAR writes remain unfinished. Debian and AppImage preview builds have been tested on Ubuntu CI. No release tag or production distribution authorization is claimed.

## Initial code
- Original ComicNameInfo, YesNo and MangaYesNo sources are compiled by reference; the filename parser has minimal native text and configuration adapters. Configurable parser settings and parity with upstream text utilities remain to be tested.
- Signature detection recognizes ZIP, RAR4, RAR5, 7z and PDF independently of extension. Detection is not validation, decompression or rendering.
- The archive reader uses the same SharpCompress version as ComicRackCE. It lists image entries in natural filename order, reads individual pages with size limits, and reads root ComicInfo.xml without extracting paths to disk. ZIP and TAR integration fixtures are included; actual RAR4/RAR5 and 7z fixtures still require validation. PDF rendering uses Poppler, with a bounded page size and subprocess time limit; encrypted/password-protected PDFs and embedded PDF metadata editing are not implemented.
- The metadata writer edits a temporary sibling copy of ZIP archives, preserves untouched metadata, retains an original-byte backup by default, and replaces the original only after a successful edit. It handles mislabeled ZIP/CBR files. True RAR, 7z and TAR writes are not implemented. Filesystem ownership, ACLs, extended attributes, hardlinks, concurrent external edits and all ZIP-specific features have not been validated; use only disposable test copies for now.
- Batch editing runs off the caller thread, deduplicates paths, reports individual file errors and supports cancellation between and during file copies. A cancelled batch may already have committed some edits; it is not an all-or-nothing transaction.
- Initial core smoke tests passed in workflow run 48560866911. The expanded integration tests have been added; check the latest workflow before claiming their success.

## Release gates
- Port remaining upstream common utilities, localization, file watching and configuration; eliminate Windows dependencies from the engine.
- Read and validate all supported comic formats; preserve archives and metadata during edits, conversion and export. Test corrupt, encrypted, mislabeled and large files.
- Import original database and lists without loss, support smart lists and statistics, reading progress, grouping and duplicate detection, and verify reversible path mapping.
- Implement the original desktop layout in a native UI, keyboard shortcuts, full metadata editor and batch operations, asynchronous scraping with secure persisted credentials, cancellation and error recovery.
- Implement reader, bookmarks, page layout, zoom and caching; port file organizer and data manager, plugin/script host and compatibility APIs.
- Validate performance on 50,000+ entries and compatibility against representative ComicRack fixtures.
- Produce and test .deb and AppImage on Linux Mint; perform regression, upgrade and recovery testing. No version 1.0 tag until all required features pass.
- Resolve copyright and distribution permissions for the upstream decompiled source, dependencies, branding and bundled assets before distributing a release. See the upstream README; this port does not assert that those rights have been obtained.

## PDF and cover-browser verification

Install `poppler-utils` for PDF rendering, and `p7zip-full` for fixture-based core tests. The Debian package now depends on Poppler. PDF scanning detects page counts, and pages render as PNG via `pdftoppm`; no PDF-to-CBZ conversion or direct PDF metadata editing is implemented. PDF raster size is capped at 2400 pixels per side in the reader, with smaller previews. The workflow includes actual PDF and 7-Zip fixtures plus a graphical cover and stack thumbnail test. An installed-package launch test has been added; check the latest run for its result. Ubuntu 24.04 CI does not replace real Linux Mint testing.

## Data Manager and portable packaging

The native Data Manager supports named reusable presets, AND/OR conditions, multiple ordered actions, and a per-field dry-run preview on selected comics. Actions include set, set-if-empty, clear, copy field, text and regex replacement, append unique list items, remove list item and trim. All resulting fields are validated before applying. Changes are library-only and persist across rescans; the last successful batch has a persistent undo journal which refuses to overwrite subsequent edits. Original ComicRack Data Manager configuration/plugin import, nested condition editing, automatic scheduled rules and writing rule results directly to embedded archives remain unimplemented. Undo covers only the most recent successful batch and is not a substitute for a backup.

The new AppImage script uses version-pinned appimagetool and type2 runtime downloads with checksum verification. It includes the self-contained .NET desktop output, not all native system dependencies. PDF rendering still requires host Poppler tools. The CI workflow keeps the verified Debian artifact separately and builds and tests an x64 AppImage with extract-and-run mode. AppImage FUSE launch, portability across Linux distributions and actual Mint installation still need validation. Do not distribute as a final release until feature parity and source distribution rights are resolved.

## Metadata synchronization

The desktop can write library-only overrides to selected ZIP-based archives using original-file backups. Successful writes clear the corresponding overrides; unsupported formats retain them. The Data Manager undo journal is cleared when synchronization succeeds because its previous undo records no longer describe the local-only state. The organizer supports a custom folder/filename template with fields such as {Series}, {Number}, {Year} and {FileName}; the source extension is retained. Optional relinking verifies SHA-256 before updating library paths. Original files remain in place, and rescanning their old location can add duplicates. Concurrent filesystem races, full move/delete workflows and the original Organizer plugin's configuration import are not implemented.

## Legacy scripting and library recovery

The desktop discovers original-style Python annotations (#@Name, #@Hook, #@Description) and explicitly invokes supported Books hooks using the same IronPython 2.7.4 runtime referenced upstream. Scripts run in a separate child process with a two-minute timeout, against a partial ComicBook scalar metadata adapter. The resulting changes are validated and previewed before applying to the local library; Data Manager can undo the last applied script batch. **This is not a security sandbox:** trusted scripts can access files and network resources with the same user permissions as the application. Never execute unknown scripts. No automatic hooks run. ComicRack.App, Windows Forms, Python standard library completeness, enum compatibility, custom fields, original .crplugin package management, C# plugins and other hooks remain unported. The CI script smoke test exercises a synthetic Python 2 Books command; actual third-party plugins still require compatibility testing.

Library backup and restore preserve book IDs, metadata overrides, reading progress, lists and rule presets. Recovery validates the snapshot before replacing the active library and copies the original raw database to a separate recovery folder, including a corrupted database. Backup excludes comic archive contents and the separate API key file. Restore works even when normal startup cannot load the database. Real-world upgrade, multi-instance concurrency, automatic rotation and filesystem failure recovery are still outstanding.

## Incremental rescanning and library maintenance

The desktop now remembers scan roots, supports multiple folders, and skips previously inspected files when size and last-write timestamp are unchanged. Use Full rescan when external metadata changes may not change these fingerprints. Unreadable records retain previously known metadata. Missing records are never silently removed. Library maintenance can report inaccessible paths, find unique filename candidates under a replacement folder, and relink explicitly selected records while preserving IDs and reading state. Candidate matching is by filename only, not content verification. Removal of selected records creates a library backup and never deletes the comic files. A grouped menu bar, compact toolbar, Ctrl+F/F2/F5 shortcuts and library statistics reduce the clutter of the prior preview. These are usability improvements rather than an exact replica of the original Windows interface.

## Expanded original database and smart list compatibility

Import now accepts original ComicRack ZIP backups containing a root ComicDb.xml, as well as uncompressed database XML. Explicit scalar metadata from the original database is preserved as local overrides on rescans. Nested AND/OR matcher groups and negation are supported, with expanded string operators and selected numeric matchers verified against upstream definitions. Unknown operators, dynamic field references, base-list dependencies and advanced upstream limits remain flagged rather than silently approximated. The native editor now offers recursive rule groups. CBL export writes a resolved ordered issue snapshot (not a translation of smart rules), refuses overwrite, and includes comic IDs and identifying metadata. Round-trip tests are included; actual upstream import testing remains necessary.

The IronPython worker now sets explicit UTF-8 runtime streams and uses Python-native metadata proxy objects to avoid Windows-only COM binding. The proxy exposes scalar attributes but does not offer actual CLR ComicBook objects, .NET enum properties, or the full ComicRack environment. The latest worker change requires successful end-to-end validation before claiming runtime support.

## Page editing and archive verification

Edit > Edit comic pages opens a page list and image preview for ZIP-based comics. Stage page type, bookmark text and DoublePage attributes, then save the staged changes in a backup-preserving ZIP transaction. Page numbers follow natural image filename order; the editor does not reorder, delete, crop or rotate image bytes. Existing unrelated XML attributes and elements are retained. The reader does not yet use all page annotations for layout. Synthetic stored RAR4 and RAR5 fixtures are generated by the tests to exercise reading and conversion; compressed, solid, encrypted and multipart RAR coverage remains outstanding. Original RARs cannot be rewritten in place.

The script runtime has been updated from upstream's .NET Framework-era IronPython 2.7.4 to IronPython 2.7.12, which offers .NET Standard support while retaining Python 2 syntax. Script execution remains experimental until the mandatory worker test passes; actual third-party plugin compatibility requires further work.

## Page export and annotation-aware reader

Edit > Reorder / export pages permits moving or omitting pages in a new CBZ, exporting one image, and converting selected PDF pages to a raster CBZ. The original stays unchanged, image bytes from archives are copied without transcoding, and selected ComicInfo page attributes and preferred cover index are remapped. The new CBZ contains image pages and ComicInfo only; other archive files are not copied. PDF export rasterizes at the reader's bounded resolution. Existing destinations are rejected. The reader honors front/back cover and double-page annotations when pairing pages, incorporates embedded bookmark indexes, and cover previews select the preferred or tagged cover. Graphical reader tests exercise actual image decoding, spread navigation, RTL and zoom. Physical rotation/cropping, pixel editing, all upstream page positioning semantics and real Mint testing remain incomplete.

The preceding complete CI run 48635805246 passed the Python 2 metadata worker test with IronPython 2.7.12, stored RAR4/RAR5 reading and conversion fixtures, page metadata edits, Debian and AppImage builds. This validates the limited Books hook, not compatibility with arbitrary third-party plugins or their Windows-specific APIs.

## Archive integrity and library protection

Tools > Verify archive integrity performs a read-only batch pass through supported archives and renders PDF pages. ZIP and RAR entries are checked against CRC32 and decompressed length; other recognized archive formats are checked for readable streams and length (not all format-specific checksum algorithms are covered). Standard TAR signatures are recognized. The CI job fetches four compressed/solid RAR fixtures from SharpCompress 0.50.4 (MIT-licensed upstream project) and verifies each Git blob hash before exercising them; fixture binaries are not shipped in the application. Encrypted and multipart archives remain unsupported or unverified.

A cooperative exclusive lock protects the local library against a second desktop instance writing or restoring it. The second instance opens read-only; close other instances and restart to obtain write access. Active operations are cancelled on an attempted close and the window stays open until the operation finishes. Before the first successful save on each UTC day, the prior committed database is copied and validated under automatic-backups. Automatic snapshots are retained without deletion; users should periodically manage their disk usage. These safeguards do not protect against unrelated software modifying files or non-cooperating processes. The complete preceding build 48637262590 passed core, graphical reader, script, Debian and AppImage tests.

## Plugin packages and portable Data Manager presets

Tools > Install plugin package accepts trusted ZIP-based .crplugin archives. Extraction rejects unsafe paths, symlinks, duplicate names and oversized files. Installed commands are discovered from Python annotations without execution; Tools > Run installed plugin explicitly selects a supported Books hook and uses the existing metadata preview/undo workflow. This is partial package compatibility, not a security sandbox; scripts run with the user's permissions. Windows-specific dependencies, original package upgrades/uninstall, automatic hooks and C# plugin APIs are not yet supported.

Data Manager can import and export its native versioned JSON presets. Imported rules receive new IDs to avoid overwriting existing presets. Original Data Manager configuration format and nested condition editing remain outstanding. Solid archive page/metadata reads now consume preceding entries sequentially; the new compressed RAR regression test identified the original random-access issue. The fix requires CI verification. Solid archive random page access can be slower for late pages.

## Library navigation and transactional metadata batches

The library now shows saved lists directly in the sidebar, supports right-click actions, adds sorting by writer, genre and page count, searches extended metadata, and debounces quick-search input. Scan folders can be removed from the remembered folder list without removing any comic records. Smart-list regex timeouts are reported instead of propagating from the UI refresh. Data Manager condition groups can be edited recursively with AND/OR, negation and case sensitivity. Batch application and undo roll back in-memory field changes and the last undo journal when database persistence fails; script metadata changes use the same batch path. Preset save and delete also restore the prior preset list on save failure. Tests exercise failure callbacks and the graphical Data Manager nested-condition workflow. These improvements are not full original interface replication or an original Data Manager configuration importer. The preceding successful build 48643507580 verified limited plugin package installation and native preset exchange.

## Pixel editing in exported comics

Edit > Reorder / export pages now stages nonnegative crop margins in original-image pixels and clockwise rotation in 90-degree increments. It previews the transformed image and blocks export while a staged edit is invalid or unverified. The source archive remains unchanged. Unedited pages retain their exact original bytes; edited pages are encoded as lossless PNGs and their image dimensions, size and spread attributes are refreshed in ComicInfo. Stale image keys and rotation attributes are removed. The editor limits input to 40 megapixels, rejects animated images rather than dropping frames, and leaves unsupported codecs unedited. Embedded image metadata such as EXIF and color profiles is not promised to survive re-encoding. The image export contains only the selected page images and ComicInfo, not arbitrary source archive entries. CI includes native pixel color placement assertions and a graphical page editor regression test. Previous interface and Data Manager build 48644811455 passed all jobs. Latest pixel-editing builds must pass before release.

## Large-library performance

Cover thumbnails are now cached under XDG_CACHE_HOME (or ~/.cache)/comicrack-linux/covers-v1, with source path, byte length, last-write timestamp and requested width in the cache key. Cached thumbnails are reused across sessions, refreshed when the source fingerprint changes, regenerated if corrupt, and periodically pruned toward a 512 MiB budget. The cache is disposable, best-effort, and does not modify archives or the database. A changed archive with exactly the same size and timestamp may require clearing the cache manually. The browser now filters before sorting, and coalesces selection-driven preview requests. CI reports merge, save, validated load, filter and sort timings for 50,000 synthetic database records; these are not measurements of real archive scans or performance on a user's Linux Mint machine. The preceding graphical page editor build 48645534954 passed all jobs. Cache and scale regression builds are pending verification.

## Plugin runtime dependencies and package management

The embedded IronPython 2.7.12 runtime now includes the matching IronPython.StdLib package and looks for the bundled Lib directory and the selected script's directory. The mandatory script fixture imports re, json and a package-local helper module. Tools > Manage installed plugins lists discovered commands and supports reversible enable/disable via managed directory renaming. Disabled packages remain on disk and are excluded from the runnable package list. No plugin code is executed by the manager. This remains limited to explicitly invoked trusted Books hooks; legacy Python 2 is retained for compatibility, not as a security sandbox or a supported general-purpose Python environment. Original C# plugins, Windows Forms and full ComicRack host APIs remain unsupported. The previous persistent cache build 48645996187 passed both CI jobs.

## Isolated legacy Python and native C# scripts

The expanded IronPython standard-library fixture exposed a .NET 10 ICustomTypeDescriptor compatibility failure. Python execution has been moved to a separate self-contained .NET 8 executable under legacy-worker in the published package. The desktop stays on .NET 10. Both executables must be packaged together; the worker uses the same JSON protocol and shared scalar field definitions. The CI test still requires standard-library and package-local module imports rather than masking the failure. The new Tools > Run native C# script command accepts a trusted .cs file containing exactly one public static void Update(ComicRack.Linux.Desktop.ScriptComicBook[] books) method, compiles it with Roslyn, and runs it in a separate process before metadata preview, transactional commit and undo. This is a native adapter, not binary compatibility with the original DotNetPlugin or .csplugin contracts. Both script paths run with the user's permissions, not in a security sandbox. The latest worker and C# builds require verification. The previous 50,000-record benchmark build 48646195289 passed all CI jobs.
