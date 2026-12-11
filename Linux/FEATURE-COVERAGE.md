# Native feature coverage — Group 3

**Scope decision (December 11, 2026): Group 3 is complete for the owner's revised working-native-1.0 target.** Historical parity limitations below remain documented but are deferred, not release gates. The latest feature revision passed all four automated jobs in run 48806865628. Follow [RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md) for the current release gates. No stable 1.0 has been published.

This is a concrete feature handoff, not a claim that ComicRack Linux is a finished 1.0 or an exact clone of the Windows application. Code is on the linux-port branch. Verify the exact candidate revision and do not treat an earlier successful build as proof that later commits passed.

| Area | Native workflow | Evidence and limitations |
| --- | --- | --- |
| Organizer | Naming templates, profile import and manager, filters, conditions, counter, series boundaries, month/date transforms, read/status tokens, selected multi-values, auto-padding | Core fixtures cover these. Original localized/edge-case formatting, folder-exclusion paths, selection-as-subfolders and automatic reuse preferences are not all equivalent. |
| Organizer operations | Preview, CSV, no-overwrite copy, SHA-256 verification, relink, park, finalize and reconstructable last-batch undo; in-place naming and required metadata | Tests use disposable comics. No automatic destructive legacy options. Latest in-place feature requires full CI. |
| Data Manager | XML/text legacy import, named presets, nested graphical editing, comparisons, list actions, regex captures, safe numeric functions, collection/date fields, preferences, CSV, preview and undo | Desktop hierarchy, core rules and preferences verified. Arbitrary executable Calc, remaining original host-only fields and all old settings are not reproduced. |
| Browser and library | Scan/rescan, import original database and reading lists, smart groups, static order, search/facets, columns, named workspace filters and layouts, fileless records, custom/collection metadata | 50,000 synthetic record tests and desktop smoke tests. Native calendar-date rules support publication, release and added dates, strict before/after, exact dates and inclusive ranges. Original WinForms docking/workspace format and every legacy matcher remain incomplete. |
| Reader and pages | ZIP/RAR/7z/TAR/PDF reading, two-page/RTL/zoom/navigation, bookmarks, page reorder/export/edit, cover and stack browsing, cache | Automated fixtures and GUI tests; physical machine and real library validation outstanding. |
| Archives | Signature detection, verify, ZIP metadata writes with backup, conversion to CBZ, including PDF rendering and selected local metadata | RAR/7z/TAR/PDF in-place writing is not implemented. CBZ output is an explicit alternative, not identical original-format write support. Latest conversion revision requires full CI. |
| Plugins | Native adapters for 17 hooks, portable Python and C# workers, native panel/overlay, bounded managed binary facade, plugin installation/event trust, detached DB reads and encoded page bytes for portable C# | Representative community scripts and native fixtures tested. No complete WinForms/GDI implementation, original binary ABI, unrestricted mutation APIs or compatibility guarantee for arbitrary third-party plugins. |
| Comic Vine | Multi-series and publisher-aware matching, verified volume ID, issue pagination, credits, preview, local/ZIP updates, cancellation, retry and read-only key connection probe | HTTP fixtures passed; real credentials and live multi-run workflow still require testing. |

## Group 3 evidence on this handoff

- 48774313333: graphical profile editing and derived metadata rules — all four jobs passed.
- 48774524754: portable plugin database/page API and graphical editor regression — all four jobs passed.
- 48774762570: collection metadata and date rules — all four jobs passed.
- 48774974501: date/auto-padding/status Organizer transforms — all four jobs passed.
- 48775232773: legacy Data Manager preferences — all four jobs passed.
- 48775415242: Comic Vine volume verification and publisher grouping — all four jobs passed.
- 48775600790: saved browser workspaces — all four jobs passed.
- 48775866634: in-place Organizer and required fields — core passed, remaining jobs pending at handoff.
- 48776125217: verified archive/PDF conversion and local metadata — pending at handoff.

## Group 2 and 1 gates

Use RELEASE-CHECKLIST.md for the remaining real-world, performance, release and permissions tests. The native functionality is implemented across the group; exact legacy compatibility exceptions are still open, and no 1.0 tag is authorized by this document. No feature omission is silently treated as original parity.

## Group 3 continuation — calendar smart lists

