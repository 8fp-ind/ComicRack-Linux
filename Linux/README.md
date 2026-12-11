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

## Original-style C# source plugins and Autonumber Wizard

The previous complete build 48648572046 passed both desktop and core jobs, including isolated IronPython standard-library imports, native C# execution, Debian and AppImage packaging. The new C# compatibility adapter additionally accepts a .csplugin marker and bounded multi-file source folder. It exposes source-level cYo.Projects.ComicRack.Plugins.DotNetPlugin and IBooks contracts plus a scalar ComicBook adapter with common Shadow properties. It requires a single enabled IBooks implementation, supports C# 13, and refuses declared external/framework references. Package discovery lists marker candidates without compiling or executing them. The compatibility surface is deliberately limited: original compiled DLL plugins, arbitrary host services, original engine types, Windows UI, other hooks and newer language features are not supported. Tests exercise an original-style multi-file fixture, explicit interface implementation, initialization and rejection of unsupported dependencies. The native Autonumber Wizard numbers selected comics in visible library order, supports primary or alternate issue numbering and optional total, previews changes and provides transactional undo. It does not rely on the Windows Forms implementation. Latest changes require CI verification.

## Original smart-list dependencies and folder migration

Original list folder IDs and child relationships are now retained; folder views resolve union, intersection or empty combination modes. Imported smart lists can refer to a base list (including folders), invert membership, retain filtered IDs and apply positive deterministic count limits. Positional limits retain base order, whereas series-sorted limits use the native comparer. Random and size-based limits remain explicitly unsupported, as do unsupported matcher types. The current sidebar displays named folder paths rather than a fully expandable tree. The smart-list editor allows choosing base membership and positional limits, and preserves existing excluded IDs. Cyclic and missing dependencies are rejected rather than returning misleading matches. The last complete build 48649618238 passed all jobs including original-style C# source and autonumber tests. New migration fixtures and desktop changes require CI verification.

## Smart-list limit modes and folder navigation

The previous advanced migration build 48651250342 passed both CI jobs. New smart-list modes include the original seeded random ordering algorithm and strict MB/GB limits, using scanned lengths or stored imported sizes (or filesystem lengths if available). If the necessary size is unknown, the view reports an error rather than treating it as zero. Imported nonzero seeds are preserved; a zero seed is replaced with a generated seed. Random seed changes are explicit in the editor. Exact historical ordering still depends on matching input records and the original sort implementation. The sidebar supports indented expandable/collapsible folders, new and edited folder membership, and cycle detection. Smart-list exclusions can be added or cleared through the Lists menu. Folder expansion is session-only, and imported name prefixes are retained. Latest changes require CI validation; full Windows UI and plugin parity remain outstanding.

## Original Data Manager XML profile migration

Based on the original CRDataManager dmClasses.py and dmGlobals.py XML representation and processing order, Tools > Data Manager > Import original Data Manager XML accepts supported Data Manager 2 XML .dat profiles. The native engine evaluates group filters once, executes nested groups before sibling rulesets, and applies group defaults after children. Later steps see previous staged changes; all edits remain local until a reviewed transactional commit. Disabled nodes are retained in the original XML but never evaluated. Imported profile hierarchies are currently read-only in the editor and can be exported through native JSON presets. Unsupported legacy operators, arbitrary Calc evaluation, custom fields, list-normalization settings, most dynamic references, original text-format profiles and original configuration flags are not implemented; unsupported active operations reject the entire profile. Import does not execute original Python code. The prior smart-list/folder builds 48652617544 and 48652702323 passed both jobs. New profile regression tests require CI verification.

### Expanded legacy profile compatibility

Build 48655307655 passed both jobs for original XML profile import. The next implementation adds original 1.x text profiles, dynamic references to supported scalar fields, newline/tab placeholders, list and inclusive numeric comparisons, and additional list/string actions. Original profiles remain read-only structures in the native editor. Missing custom fields, arbitrary Calc evaluation, named-capture multi-field writes, some pseudo-numeric issue comparisons, external configuration settings and exact case/sort behavior remain unsupported or differ from legacy settings. The new profile fixtures must pass CI before claiming these expanded operations are verified. No original script code executes during import.

