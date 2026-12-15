# ComicRack Linux 1.0.1 preview

Based on the 1.0 Mint kit a8f8efd. Build with .NET 10 using dotnet publish Linux/ComicRack.Desktop -c Release -r linux-x64 --self-contained true. The distributed Debian package reuses the 1.0 Mint runtime and Core assembly with the desktop assembly compiled using Roslyn 4.14.

Use Covers for a 48-book page or Details for the whole filtered list. Ctrl+F searches, Enter reads a selected book, F2 edits metadata and F5 rescans. Right-click a list for management commands. Use View for pane position and column settings. Series stacks opens the existing separate browser.

To check manually, open a library with over 96 books. Select an issue on page three, switch to Details and back, and confirm selection. Test Unread and Reset filters. Check list membership and double-click reading. Test on a backup before upgrading your main library.
