using System.Text.Json;
using cYo.Projects.ComicRack.Engine;

namespace ComicRack.Linux.Core;

public sealed class LibraryBook
{
    public string Path { get; set; } = "";
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Volume { get; set; } = "";
    public string Format { get; set; } = "";
    public string? OriginalXml { get; set; }
    public Dictionary<string,string?> Metadata { get; set; } = new();
    public Dictionary<string,string?> LocalOverrides { get; set; } = new();
    public string? Field(string key) => key switch {
        "Series" => Series, "Number" => Number, "Title" => Title, "Year" => Year,
        "Publisher" => Publisher, "Volume" => Volume, "Format" => Format,
        _ => Metadata.GetValueOrDefault(key)
    };
    public void ApplyFields(IReadOnlyDictionary<string,string?> changes, bool local)
    {
        foreach (var (key,value) in changes)
        {
            Metadata[key] = value;
            if (local) LocalOverrides[key] = value;
            switch (key) {
                case "Series": Series = value ?? ""; break;
                case "Number": Number = value ?? ""; break;
                case "Title": Title = value ?? ""; break;
                case "Year": Year = value ?? ""; break;
                case "Publisher": Publisher = value ?? ""; break;
                case "Volume": Volume = value ?? ""; break;
                case "Format": Format = value ?? ""; break;
            }
        }
    }
    public string Series { get; set; } = "";
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string Year { get; set; } = "";
    public int LastPage { get; set; }
    public int? FurthestPageRead { get; set; }
    public int? OpenedCount {get;set;}
    public bool HasRecordedOpen=>Read||LastPage>0||FurthestPageRead>0||OpenedCount>0||DateTimeOffset.TryParse(Field("OpenedTime"),System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AllowWhiteSpaces,out var date)&&date.Year>1;
    public int ReadingPercentage=>Read?100:HasRecordedOpen&&int.TryParse(Field("PageCount"),out int pages)&&pages>0?(int)Math.Clamp(100L*((long)(FurthestPageRead??LastPage)+1)/pages,0,99):0;
    public List<int> Bookmarks { get; set; } = new();
    public bool RightToLeft { get; set; }
    public bool Read { get; set; }
    public string? ScanError { get; set; }
    public long? ScannedLength { get; set; }
    public long? ImportedFileSize {get;set;}
    public long? ScannedWriteTicks { get; set; }
    public override string ToString() => $"{Series}  #{Number}  {Title}  {Year}  {Publisher}" +
        (Read ? "  [Read]" : "") + (ScanError == null ? "" : "  [Error]");
}