## Expanded original plugin metadata hooks

The extended Data Manager text and XML importer build 48655915061 passed both jobs. Original Python and C# metadata scripts now support explicit Books (selected), Library (all records) and Editor (one selected record) invocation scopes. Python multi-hook annotations are separated into individual commands. C# .csplugin candidates are checked for the requested interface at compile/run time. Common Shadow metadata aliases, read-only reading state, file properties and limited ComicRack.App queries are provided; GetLibraryBooks is available only to an explicitly selected Library command. Localize returns the fallback text. C# uses the upstream YesNo and MangaYesNo enums. Unsupported Python property writes are reported rather than silently ignored. Source manifests can reference bounded package-relative managed DLL dependencies and framework assemblies present in the Linux runtime. The workers are not security sandboxes. Original WinForms/GDI UI, compiled Windows DLL plugin ABI, automatic lifecycle hooks, arbitrary host methods, actual third-party plugin testing and script-generated dynamic smart lists remain incomplete; full upstream plugin parity is NOT claimed. CI fixtures cover explicit hook dispatch, scoped queries and managed dependency execution. Latest builds must pass before these additions are considered verified.

## Script-generated reading lists

Build 48656820927 passed both jobs for original Python and C# metadata hook expansion. CreateBookList now supports the original books/a/b signature in both Python and original-style C# source plugins. An explicitly trusted command receives the whole library snapshot; the returned subset is validated for duplicate and unknown identities and preserves its order. The desktop previews and saves a named reading-list snapshot with the script command and two parameters. Lists > Refresh script reading list explicitly regenerates an existing snapshot, with confirmation and review; no scripts execute automatically when displaying saved lists. Disabled or missing script packages cannot refresh by the old path. This is not the original continuously evaluated smart-list matcher, and other hooks and original WinForms plugins remain unsupported. Latest tests cover real Python/C# list execution, ordered subset results, invalid IDs and persisted definitions. Managed dependency and list-generation builds must be verified before release.

## Stage 1: expanded hook compatibility and bundled-script replacements

The script-generated list build 48657902358, lifecycle/configuration build 48658705533 and search/HTML/filename-parser build 48659447468 passed both core and desktop CI jobs. The new implementation exposes 14 of the 17 upstream hook categories with varying levels of compatibility. Books, Library, Editor, NewBooks and ParseComicPath are explicitly invoked metadata operations; CreateBookList saves a manually refreshed list snapshot; NetSearch displays HTTP(S) links; ComicInfoHtml and QuickOpenHtml expose inert HTML source, not the original browser panel. Startup, Shutdown, BookOpened and ReaderResized are opt-in installed-package events. Event approvals are kept outside library backup files, bind to a whole-package file fingerprint, and are invalidated by content changes (including plugin-written files). Shutdown veto can be overridden using File > Exit without plugin hooks. BookOpened changes are not silently committed; manually run the command to review them. ReaderResized supports native two-page display but not original transition effects. ConfigScript runs only on explicit request. Source plugins continue to use a new isolated process for each invocation rather than the upstream persistent instance lifetime. The workers execute trusted code with the user's permissions, not in a sandbox.

The original ComicInfoUI, QuickOpenUI and DrawThumbnailOverlay Windows Forms/GDI+ hooks, full compiled Windows DLL ABI, arbitrary original host services and comprehensive real third-party plugin validation remain incomplete. No full original compatibility or stage completion is claimed. Native replacements for bundled scripts now include fileless book-series creation, explicit file linking, CSV export, committing filename-proposed metadata, refresh and existing autonumber/data-manager/organizer functions. Fileless records create no files; CSV exports refuse overwrite and neutralize spreadsheet formulas; filename commits default to filling missing fields and require preview. New resize and bundled-action tests are pending CI. Distribution rights and Linux Mint validation remain release blockers.

## Stage-one native plugin coverage and verification boundary