The native smart-list editor now offers Date is, Date before, Date after and Date between for Published, AddedTime and ReleasedTime. Dates use YYYY-MM-DD and compare the stored calendar date without host timezone conversion. Published requires a complete valid year/month/day; absent or invalid dates do not match positive date rules. This does not import original date matcher operator codes. Regression coverage includes timezone boundaries, leap days, invalid ranges and JSON reload. The current revision must pass CI before it is promoted.

## Group 3 continuation — rolling dates and collection admission

The previous calendar rule and package preflight builds passed all four jobs (48790322193 and 48789784175). Native rolling date rules now support the last N calendar dates (including today, excluding future dates) and dates at least N days old. A single local reference date is used throughout each resolved list and its nested groups. Newly scanned native records receive their actual admission timestamp as library-only metadata; historical records lacking dates are left unknown and explicit or imported dates are preserved. This does not implement the original Windows relative-date matcher serialization. New tests cover boundaries, nested rules and rescans; current CI verification is required.

## Group 3 continuation — original date and collection matcher migration

Rolling-date implementation and admission metadata passed all four jobs in run 48792172128. Original Added and Released XML fields are mapped to native collection metadata. The original matcher source was inspected: Added, Released and Published map to native date fields, with the original inclusive rolling cutoff (including future dates), missing-date sentinel and partial publication defaults preserved separately from native date rules. ISO dates are accepted; ambiguous locale-specific values, unsupported timestamp matchers and dynamic field references are flagged. Personal rating uses a zero default, price uses the existing minus-one sentinel, and collection text fields and SeriesComplete migrate. Exact source-culture parsing, original proposed-value semantics and original floating-point precision are not guaranteed. New regression fixtures and editor preservation of legacy flags are included; run 48793751101 must pass before promotion.

## Group 3 continuation — last-opened dates

Original date and collection matcher migration passed all four jobs in run 48793751101. The original Opened XML element and ComicBookOpenedMatcher now map to native library-only OpenedTime. The reader records a timestamp on its first successful page decode per session, not every page change; standalone and read-only readers operate on detached records. Native date rules and legacy Data Manager date conditions support this field. HasBeenOpened now also recognizes valid recorded opens on page one, with the legacy minimum-date sentinel excluded. Historical records without a date remain unknown; existing read/progress inference remains a fallback. Core fixtures and graphical reader regression tests require successful CI before promotion. No attempt is made to reconstruct unknown historical reading times.

## Group 3 continuation — scalar metadata comparisons

The native smart-list editor now supports explicit field-reference comparisons, such as Series equals {Publisher} or Number between {AlternateNumber} and {Count}. The option preserves existing literal text rules unless enabled. Supported original scalar text and numeric matcher references are imported; numeric references use the existing legacy missing-value defaults. Regex numeric quantifiers no longer trigger the unsupported-reference warning. Series-statistics references, dynamic date references, custom-field references, dynamic multi-value/regex expressions and embedded interpolation remain unsupported, and unknown references are flagged instead of silently approximated. Tests include migration, literal text, per-record range boundaries and persistence. Current verification is run 48795202299.

## Group 3 continuation — series-level aggregate matchers

Last-opened and scalar field-reference builds passed all four jobs in runs 48794520335 and 48795202299. A lazily built per-resolution series index now supports actual issue count, read count/percentage, page totals, rating counts/averages, earliest/latest year, elapsed publication years, declared count extrema and unanimous completion. Supported original SmartListSeries matcher types and numeric {Stats...} field references migrate and work across base lists using the full library. Series grouping follows exact series name plus numeric volume; proposed Windows shadow metadata, exact floating-point behavior, missing-issue gap/range matchers, last-series date statistics and historical pages-read totals remain incomplete. Tests cover migration, mixed completion, zero-rating exclusion, volume separation, persistence and a 50,000-record synthetic library. The new build must pass CI before promotion.

## Group 3 continuation — series gaps, reading history and Organizer exclusions

