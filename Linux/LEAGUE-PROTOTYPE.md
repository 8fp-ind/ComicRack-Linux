# League of Comic Geeks experimental build

This branch is separate from linux-port and master. It is a development experiment, not a release or an official League integration.

## Usage
Install the experimental DEB artifact from this branch's successful **League metadata prototype** workflow. Launch **ComicRack League Prototype**. It uses a separate library directory (`~/.local/share/comicrack-linux-locg-prototype` by default). Import only copies of comics or a disposable library backup. The standard installation is not replaced.

1. Select one or more books.
2. Open Tools > Fetch League of Comic Geeks metadata.
3. Paste 1–100 public HTTPS issue links, one per line, and confirm authorized automated access. Do not run if the site prohibits scraping.
4. Inspect each proposed change, verify the edition, check the desired matches and apply. No archive writes are performed by this provider. Existing nonempty fields are preserved by default; Data Manager undo is available.
5. Comic Vine remains independently available.

The client uses public issue pages, no API key, login, cookie, redirect, private endpoint, or access-control bypass. Requests are sequential with at least three seconds between starts; the batch stops at the first failed request or parse. Same-URL results are cached within a session. Only unique exact series/issue matches are proposed. Publisher conflicts are rejected if present. Edition/year/variant selection remains manual.

The parser handles a hypothetical schema.org ComicIssue/Book structure and Open Graph issue headings/descriptions; it has offline synthetic tests. The current website markup, scraping permission and live success have not been verified. Missing fields are not fabricated; generic fallback can return only the source URL and description. Automatic site search, cover and variant downloads, persistent cache, detailed credit mapping and full-series discovery are not implemented. No live scraping occurs in CI.

The DEB has a distinct package name and executable. All normal ComicRack archive editing tools still exist in this experimental application: never point them at original comics without backups. Upstream distribution rights are still unresolved; this is a development-only test artifact.