All 17 upstream hook categories now have native implementations or compatibility adapters: Books, Library, Editor, NewBooks, CreateBookList, ParseComicPath, BookOpened, ReaderResized, Startup, Shutdown, ConfigScript, NetSearch, ComicInfoHtml, QuickOpenHtml, ComicInfoUI, QuickOpenUI and DrawThumbnailOverlay. Graphical source ports use an explicit native UIControl builder (heading, text, field and HTTP(S) link rows) and OverlayCanvas (fill/stroke rectangles and text). The native Avalonia/Skia desktop validates and renders returned data; covers are composited in memory per visible page. Original WinForms Control inheritance and System.Drawing.Graphics signatures are not binary-compatible. HTML provider results remain inert source previews. The lifecycle events are separately authorized and script lists remain explicitly refreshed snapshots.

Original XML ArrayOfCommand declarations can discover unannotated Python methods and retain their DefinitionPath, enabled annotation and parameter count. Package manifests are case-insensitive. Installed packages can be disabled, removed into an archived folder and restored disabled without deleting files. NewBooks supports bounded, reviewed fileless additions via AddNewBook(false), including an empty library; creation and metadata changes roll back if the persistence callback fails. New records can be removed from the library; metadata undo does not remove newly created records. Portable unsigned compiled plugin DLLs referencing the original assembly names may load via type-forwarding facades for the supported scalar/hook/host subset. This is not general .NET Framework binary compatibility. Windows Forms/GDI, native Windows APIs, original plugin instance lifetime, arbitrary original host methods and unsupported type signatures still require ports or replacements. Plugin workers have full user-account permissions; they are not security sandboxes.

CI build 48664263349 passed both core and desktop jobs, real Python and C# graphical tests, GUI cover overlays, separately compiled original-assembly-name binary contract fixture, XML discovery and execution, package archive/restore tests, Debian/AppImage packaging, and unmodified community FilesNotFound and NextIssuesToRead scripts by Ricardo Pescuma Domenecci. Community test sources are fetched only in CI from pinned revision 4d62d7263b3219dde75b5d5c4eb1a2924b5a1f48 and raw Git blob hashes verified with --no-filters; no third-party source is redistributed in the application. Those two plugin tests do not establish compatibility with all community plugins (including the original GUI-heavy Comic Vine Scraper or Data Manager). Later changes expand fileless creation and the original IApplication/IPluginConfig host contracts; latest CI must be checked separately. Full original compatibility is not claimed. The native hook coverage milestone is implemented, while exact original plugin parity remains a release gap. No public 1.0 release is authorized by this milestone.

## Native library and packaging expansion

Build 48667496536 passed both jobs for initial custom metadata and multi-series Comic Vine batch support. Build 48667904451 passed both jobs for expanded original smart-list matchers and real Python/C# custom value API tests. Custom values use the original case-insensitive ValuesStore representation, with bounded parsing and a dedicated library-only editor. Custom values are retained on rescans and excluded from ComicInfo.xml synchronization. Original explicit Custom(name) Data Manager conditions, actions and template references are now supported; ambiguous bare unknown legacy fields remain rejected. Named custom-value matchers, file status/name/path, issue number, additional numeric and yes/no smart-list matchers import into the native editor. Imported read percentage and other derived values are approximations of the Linux reading-state model. Reading-list fallback matching now indexes series and normalized issue number.

Comic Vine now groups a selection by series and volume, asks for each exact online volume, caches unique issue numbers, presents one old/new field review and performs one undoable local transaction by default. Manual metadata editing also defaults to local and undoable updates. Completed embedded writes are retained and reconciled even when cancelled. Actual Comic Vine account/API testing is not yet performed. File > Open comic file and desktop launch arguments open standalone comics without importing them; existing library records save progress only with a writable library session. Debian and AppImage launchers share an icon and comic MIME associations. Debian internal build version increases with GitHub run number, the filename remains stable, and build artifacts include SHA256SUMS and have 30-day retention. A Linux Mint 21.3/22.3 userspace container matrix installs, launches, tests and removes the actual DEB; it is not a real Cinnamon desktop or hardware test. Latest packaging and Mint tests must be verified separately.

### 1.0 release gates