public sealed record BrowserPaneLayout(string Dock,int Width)
{
    public string DetailsDock {get;init;}="Together";
    public int DetailsSize {get;init;}=250;
    public static BrowserPaneLayout Default {get;}=new("Left",250);
    public void Validate(){
        if(Dock is not ("Left" or "Right" or "Top" or "Bottom" or "Hidden" or "Floating")||DetailsDock is not ("Together" or "Left" or "Right" or "Top" or "Bottom" or "Hidden" or "Floating")||DetailsSize<180||DetailsSize>500||Width<180||Width>500)throw new InvalidDataException("Invalid library pane layout.");
    }
}
public sealed record BrowserWorkspace(string Name,string[] Columns,string Search,string Filter,string? Series,string? Publisher,int SortIndex,bool Descending,Guid? ListId)
{
    public BrowserPaneLayout PaneLayout {get;init;}=BrowserPaneLayout.Default;
    public override string ToString()=>Name;
    public void Validate(){
        if(PaneLayout==null)throw new InvalidDataException("Missing workspace pane layout.");
        PaneLayout.Validate();
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>100||Name.Any(char.IsControl)||Columns==null||Columns.Length is <1 or >10||
           Columns.Distinct(StringComparer.Ordinal).Count()!=Columns.Length||Columns.Any(c=>!LocalLibrary.AvailableBrowserColumns.Contains(c))||
           Search==null||Search.Length>4096||Filter is not ("All" or "Unread" or "Read" or "Errors")||SortIndex<0||SortIndex>18)
            throw new InvalidDataException("Invalid browser workspace.");
    }
    public static List<BrowserWorkspace> Upsert(IEnumerable<BrowserWorkspace> existing,BrowserWorkspace workspace){
        workspace.Validate();var list=existing.ToList();
        int index=list.FindIndex(w=>w.Name.Equals(workspace.Name,StringComparison.OrdinalIgnoreCase));
        if(index>=0)list[index]=workspace;
        else{if(list.Count>=128)throw new InvalidOperationException("Workspace limit reached.");list.Add(workspace);}
        return list;
    }
}
public sealed class LocalLibrary
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".cbz", ".cbr", ".cb7", ".cbt", ".zip", ".rar", ".7z", ".tar", ".pdf" };
    public static readonly string[] DefaultBrowserColumns=["Series","Number","Volume","Title","Year","Publisher","Status"];
    public static readonly string[] AvailableBrowserColumns=DefaultBrowserColumns.Concat(new[]{"Writer","Penciller","CoverArtist","Genre","Tags","Format","PageCount","FileName","FileSize","ReadingProgress","Rating","BookOwner","BookCondition","BookCollectionStatus","BookLocation","ISBN","AddedTime","ReleasedTime","OpenedTime","Imprint","Count","AlternateSeries","AlternateNumber","AlternateCount","Month","Day","Inker","Colorist","Letterer","Editor","Translator","LanguageISO","AgeRating","BlackAndWhite","Manga","CommunityRating","BookPrice","BookAge","BookStore","SeriesComplete","Characters","Teams","Locations","Web","ScanInformation","StoryArc","SeriesGroup","MainCharacterOrTeam","Review","Checked","Summary","Notes","BookNotes","PreferredFrontCover"}).ToArray();
    public List<string> BrowserColumns {get;set;}=DefaultBrowserColumns.ToList();
    public List<BrowserWorkspace> BrowserWorkspaces {get;set;}=new();
    public BrowserPaneLayout BrowserLayout {get;set;}=BrowserPaneLayout.Default;
    public List<LibraryBook> Books { get; set; } = new();
    public List<SavedComicList> Lists { get; set; } = new();
    public List<DataRuleSet> DataRules { get; set; } = new();
    public List<string> ScanRoots { get; set; } = new();
    public List<DataPlan> LastDataEdits { get; set; } = new();
    public List<OrganizerProfile> OrganizerProfiles {get;set;}=new();
    public string? OrganizerTemplate { get; set; }
    public bool OrganizerInPlace {get;set;}
    public LegacyOrganizerFilter? OrganizerImportedFilter {get;set;}
    public OrganizerFormatting? OrganizerFormatting {get;set;}
    public bool OrganizerNumberCollisions { get; set; }
    public List<string> OrganizerExcludedFolders {get;set;}=new();
    public List<OrganizerValuePreference> OrganizerValuePreferences {get;set;}=new();
    public List<OrganizerRelink> LastOrganizerRelinks { get; set; } = new();

    public static LocalLibrary Load(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<LocalLibrary>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Invalid library.") : new();

    public void Save(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(output, this);
                output.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static LibraryBook Inspect(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var name = ComicNameInfo.FromFilePath(path);
        var book = new LibraryBook { Path = path, Series = name.Series, Number = name.Number,
            Title = name.Title, Year = name.Year > 0 ? name.Year.ToString() : "", Volume = name.Volume > 0 ? name.Volume.ToString() : "", Format = name.Format };
        try
        {
            var before = new FileInfo(path);
            long length = before.Length, ticks = before.LastWriteTimeUtc.Ticks;
            var info = ComicArchive.ReadMetadata(path, token);
            if (info != null)
            {
                book.Series = info.Get("Series") ?? book.Series;
                book.Number = info.Get("Number") ?? book.Number;
                book.Title = info.Get("Title") ?? book.Title;
                book.Year = info.Get("Year") ?? book.Year;
                book.Publisher = info.Get("Publisher") ?? "";
                book.Volume = info.Get("Volume") ?? book.Volume;
                book.Format = info.Get("Format") ?? book.Format;
                foreach (string field in MetadataFields.All.Where(MetadataFields.IsArchiveField))
                    if (info.Get(field) is string value) book.Metadata[field] = value;
            }
            before.Refresh();
            if (before.Length != length || before.LastWriteTimeUtc.Ticks != ticks)
                throw new IOException("File changed during inspection; rescan required.");
            book.ScannedLength=length; book.ScannedWriteTicks=ticks;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { book.ScanError = ex.GetType().Name + ": " + ex.Message; }
        return book;
    }

    public static Task<List<LibraryBook>> ScanAsync(string root, IProgress<int>? progress = null, CancellationToken token = default) =>
        Task.Run(() =>
        {
            var result = new List<LibraryBook>();
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (string path in Directory.EnumerateFiles(root, "*", options))
            {
                token.ThrowIfCancellationRequested();
                if (!Extensions.Contains(System.IO.Path.GetExtension(path))) continue;
                result.Add(Inspect(path, token));
                if (result.Count % 25 == 0) progress?.Report(result.Count);
            }
            progress?.Report(result.Count);
            return result;
        }, token);

    public static bool IsComicPath(string path) => Extensions.Contains(System.IO.Path.GetExtension(path));

    public void Merge(IEnumerable<LibraryBook> books)
    {
        var index = Books.ToDictionary(b => b.Path, StringComparer.Ordinal);
        string addedTime=DateTimeOffset.Now.ToString("O",System.Globalization.CultureInfo.InvariantCulture);
        foreach (var book in books)
        {
            if (index.TryGetValue(book.Path, out var old))
            {
                book.Id = old.Id;
                book.OriginalXml ??= old.OriginalXml;
                book.ImportedFileSize ??=old.ImportedFileSize;
                book.LastPage = old.LastPage;
                book.FurthestPageRead = old.FurthestPageRead;
                book.OpenedCount=old.OpenedCount;
                book.Bookmarks = old.Bookmarks.ToList();
                book.RightToLeft = old.RightToLeft;
                book.Read = old.Read;
                if (book.ScanError != null)
                {
                    // Preserve known metadata on a failed rescan.
                    old.ScanError = book.ScanError;
                    continue;
                }
                foreach(var pair in old.Metadata.Where(p=>MetadataFields.IsLocalOnlyField(p.Key)))book.Metadata[pair.Key]=pair.Value;
                book.ApplyFields(old.LocalOverrides, local: true);
            }
            else if(!book.Metadata.ContainsKey("AddedTime")&&!book.LocalOverrides.ContainsKey("AddedTime")&&book.OriginalXml==null)
            {
                // Only newly admitted native books receive a timestamp. Never invent a date on a rescan or import.
                book.ApplyFields(new Dictionary<string,string?>{{"AddedTime",addedTime}},local:false);
            }
            index[book.Path] = book;
        }
        Books = index.Values.ToList();
    }
    public IEnumerable<LibraryBook> Filter(string query, string filter) =>
        Books.Where(b => (filter == "All" || (filter == "Unread" && !b.Read) ||
            (filter == "Read" && b.Read) || (filter == "Errors" && b.ScanError != null)) &&
            (string.IsNullOrWhiteSpace(query) || new[] { b.Series, b.Title, b.Publisher, b.Number, b.Year, b.Path }
                .Concat(b.Metadata.Values.OfType<string>())
                .Any(s => s.Contains(query, StringComparison.OrdinalIgnoreCase))));
    public IEnumerable<LibraryBook> Search(string query,string filter)=>SortDefault(Filter(query,filter));
    public static IComparer<string> IssueNumberComparer=>NaturalNameComparer.Instance;
    public static IEnumerable<LibraryBook> SortDefault(IEnumerable<LibraryBook> books)=>
        books.OrderBy(b=>b.Series,StringComparer.OrdinalIgnoreCase).ThenBy(b=>b.Year)
            .ThenBy(b=>b.Number,NaturalNameComparer.Instance);
}