Series-level statistics and the 50,000-record fixture passed all four jobs in run 48798652942. The new implementation covers first/last numeric issue, positive issue gaps and their boundary records, latest series dates, and furthest recorded reading position totals. Whole integer ranges are represented as intervals rather than expanded into millions of issue records. Common decimal/suffix issue numbers are recognized, but the original expression parser and shadow metadata are not fully reproduced. Original series matcher imports now include these added fields. The reader preserves the furthest displayed page separately from its resume location and imports historical LastPageRead where present; missing history is not reconstructed. Data Manager adds current page, last page read, bookmark count, linkage status and filename-with-extension conditions. Organizer adds persisted native source-folder exclusions before planning, using case-sensitive absolute Linux path boundaries. The original Windows exclusion settings are not automatically mapped; symlink aliases are not resolved by this lexical filter. New regressions cover these cases and validated preferences. Verification of the latest source revision is run 48800493625; earlier run 48800313291 covers the preceding implementation.

### Remaining feature gates

Do not close Group 3 as full Windows parity: original Organizer localized formatting and selection-as-subfolder behavior, exact legacy Data Manager host fields and arbitrary executable Python calculations, original Windows workspace/docking, in-place non-ZIP archive writing, and arbitrary Windows GUI/managed plugin compatibility remain open. Native replacements exist for the principal workflows but these are not equivalent to complete original compatibility.

## Group 3 continuation — TAR editing and Organizer choice reuse

The series-gap, furthest-page, Data Manager and folder-exclusion build passed all four jobs in run 48800493625. Ordinary uncompressed TAR/CBT archives now have an explicit metadata and page-metadata writer, connected to the existing manual, batch and synchronization workflows. It rebuilds a sibling temporary archive, verifies names/types/sizes and SHA-256 payloads of nonmetadata entries, retains a backup, and rejects special/link entries and unsafe paths. This is not an implementation of arbitrary TAR extensions or RAR/7z/PDF in-place editing. Regression fixtures cover payload preservation, metadata, backups, cancellation and special entries. Native Organizer ValueFolders(field,issue/series) uses selected values as separate sanitized nested path components, and explicitly remembered choices preselect future previews without automatic file operations. Existing selections are intersected with currently available values, and can be reset to all current values. Exact imported original settings and localized behavior are still not equivalent. Latest verification run 48801410047; TAR-specific run 48801097663.

## Group 3 continuation — original writable archive formats and workspace migration

The TAR/Organizer run 48801410047 and 7z writer run 48804209025 passed all four automated jobs. The upstream SevenZipEngine.UpdateComicInfo(s) explicitly supports CBZ, CB7 and CBT; the native ZIP/TAR/7z metadata writers now cover those format choices for ordinary supported files. RAR/PDF remain read/local-metadata/CBZ-conversion formats rather than missing original embedded-write capabilities. The native 7z writer uses installed p7zip-full, a private sibling staging directory, original-byte backups and verification of unchanged entry names, types, lengths and SHA-256 payloads; special/encrypted archive semantics and filesystem attributes are not guaranteed. Native browser layouts support left/right/hidden library panes and width, saved with the library and workspaces. Original DisplayWorkspace XML import maps supported visible column IDs, primary sort direction and database pane visibility/width; unsupported visible columns and other WinForms settings are reported. Collection status and further scalar browser columns are now supported. Latest integration verification run 48805055350; preceding workspace-specific run 48804766365. No claim of full original workspace/docking, arbitrary executable Calc, or original WinForms/GDI plugin ABI parity.

## Group 3 continuation — original reading history in plugin APIs and localized naming

The previous integrated workspace/archive/collection build passed all four jobs (48805055350). Native books now store imported OpenCount and furthest-page history separately from resume position; successful reader sessions increment the count. When historical counts were not present, the existing zero/one open inference remains a fallback, not a recovered count. Browser progress, smart lists, Data Manager and Organizer use furthest-page progress. Python and managed script snapshots expose CurrentPage, LastPageRead, OpenedCount, BookmarkCount and linkage information; the host rejects returned changes to protected reading state. Python personal rating and price are numeric without spuriously writing missing values. Native Organizer profiles can select a date/month locale, and explicit timestamp offsets survive metadata normalization. Core and worker fixtures are committed; latest verification 48806865628, earlier plugin-specific verification 48806405915. Exact legacy locale rules, arbitrary Python Calc, original WinForms/GDI plugin APIs and workspace behavior remain incomplete. Do not declare Group 3 complete.

## Scope freeze and handoff

Run 48806865628 passed core, desktop and both Mint userspace jobs, including reading-history adapters and localized Organizer naming. Essential feature implementation is complete under the revised 1.0 scope. Further feature additions are frozen; fix only defects that block the required native workflows or compromise reliability. Full Windows parity is post-1.0 work.