- Native plugin adapters cover all 17 original hook categories; representative portable C# and unmodified Python tests passed. Full unmodified Windows-specific plugin compatibility, binary ABI and host UI services are not complete.
- Database and Data Manager migration have broad coverage; unsupported original operators, arbitrary Python calculation expressions, original settings and untested real databases still need resolution.
- Reader, library, cover and metadata workflows have native implementations; original UI feature parity is not fully verified.
- Automated core, desktop, packaging and Linux Mint userspace validation must pass on the same release commit; real Mint desktop/large real library and live metadata provider tests remain outstanding.
- Verify distribution permissions for upstream decompiled source before a public stable release. Do not call an incomplete development build 1.0 merely because it installs.

Build 48668337193 passed all four jobs, including both Linux Mint userspace package tests. The homepage now links to its verified DEB artifact. Newer legacy profile support adds explicit Custom(name) actions, bounded decimal arithmetic (not arbitrary Python eval), and named-capture writes to supported metadata fields. The original custom-action regression failed before the importer target propagation was corrected in 994cdf046feed54ac690df47415cb0472414008a; the corrected build 48669147360 still requires verification. Decimal division/remainder may differ from Python 2 integer semantics; unsupported calculations and unknown captures fail safely. Full original plugin/host/desktop parity and legal distribution remain unresolved.


## Organizer naming and collision handling

Build 48674556309 passed the core, desktop, Debian/AppImage and both Mint userspace jobs, including stale-source detection and SHA-256 copy verification. The next change remembers the last confirmed naming template and collision policy in the library snapshot. Optional numbered suffixes resolve both existing files and collisions within the preview; the default still skips collisions. No source deletion or destination overwrite is permitted. Source/destination races are not fully eliminated; native move support and original Organizer profile import remain outstanding. New tests require CI verification.


## Reversible Organizer relinking

Build 48677376108 passed the desktop and both Mint userspace jobs but failed to compile the core test suite because the new test used the same local name as an existing Autonumber test. The collision is corrected. A persistent last-batch relink journal now supports Tools > Undo last Organizer relinks: all original and copy bytes must match, current record IDs/paths must agree, and original paths must not already be registered. Undo preserves both files and rolls back library changes if persistence fails. The latest batch journal replaces the previous one only if relinks succeeded; copy-only operations retain it. This is not an archive move or delete operation. Verification is not a guarantee against concurrent external filesystem modification. New tests and package builds require CI verification.


## Recoverable file relocation

Build 48691083810 passed all four CI jobs, including the persistent relink-undo tests. Tools > Relocate verified originals to recovery files adds an explicit second step after copy and relink. It verifies both files byte-for-byte and renames the original to a deterministic hidden sibling .comicrack-ID.relocated file, which is not scanned as a comic. The preexisting persisted journal permits retry after interruption and Undo restores the original filename and link. Existing recovery paths, symbolic links, changed copies and occupied original paths are refused. The application blocks replacing the active journal with new relinks while recoverable originals remain; copy-only operations are still available. Backups occupy disk space and neither copy nor original is deleted. The latest changes require verification; this is not full original Organizer move/delete parity and does not eliminate concurrent filesystem races.


## Original Library Organizer naming import

Tools > Import Organizer naming profile accepts exported .lop/XML Profile/Profiles and older Setting/Settings files. The importer is based on the XML serialization and token syntax in Stonepaw/comicrack-library-organizer (losettings.py and lobookmover.py). Supported plain metadata tokens, fixed numeric padding and custom values translate into the native template; unsupported conditional, calculated or complex tokens report an error. This is deliberately a naming-only conversion: original Windows paths, filters, substitutions, spacing, illegal-character maps and move/delete rules are not imported. Optional affixes and empty-field behavior differ; all copied paths must be previewed and a Linux destination selected separately. XML external entities are disabled and import does not touch comic files. New tests require CI verification.


### Optional legacy naming tokens

The native naming engine now accepts optional affixes (for example {Title| - |}) and literal case-sensitive equality/inequality and missing-field conditions. Original simple tokens translate to optional native tokens so absent fields do not emit affixes or Unknown field labels inside a filename. An entirely empty path component still uses Unknown for safety. Advanced regex conditions, complex arguments, user substitutions, per-profile empty defaults and filter/move options remain unsupported. Existing already-imported native templates are not automatically rewritten; reimport to use the new syntax. New regression tests require CI verification.


