using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

public sealed class MainWindow : Window
{
    private readonly ListBox list = new() { SelectionMode = SelectionMode.Multiple };
    private readonly TextBox search = new() { Watermark = "Search series, title, publisher, issue…" };
    private readonly ComboBox savedLists = new();
    private readonly ComboBox filter = new() { ItemsSource = new[] { "All", "Unread", "Read", "Errors" }, SelectedIndex = 0 };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock details = new() { TextWrapping = TextWrapping.Wrap };
    private readonly string libraryPath;
    private LocalLibrary library = new();
    private CancellationTokenSource? active;
    private bool loadFailed;

    public MainWindow(bool smoke = false)
    {
        Title = "ComicRack Linux — development preview";
        Width = 1200; Height = 800; MinWidth = 760; MinHeight = 450;
        var config = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(config)) config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        libraryPath = Path.Combine(config, "comicrack-linux", "library.json");
        if (!smoke)
        {
            try { library = LocalLibrary.Load(libraryPath); }
            catch (Exception ex) { loadFailed = true; status.Text = "Library load failed; writes disabled: " + ex.Message; }
        }
        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal };
        toolbar.Children.Add(ActionButton("Add folder", Scan));
        toolbar.Children.Add(ActionButton("Import ComicRack", ImportDatabase));
        toolbar.Children.Add(ActionButton("Import reading list", ImportList));
        toolbar.Children.Add(ActionButton("New reading list", () => NewList(false)));
        toolbar.Children.Add(ActionButton("New smart list", () => NewList(true)));
        toolbar.Children.Add(ActionButton("Edit metadata", Edit));
        toolbar.Children.Add(ActionButton("Read comic", Read));
        toolbar.Children.Add(ActionButton("Fetch Comic Vine metadata", Scrape));
        toolbar.Children.Add(ActionButton("Mark read", () => Mark(true)));
        toolbar.Children.Add(ActionButton("Mark unread", () => Mark(false)));
        toolbar.Children.Add(ActionButton("Cancel operation", () => { active?.Cancel(); return Task.CompletedTask; }));
        var sidebar = new StackPanel { Spacing = 8, Margin = new Thickness(10) };
        sidebar.Children.Add(new TextBlock { Text = "Library", FontSize = 20 });
        sidebar.Children.Add(filter);
        sidebar.Children.Add(new TextBlock { Text = "Saved lists" });
        sidebar.Children.Add(savedLists);
        sidebar.Children.Add(ActionButton("Add selected to list", AddToList));
        sidebar.Children.Add(ActionButton("Remove from list", RemoveFromList));
        sidebar.Children.Add(ActionButton("Move selected up", () => MoveInList(-1)));
        sidebar.Children.Add(ActionButton("Move selected down", () => MoveInList(1)));
        sidebar.Children.Add(ActionButton("Delete saved list", DeleteList));
        ReloadLists();
        savedLists.SelectionChanged += (_, _) => Refresh();
        sidebar.Children.Add(new TextBlock { Text = "Details", FontSize = 18 });
        sidebar.Children.Add(details);
        var center = new Grid { ColumnDefinitions = new ColumnDefinitions("250,*") };
        center.Children.Add(sidebar);
        Grid.SetColumn(list, 1); center.Children.Add(list);
        var root = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        DockPanel.SetDock(toolbar, Dock.Top); root.Children.Add(toolbar);
        DockPanel.SetDock(search, Dock.Top); root.Children.Add(search);
        DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);
        root.Children.Add(center); Content = root;
        search.TextChanged += (_, _) => Refresh();
        filter.SelectionChanged += (_, _) => Refresh();
        list.SelectionChanged += (_, _) => ShowDetails();
        list.DoubleTapped += async (_, _) => await Guard(Read);
        Refresh();
    }

    private Button ActionButton(string label, Func<Task> action)
    {
        var button = new Button { Content = label, Margin = new Thickness(2) };
        button.Click += async (_, _) => await Guard(action);
        return button;
    }
    private async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { status.Text = "Cancelled. Completed file edits are retained."; }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private LibraryBook[] Selected() => list.SelectedItems?.OfType<LibraryBook>().ToArray() ?? [];
    private void Refresh()
    {
        var items = library.Search(search.Text ?? "", filter.SelectedItem as string ?? "All");
        if (savedLists.SelectedItem is SavedComicList selected)
        {
            var allowed = items.Select(x => x.Id).ToHashSet();
            items = selected.Resolve(library.Books).Where(x => allowed.Contains(x.Id));
        }
        list.ItemsSource = items.ToArray();
        if (!loadFailed && active == null) status.Text = $"{library.Books.Count:N0} comics in library";
        ShowDetails();
        if (savedLists.SelectedItem is SavedComicList { UnsupportedReason: not null } unsupported)
            status.Text = unsupported.UnsupportedReason;
    }
    private void ReloadLists()
    {
        savedLists.ItemsSource = new object[] { "All library books" }.Concat(library.Lists.Cast<object>()).ToArray();
        savedLists.SelectedIndex = 0;
    }
    private void ShowDetails()
    {
        var selected = Selected();
        details.Text = selected.Length == 1 ? selected[0].ToString() + "\n\n" + selected[0].Path +
            (selected[0].ScanError == null ? "" : "\n\n" + selected[0].ScanError) :
            $"{selected.Length} selected";
    }
    private void RequireWritable()
    {
        if (loadFailed) throw new InvalidOperationException("Library could not be loaded; refusing to overwrite it.");
        if (active != null) throw new InvalidOperationException("Another library operation is running.");
    }
    private void Save() => library.Save(libraryPath);
    private async Task<string?> PickXml(string title, string[] patterns)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = title, AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType("ComicRack files") { Patterns = patterns } } });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private async Task ImportDatabase()
    {
        RequireWritable();
        string? source = await PickXml("Select ComicRack database XML", new[] { "*.xml" });
        if (source == null) return;
        var windows = new TextBox { Watermark = @"Original Windows library root, e.g. D:\Comics" };
        var linux = new TextBox { Watermark = "Linux library root, e.g. /home/user/Comics" };
        var go = new Button { Content = "Import into local library" };
        var dialog = new Window { Title = "Map existing ComicRack paths", Width = 620, Height = 250, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = "The original database is read-only. Enter both roots to remap files, or leave both blank to preserve paths.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(windows); panel.Children.Add(linux); panel.Children.Add(go); dialog.Content = panel;
        go.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(this)) return;
        if (string.IsNullOrWhiteSpace(windows.Text) != string.IsNullOrWhiteSpace(linux.Text))
            throw new ArgumentException("Provide both roots or neither.");
        if (!string.IsNullOrWhiteSpace(linux.Text) && !Path.IsPathFullyQualified(linux.Text))
            throw new ArgumentException("Linux root must be an absolute path.");
        RequireWritable(); active = new CancellationTokenSource();
        try
        {
            var imported = await Task.Run(() => ComicRackImport.ImportDatabase(source, windows.Text ?? "", linux.Text ?? "", active.Token), active.Token);
            var paths = library.Books.ToDictionary(x => x.Path, StringComparer.Ordinal);
            var ids = library.Books.ToDictionary(x => x.Id);
            var remap = new Dictionary<Guid,Guid>();
            int added = 0;
            foreach (var book in imported.Books)
            {
                if (paths.TryGetValue(book.Path, out var old)) { remap[book.Id] = old.Id; old.OriginalXml ??= book.OriginalXml; continue; }
                if (ids.TryGetValue(book.Id, out var existing)) { remap[book.Id] = existing.Id; continue; }
                library.Books.Add(book); paths.Add(book.Path,book); ids.Add(book.Id,book); added++;
            }
            foreach (var item in imported.Lists)
            {
                item.BookIds = item.BookIds.Select(id => remap.GetValueOrDefault(id,id)).ToList();
                if (!library.Lists.Any(x => x.Id == item.Id)) library.Lists.Add(item);
            }
            Save(); ReloadLists(); Refresh();
            status.Text = $"Imported {added} books; {imported.Lists.Count} list definitions; {imported.Warnings.Count} warnings. " +
                string.Join(" | ", imported.Warnings.Take(3));
        }
        finally { active.Dispose(); active = null; }
    }

    private async Task ImportList()
    {
        RequireWritable();
        var path = await PickXml("Select ComicRack reading list", new[] { "*.cbl", "*.xml" });
        if (path == null) return;
        RequireWritable();
        var result = await Task.Run(() => ComicRackImport.ImportReadingList(path, library.Books.ToArray()));
        library.Lists.Add(result.List); Save(); ReloadLists(); savedLists.SelectedItem = result.List;
        status.Text = $"Imported {result.List.BookIds.Count} list entries; {result.Warnings.Count} warnings. " + string.Join(" | ", result.Warnings.Take(3));
    }

    private async Task AddToList()
    {
        RequireWritable();
        var selected = Selected();
        if (selected.Length == 0) throw new InvalidOperationException("Select comics first.");
        var lists = library.Lists.Where(l => !l.Smart && l.UnsupportedReason == null).ToArray();
        if (lists.Length == 0) throw new InvalidOperationException("Create a reading list first.");
        var choice = new ComboBox { ItemsSource = lists, SelectedIndex = 0 };
        var button = new Button { Content = "Add comics" };
        var dialog = new Window { Title = "Add to reading list", Width = 400, Height = 160, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(choice); panel.Children.Add(button); dialog.Content = panel;
        button.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(this) || choice.SelectedItem is not SavedComicList target) return;
        foreach (var book in selected) if (!target.BookIds.Contains(book.Id)) target.BookIds.Add(book.Id);
        Save(); Refresh();
    }
    private SavedComicList RequireStaticList() =>
        savedLists.SelectedItem is SavedComicList { Smart: false, UnsupportedReason: null } target ?
            target : throw new InvalidOperationException("Select a regular reading list first.");
    private Task RemoveFromList()
    {
        RequireWritable();
        var target = RequireStaticList();
        var ids = Selected().Select(b => b.Id).ToHashSet();
        target.BookIds.RemoveAll(ids.Contains);
        Save(); Refresh(); return Task.CompletedTask;
    }
    private Task MoveInList(int direction)
    {
        RequireWritable();
        var target = RequireStaticList();
        var selected = Selected();
        if (selected.Length != 1) throw new InvalidOperationException("Select exactly one comic to move.");
        int old = target.BookIds.IndexOf(selected[0].Id), next = old + direction;
        if (old >= 0 && next >= 0 && next < target.BookIds.Count)
        {
            (target.BookIds[old],target.BookIds[next]) = (target.BookIds[next],target.BookIds[old]);
            Save(); Refresh(); list.SelectedItem = selected[0];
        }
        return Task.CompletedTask;
    }
    private async Task DeleteList()
    {
        RequireWritable();
        if (savedLists.SelectedItem is not SavedComicList target) throw new InvalidOperationException("Select a saved list.");
        var confirm = new Window { Title = "Delete list", Width = 460, Height = 170, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "Delete the list " + target.Name + "? Comic files will not be deleted.", TextWrapping = TextWrapping.Wrap });
        var button = new Button { Content = "Delete list only" };
        button.Click += (_, _) => confirm.Close(true); panel.Children.Add(button); confirm.Content = panel;
        if (!await confirm.ShowDialog<bool>(this)) return;
        library.Lists.Remove(target); Save(); ReloadLists(); Refresh();
    }

    private async Task NewList(bool smart)
    {
        RequireWritable();
        var selected = Selected();
        if (!smart && selected.Length == 0) throw new InvalidOperationException("Select comics for the reading list.");
        var name = new TextBox { Watermark = "List name" };
        var field = new ComboBox { ItemsSource = new[] { "Series", "Title", "Publisher", "Number", "Year", "Volume", "Format", "Read", "Path" }, SelectedIndex = 0 };
        var op = new ComboBox { ItemsSource = new[] { "Contains", "Equals", "Starts with", "Ends with" }, SelectedIndex = 0 };
        var value = new TextBox { Watermark = "Match value" };
        var negate = new CheckBox { Content = "Negate rule" };
        var go = new Button { Content = "Create list" };
        var dialog = new Window { Title = smart ? "New smart list" : "New reading list", Width = 420, Height = smart ? 350 : 160, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(name);
        if (smart) { panel.Children.Add(field); panel.Children.Add(op); panel.Children.Add(value); panel.Children.Add(negate); }
        panel.Children.Add(go); dialog.Content = panel; go.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(this)) return;
        if (string.IsNullOrWhiteSpace(name.Text)) throw new ArgumentException("List name required.");
        var entry = new SavedComicList { Name = name.Text, Smart = smart };
        if (smart) entry.Rules.Add(new ComicRule { Field = (string)field.SelectedItem!, Operator = (string)op.SelectedItem!, Value = value.Text ?? "", Negate = negate.IsChecked == true });
        else entry.BookIds = selected.Select(x => x.Id).ToList();
        library.Lists.Add(entry); Save(); ReloadLists(); savedLists.SelectedItem = entry;
    }

    private async Task Scan()
    {
        RequireWritable();
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, Title = "Select comic library folder" });
        if (folders.Count == 0) return;
        var path = folders[0].TryGetLocalPath() ?? throw new IOException("Select a local folder.");
        RequireWritable();
        active = new CancellationTokenSource();
        try
        {
            var books = await LocalLibrary.ScanAsync(path, new Progress<int>(n => status.Text = $"Scanning… {n:N0} comics"), active.Token);
            library.Merge(books); Save();
        }
        finally { active.Dispose(); active = null; Refresh(); }
    }

    private async Task Edit()
    {
        RequireWritable();
        var books = Selected();
        if (books.Length == 0) throw new InvalidOperationException("Select one or more comics first.");
        var dialog = new Window { Title = $"Edit metadata — {books.Length} selected", Width = 560, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var form = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        form.Children.Add(new TextBlock { Text = "Check fields to change. Unchecked fields remain untouched. Only ZIP-based comics are writable in this preview.", TextWrapping = TextWrapping.Wrap });
        var fields = new Dictionary<string,(CheckBox Enabled, TextBox Value)>();
        foreach (string key in new[] { "Series", "Number", "Title", "Year", "Publisher", "Writer", "Penciller", "Genre", "Tags", "Summary" })
        {
            var check = new CheckBox { Content = key, MinWidth = 100 };
            string value = books.Length == 1 ? key switch { "Series" => books[0].Series, "Number" => books[0].Number, "Title" => books[0].Title, "Year" => books[0].Year, "Publisher" => books[0].Publisher, _ => "" } : "";
            var input = new TextBox { Text = value, Watermark = "New value" };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*") };
            row.Children.Add(check); Grid.SetColumn(input, 1); row.Children.Add(input);
            form.Children.Add(row); fields[key] = (check,input);
        }
        var apply = new Button { Content = "Apply with backups" };
        apply.Click += (_, _) => dialog.Close(true);
        form.Children.Add(apply);
        dialog.Content = new ScrollViewer { Content = form };
        if (!await dialog.ShowDialog<bool>(this)) return;
        var patch = fields.Where(x => x.Value.Enabled.IsChecked == true).ToDictionary(x => x.Key, x => (string?)x.Value.Value.Text ?? "");
        if (patch.Count == 0) return;
        RequireWritable();
        active = new CancellationTokenSource();
        var results = new List<MetadataEditResult>();
        var successful = new List<LibraryBook>();
        try
        {
            var edits = await ZipMetadataWriter.EditBatchAsync(books.Select(x => x.Path), patch, true,
                new Progress<MetadataEditResult>(r => status.Text = (r.Success ? "Saved " : "Failed ") + Path.GetFileName(r.Path)), active.Token);
            results.AddRange(edits);
        }
        finally
        {
            // Re-read selected files even after cancellation: some edits may have completed.
            successful = await Task.Run(() => books.Select(x => LocalLibrary.Inspect(x.Path)).ToList());
            library.Merge(successful); Save(); active.Dispose(); active = null; Refresh();
        }
        status.Text = $"{results.Count(x => x.Success)} saved; {results.Count(x => !x.Success)} failed. " +
            string.Join(" | ", results.Where(x => !x.Success).Take(3).Select(x => Path.GetFileName(x.Path) + ": " + x.Error));
    }
    private async Task Scrape()
    {
        RequireWritable();
        var books = Selected();
        if (books.Length == 0) throw new InvalidOperationException("Select a run of comics.");
        if (books.Select(x => x.Series).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 1)
            throw new InvalidOperationException("Select comics from one series at a time.");
        string keyPath = Path.Combine(Path.GetDirectoryName(libraryPath)!, "comicvine.key");
        var key = new TextBox { Text = LocalApiKey.Load(keyPath), PasswordChar = '●', Watermark = "Comic Vine API key" };
        var volume = new TextBox { Watermark = "Numeric Comic Vine volume ID" };
        var remember = new CheckBox { Content = "Save key locally (owner-only file, not encrypted)", IsChecked = true };
        var lookup = new Button { Content = "Look up selected issues" };
        var dialog = new Window { Title = "Comic Vine — batch lookup", Width = 560, Height = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var form = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        form.Children.Add(new TextBlock { Text = "Select the exact Comic Vine volume for this run. Metadata matches by issue number; review before saving.", TextWrapping = TextWrapping.Wrap });
        form.Children.Add(key); form.Children.Add(volume); form.Children.Add(remember); form.Children.Add(lookup);
        dialog.Content = form; lookup.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(this)) return;
        if (!int.TryParse(volume.Text, out int id) || id <= 0 || string.IsNullOrWhiteSpace(key.Text))
            throw new ArgumentException("Enter an API key and numeric volume ID.");
        RequireWritable();
        if (remember.IsChecked == true) LocalApiKey.Save(keyPath, key.Text);
        else if (File.Exists(keyPath)) File.Delete(keyPath);
        active = new CancellationTokenSource();
        int saved = 0, failed = 0;
        try
        {
            var issues = await new ComicVineClient().GetVolumeIssuesAsync(key.Text, id,
                new Progress<int>(n => status.Text = $"Fetched {n} online issues…"), active.Token);
            var matches = books.Select(book => (Book:book, Issue:ComicVineClient.Match(issues,book.Number))).ToArray();
            var confirm = new Window { Title = "Review Comic Vine matches", Width = 750, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var panel = new DockPanel { Margin = new Thickness(12) };
            var commit = new Button { Content = "Save matched metadata with backups" };
            commit.Click += (_, _) => confirm.Close(true);
            DockPanel.SetDock(commit, Dock.Bottom); panel.Children.Add(commit);
            var header = new TextBlock { Text = $"{matches.Count(x => x.Issue != null)} of {books.Length} matched. Verify the volume and titles before applying.", TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
            panel.Children.Add(new ListBox { ItemsSource = matches.Select(m => $"#{m.Book.Number} — {m.Book.Title} → " +
                (m.Issue == null ? "No unique match" : m.Issue.Title + " (" + m.Issue.Date + ")")).ToArray() });
            confirm.Content = panel;
            if (!await confirm.ShowDialog<bool>(this)) return;
            foreach (var match in matches.Where(x => x.Issue != null))
            {
                active.Token.ThrowIfCancellationRequested();
                try
                {
                    var patch = ComicVineClient.Patch(match.Issue!);
                    await Task.Run(() => ZipMetadataWriter.Edit(match.Book.Path, patch, true, active.Token), active.Token);
                    saved++;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { failed++; }
                status.Text = $"Comic Vine: {saved} saved, {failed} failed";
            }
        }
        finally
        {
            try { library.Merge(await Task.Run(() => books.Select(x => LocalLibrary.Inspect(x.Path)).ToList())); Save(); }
            finally { active.Dispose(); active = null; Refresh(); }
        }
        status.Text = $"Comic Vine: {saved} saved, {failed} failed; {books.Length-saved-failed} skipped.";
    }

    private Task Mark(bool value)
    {
        RequireWritable();
        foreach (var book in Selected()) book.Read = value;
        Save(); Refresh(); return Task.CompletedTask;
    }
    private async Task Read()
    {
        RequireWritable();
        var selected = Selected();
        if (selected.Length != 1) throw new InvalidOperationException("Select exactly one comic to read.");
        var book = selected[0];
        var pages = await Task.Run(() => ComicArchive.ListPages(book.Path));
        if (pages.Count == 0) throw new InvalidDataException("No image pages found.");
        var reader = new ReaderWindow(book, pages);
        await reader.ShowDialog(this);
        Save(); Refresh();
    }
}

internal sealed class ReaderWindow : Window
{
    private readonly LibraryBook book;
    private readonly IReadOnlyList<ComicPage> pages;
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock caption = new() { VerticalAlignment = VerticalAlignment.Center };
    private int page;
    private bool busy;
    public ReaderWindow(LibraryBook book, IReadOnlyList<ComicPage> pages)
    {
        this.book = book; this.pages = pages;
        page = Math.Clamp(book.LastPage, 0, pages.Count - 1);
        Title = book.ToString(); Width = 950; Height = 850;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (name,delta) in new[] { ("First", -pages.Count), ("Previous", -1), ("Next", 1), ("Last", pages.Count) })
        {
            var button = new Button { Content = name };
            button.Click += async (_, _) => { if (!busy) { page = Math.Clamp(page + delta, 0, pages.Count - 1); await Render(); } };
            bar.Children.Add(button);
        }
        bar.Children.Add(caption);
        var dock = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); dock.Children.Add(bar); dock.Children.Add(image); Content = dock;
        Opened += async (_, _) => await Render();
        Closed += (_, _) => { (image.Source as IDisposable)?.Dispose(); image.Source = null; };
    }
    private async Task Render()
    {
        busy = true;
        try
        {
            var bytes = await Task.Run(() => ComicArchive.ReadPage(book.Path, pages[page]));
            using var stream = new MemoryStream(bytes);
            var bitmap = new Bitmap(stream);
            if (!IsVisible) { bitmap.Dispose(); return; }
            var previous = image.Source as IDisposable; image.Source = bitmap; previous?.Dispose();
            caption.Text = $"{page + 1} / {pages.Count}";
            book.LastPage = page; if (page == pages.Count - 1) book.Read = true;
        }
        catch (Exception ex) { caption.Text = "Page error: " + ex.Message; }
        finally { busy = false; }
    }
}