### Imported empty metadata defaults

Original EmptyData entries for supported metadata naming tokens now convert to an optional fallback value. A missing field emits its fallback instead of normal prefix/suffix text. Native path sanitization still applies, including trimming surrounding whitespace, so exact legacy spacing and illegal-character substitutions are not promised. Unsupported separators in defaults are rejected. Conditional tokens still evaluate the actual metadata, not the fallback. Advanced regex conditions, arbitrary field transformations and original exclusion filters are not implemented. New tests require CI verification.


## Organizer regex conditions and native browser controls

Builds 48694161600, 48694381963, 48694544531 and 48694771030 passed all jobs, covering recoverable relocation, legacy naming imports, optional tokens and imported empty defaults. Latest additions: bounded legacy regex condition subset (beginning-of-string matching, 100 ms timeout, 256-character patterns; nested groups, backslashes, braces and pipes are not supported in this template syntax); optional restriction of Organizer selection to a saved list; valid-entry count before copying; additional browser sort modes and descending order; clear browser filters. Static and script-generated list order is preserved. Native list filtering is not automatic import of the original exclusion XML. New commit requires CI verification. Full original feature parity remains outstanding.


## Imported metadata exclusion rules

Original ExcludeRules XML now imports a bounded native subset using the serialization and matching logic in Stonepaw/comicrack-library-organizer/locommon.py. Supported native metadata fields allow exact case-sensitive is/is not, contains/does not contain, and integer-or-ordinal greater/less comparisons. Only/Do not and Any/All semantics match the original for these supported fields. The selected filter persists in the library, appears explicitly in the Organizer dialog, and can be disabled per batch or combined with a saved-list filter. Unsupported derived fields reject the profile rather than silently executing incorrect filters. Original directory exclusions, Windows file operations and nonportable fields remain unsupported; original values may differ when metadata is missing. New CI verification is required.


Build 48705610185 reported a desktop compiler access error because the natural filename comparer is internal. The correction exposes its IComparer<string> through the public LocalLibrary API and uses that API for issue and volume sorting. A regression verifies numeric ordering. The new Organizer filter status now identifies both saved-list and imported profile exclusions. Verification of the corrected commit is required.


## Named Organizer profiles

Build 48705832360 passed all four jobs, including desktop sorting and imported metadata exclusions. The new named-profile manager stages add/update/remove operations and saves only on confirmation. Up to 256 case-insensitive names are persisted in library snapshots, with their template, collision policy and supported imported filters. Imported legacy profiles are saved under their names and reject existing name collisions until explicitly removed. The Organizer can select a saved profile before preview; the last-used settings follow the selected configuration. No profile automatically triggers copying, relinking or file removal. The new commit requires CI verification.


## Finalize verified moves

Tools > Finalize verified moves / reclaim disk space is a separate, explicitly confirmed operation after copy, relink and recoverable relocation. It preflights the entire journal, verifies originals against destination copies, durably persists a SHA-256 fingerprint per entry, then re-verifies before removing each parked recovery file. It refuses occupied paths, changed bytes, missing recovery files without a prior durable fingerprint and symbolic links. Partial completion is retryable. Undo can reconstruct a finalized original from its unchanged destination while the last journal is retained, without overwriting files. This is real disk-space-reclaiming relocation but not a substitute for independent backups; concurrent external file changes and storage failures are not eliminated. No files are removed by default and no live user comics have been manipulated during development. New automated tests use disposable fixtures. CI verification is required.


### Alphabetic and month grouping

Native {FirstLetter(Series)} and {MonthName} naming fields provide alphabetic organization (ignoring common leading articles) and invariant English month/season names. Original first(field) and month tokens import into these fields. Custom localized Months dictionaries, interactive multiple-value selection, library-wide first/last issue/date calculations, counter sequencing and exact legacy numeric padding remain gaps. No Windows directory paths are automatically applied. New tests require CI verification.


### Imported formatting maps

Original IllegalCharacters, Months, EmptyFolder and ReplaceMultipleSpaces settings are now preserved in named profiles and last-used settings. Replacement maps are bounded, applied in descending key length, and the native path sanitizer always runs last, so replacements cannot introduce path traversal or new directories. Custom month labels are supported, and entirely empty folder components use the configured fallback (or Unknown if unsafe/empty). Formatting is shown in the Organizer dialog. Exact original transformations on each intermediate metadata value, custom UI-specific substitutions and interactive multi-value selectors remain partial. New regression tests require CI verification.


### Library-wide series boundaries

Organizer naming supports original startyear/EndYear, startmonth/EndMonth (numeric or month name), and firstissuenumber/lastissuenumber with fixed padding. Planning indexes the full library by publisher, series and volume even when a selection is filtered. Earliest known year/month with natural issue-number tie break and highest natural issue number determine the endpoints; this intentionally gives deterministic behavior rather than replicating the original plugin's nonnumeric edge cases. The latest changes require CI verification. Legacy counters, interactive multiple-value selections, date formatting and some derived metadata remain unsupported.


### Recoverable move workflow and simulation export

Organizer now offers a single recoverable move operation: copy and verify, relink and persist the journal, then park originals. Finalization remains a distinct explicit action to reclaim disk space. The preview includes a CSV export of source, destination, status and size; it writes no comic files, neutralizes spreadsheet formulas and refuses overwrite. Canceling a batch can leave completed copies or links, which remain recoverable. Newly added code requires CI verification. Exact compatibility with every original plugin option remains incomplete, notably interactive multivalue selection, counters and some legacy derived fields.


## Stage 6: Data Manager rule compatibility

All six Organizer development builds 48711557732 through 48712257679 passed core, desktop and both Mint userspace jobs. Advanced Organizer edge cases remain noted above. Data Manager now accepts pseudo-numeric issue comparisons using the original prefix/digit/suffix ordering for common issue identifiers, numeric decimal ranges, and exact list-item replacement rather than substring replacement. Named-capture append uses line breaks for multiline metadata and spaces for ordinary text, matching the original dmClasses.py behavior. Per-comic arithmetic errors are isolated as preview errors instead of terminating the batch. Working preview records now preserve reading progress, bookmark counts and scanned/imported file size for native conditions. Exact legacy comparison edge cases and original configuration settings remain incomplete. New tests require CI verification.


## Release readiness improvements

Build 48713723883 passed all jobs. Data Manager now supports editing complete nested profiles through a validated advanced structured editor that saves a separate copy, preserving the original. Native graphical editing of arbitrary legacy hierarchies remains incomplete. Library columns can be selected and reordered, with persistent settings and defaults. Comic Vine retries temporary HTTP 429/502/503/504 and transport failures twice, respects Retry-After up to 60 seconds, and reports incomplete pagination. Fixture tests exercise these changes; no live API credentials are available in CI. The new commit requires full verification. Original Windows-specific plugin parity, real-library/desktop tests and upstream distribution permission are still release gates. No version 1.0 claim is made.


## Release validation and provenance

A read-only Comic Vine connection test is available in Tools, with optional saving only after a successful probe. This helps validate a real credential without touching comic metadata. The latest workflow copies the original root and application notices, release checklist and exact build/source identifier into both portable payload and DEB documentation. Mint container tests now verify reinstall and removal preserve a user-data marker. Library restore also reapplies saved column settings. See RELEASE-CHECKLIST.md for real-world validation and rights-holder review. These changes do not resolve conflicting upstream license notices or prove a live API/physical desktop test. New CI verification is required.


## Three-group release plan and regression correction

The release checklist organizes remaining objectives into feature completion, testing/reliability/optimization and final release. Build 48766211683 passed core and desktop tests but both Mint jobs failed at the installed /usr/share/doc provenance check. Mint container images may exclude documentation through dpkg path filters. Commit 8c273ae5f912a2ae2cb9a220ce5ed826722f4250 changes the workflow to inspect the DEB manifest for both notice locations and check the installed application NOTICE directory inside Mint. It also verifies artifact SHA-256 checksums before install. Data Manager CSV preview export records field changes and per-book errors, neutralizes spreadsheet formula prefixes and never overwrites an existing report. All new changes require CI verification. Real desktop, live credentials, full plugin parity and distribution authorization are outstanding.


### Group 3 — numeric functions and Organizer counters

Builds 48768583502 and 48768656345 passed all four jobs, including corrected Mint reinstall, removal, manifest and checksum checks. New Calc functions abs, int, trunc, float, floor, ceil, min, max and round are evaluated by the bounded decimal parser; no Python execution or arbitrary function dispatch. Signed remainder follows Python's divisor sign. Imported counter(start)(increment)(padding) is translated to Counter(start,increment,padding); native counters use one deterministic ordinal per included comic in preview order, with repeated tokens sharing that ordinal. Failed but included entries can consume an ordinal. This deliberately differs from original stateful per-token counter calls. New tests require CI verification. Interactive legacy metadata selection, exact remaining transformations, live API and physical machine testing, plugin parity and distribution permission are still open.


### Status-based Organizer naming

Build 48770817214 passed desktop and both Mint jobs but the core test still classified counter syntax as unsupported. The obsolete negative fixture now uses an actually unknown token, without removing the dedicated counter tests. Added read status and Manga/BlackAndWhite yes/no naming tokens, using the native reading-progress model. Original read equality imports; native read comparisons also support gt and lt. Original angle-bracket comparison syntax, arbitrary labels with reserved separators and other legacy yes/no fields remain unsupported. New tests require CI verification.


### Interactive Organizer metadata selection

Original list-field(separator)(issue/series) tokens now import to MultiValue(field,mode,separator). The desktop gathers candidates by publisher/series/volume and optionally issue number; series choices include the entire library run. The user can exclude values in a dedicated dialog before any path preview or file operation. Selections are limited to the current batch, initially all selected, and do not alter metadata. Original persistent AlwaysUse rules and selection-as-subfolders are not replicated. New tests require CI verification.


### Group 3 — graphical hierarchy and derived metadata rules

Build 48771988928 passed all four jobs, including the counter, read/yes-no and interactive multi-value core regressions. This update adds a detached graphical Data Manager hierarchy editor with ordered child groups, editable legacy and native condition/action rows, nested AND/OR/NOT conditions, and action reordering. It saves a validated new preset without modifying the original. Read-only legacy conditions and references support FileDirectory, FileName, FilePath, FileFormat (extension), FileIsMissing, HasBeenRead, HasBeenOpened (inferred from available progress), ReadPercentage and FileSize; write actions remain limited to supported metadata. These are native approximations of some derived legacy fields. Tests for the new code are pending. Original per-installation Data Manager settings, further legacy date/field semantics, full Windows plugin ABI and archival write parity remain open.


### Group 3 — portable plugin host and graphical verification

The native C# host now supports detached ReadDatabaseBooks snapshots and a portable GetComicPageBytes API (encoded image data, not Windows System.Drawing.Bitmap). Script book adapters expose linked/missing/file format status. The C# smoke suite exercises these with a disposable archive and database. The Data Manager desktop smoke suite opens and exercises the new graphical hierarchy, verifying child ordering, preview and detached edits. Flat legacy profiles are preserved rather than silently loaded as native operations, and staged derived field references see updated metadata. CI must verify this commit. Windows GDI image return types, native UI calls, unrestricted original host mutations, original Python/compiled binary parity and external release gates remain unresolved.


### Collection management metadata and date rules

The library supports personal Rating, BookNotes, BookOwner, BookPrice, BookStore, BookAge, BookCondition, BookLocation, ISBN, SeriesComplete, AddedTime and ReleasedTime. These fields are deliberately library-only and are preserved on rescan and import. The metadata editor, native Data Manager, legacy supported rules and portable C# adapter expose them; archive writes and sync explicitly reject local-only fields. Legacy date conditions accept invariant dates and inclusive date-only upper bounds; Published is derived only from a complete valid publication date. Dates retain the available timezone representation rather than emulating all original .NET culture behavior. New regression tests cover persistence, write rejection, rating and date rules. Full original behavior and new CI verification remain outstanding.


### Legacy Organizer date and auto-padding transforms

AddedDate/ReleasedDate naming uses explicit invariant .NET date formats on available library-only date metadata; missing dates omit optional tokens. Original number0 uses automatic numeric width from the series endpoint and preserves fractional issue suffixes, with a bounded maximum width. Legacy greater/less reading conditions and SeriesComplete labels are imported. Native fixed padding deliberately preserves existing integer-only semantics; complete reproduction of original localized formatting, automatic selection-as-folder and persistent always-use options remains incomplete. CI required.


### Legacy Data Manager preferences

The graphical profile editor can import selected original user.ini settings or configure them directly. SortLists sorts legacy list actions and captures; CaseSensitive maps to the original implementation's inverted Replace comparison; BreakAfterFirstError stops the preview after the first per-book error (no metadata is changed until separate apply). Root preferences persist with native JSON profiles and inherit through nested groups. Only these three behavior settings are imported; original logging, time stamps and UI preferences are not. New CI verification is required.


### Comic Vine volume matching

Series/volume batches now separate different publishers, and online volume suggestions are ranked by exact title, publisher and earliest available publication year without automatic selection. Explicit volume IDs are fetched from the provider, validated and presented for user confirmation instead of being accepted unverified. All requests, including retries, observe the configured request interval. Fixture tests cover verification, distinct publisher grouping and ranking. A live credential and actual multi-run validation are still required for release; new CI verification is pending.


### Desktop workspace management

Named browser workspaces persist columns, search text, read/error status, series/publisher facets, selected list and sort/direction. Save or explicitly replace a workspace from View, switch from the toolbar, and remove unwanted presets in Manage workspaces. Missing facets and deleted lists fall back to the unfiltered library rather than blocking the UI. This is native saved browser state, not import of original Windows docking-panel/workspace files. New regression tests require CI verification.


### Organizer in-place naming and required fields

Original UseFolder=false imports as a filename-only, in-place naming profile. The destination picker is skipped only for this explicit mode; copies, relinks and recoverable moves still use the existing verified workflow with no overwrite. Original FailEmptyValues/FailedFields supported metadata fields now skip entries whose used naming fields expand to empty or the unknown numeric sentinel, before fallback substitution. Unsupported required derived fields reject import. Profiles validate separately from an actual comic preview. Imported Windows folder exclusions and destructive original operations are intentionally not applied automatically. New tests require verification.


### Verified conversion for non-ZIP archive workflows

Convert to CBZ supports PDF rendering to PNG as well as supported ZIP/RAR/7z/TAR entry conversion. Original files remain intact. Source verification for archives, output verification, source stat recheck, symbolic-link destination checks, no-overwrite publication and optional embedding of validated local archive metadata are included. Collection-only fields never enter ComicInfo.xml. This supplies an editable-copy workflow without claiming in-place RAR/7z/TAR/PDF writing. Organizer occupancy checks now skip unlinked/nonabsolute records. New tests require CI verification.


### Group 3 handoff

See FEATURE-COVERAGE.md for a consolidated native feature acceptance matrix, actual CI evidence and compatibility exceptions. The branch now includes code covering each native functional area. This is not an exact-parity or stable-release declaration, and recent changes still require full verification. Continue to use the last all-green DEB until the current revision passes.

### Writable archive formats and workspace migration

Embedded ComicInfo metadata and page metadata are supported for ZIP/CBZ (including mislabeled ZIP), ordinary uncompressed TAR/CBT, and 7z/CB7. The DEB now depends on p7zip-full and poppler-utils; AppImage users must install these system tools for 7z writes and PDF rendering. Writers retain original backups; the TAR and 7z writers verify untouched entry contents. RAR/PDF remain readable and convertible to editable CBZ copies. Use disposable test copies until real-world validation is complete. View > Library pane layout changes native docking and width; View > Import Windows workspace imports supported original DisplayWorkspace XML settings with an explicit limitations review. The full WinForms workspace format and plugin ABI are not reproduced.
