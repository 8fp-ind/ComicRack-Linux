using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ComicRack.Linux.Core;
using cYo.Projects.ComicRack.Engine;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAILED: " + name);
    Console.WriteLine("PASS: " + name);
}

static ComicInfoDocument Parse(string xml)
{
    using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
    return ComicInfoDocument.Read(input);
}

var checkedRule = new ComicRule { Field="Checked", Operator="Equals", Value="Yes" };
checkedRule.Validate();
var checkedBook = new LibraryBook();
Check(!checkedRule.Matches(checkedBook), "Unchecked default");
checkedBook.ApplyFields(MetadataFields.Validate(new Dictionary<string,string?> { ["Checked"]="Yes" }),true);
Check(checkedRule.Matches(checkedBook), "Checked smart-list matcher");
Check(MetadataFields.IsLocalOnlyField("Checked"), "Checked remains library-only");

var weekRule = new ComicRule { Field="Week", Operator="Numeric equals", Value="2" };
weekRule.Validate();
var weekBook = new LibraryBook { Year="2024" };
weekBook.ApplyFields(new Dictionary<string,string?> { ["Month"]="1", ["Day"]="8" },false);
Check(weekRule.Matches(weekBook), "Publication week matcher");
Check(!weekRule.Matches(new LibraryBook()), "Unknown publication week");

foreach (var dock in new[]{"Left","Right","Top","Bottom","Hidden"}) {
    var layout = new BrowserPaneLayout(dock,250);
    layout.Validate();
    var roundTrip = System.Text.Json.JsonSerializer.Deserialize<BrowserPaneLayout>(System.Text.Json.JsonSerializer.Serialize(layout));
    Check(roundTrip==layout, "Dock layout round trip: "+dock);
}

var parsed = ComicNameInfo.FromFilePath("/comics/Batman 001 (2011).cbz", false);
Check(parsed.Series == "Batman" && parsed.Number == "1" && parsed.Year == 2011, "Original parser: issue and year");
Check(ComicNameInfo.FromFilePath("/comics/Batman 002 (2011).cbz", false).Number == "2", "Original parser: consecutive issue");
Check(ArchiveDetector.Detect(new byte[] {0x52,0x61,0x72,0x21,0x1A,0x07,0x00}) == ArchiveFormat.Rar4, "RAR4 signature");
Check(ArchiveDetector.Detect(new byte[] {0x52,0x61,0x72,0x21,0x1A,0x07,0x01,0x00}) == ArchiveFormat.Rar5, "RAR5 signature");
Check(ArchiveDetector.Detect(new byte[] {0x37,0x7A,0xBC,0xAF,0x27,0x1C}) == ArchiveFormat.SevenZip, "7z signature");
Check(ArchiveDetector.Detect("%PDF-1.7"u8) == ArchiveFormat.Pdf, "PDF signature");
Check(ArchiveDetector.Detect("PK"u8) == ArchiveFormat.Unknown, "Truncated header");

var info = Parse("<ComicInfo><Series>Batman</Series><Number>1</Number><Custom flag='yes'>keep</Custom><Pages><Page Image='0' Type='FrontCover'/></Pages></ComicInfo>");
info.Set("Publisher", "DC");
info.Set("Number", "1.5");
info.Set("Series", null);
using var output = new MemoryStream();
info.Write(output);
output.Position = 0;
var xml = XDocument.Load(output);
Check(xml.Root!.Element("Number")?.Value == "1.5" && xml.Root.Element("Series") is null, "Metadata editing");
Check(xml.Root.Element("Custom")?.Attribute("flag")?.Value == "yes" &&
    xml.Root.Element("Pages")?.Element("Page")?.Attribute("Type")?.Value == "FrontCover", "Preserve unknown data and pages");

bool blocked = false;
try { info.Set("Pages", "bad"); } catch (InvalidOperationException) { blocked = true; }
Check(blocked, "Prevent destructive scalar page edit");
blocked = false;
try { Parse("<!DOCTYPE ComicInfo [<!ENTITY a 'bad'>]><ComicInfo><Title>&a;</Title></ComicInfo>"); }
catch (XmlException) { blocked = true; }
Check(blocked, "Reject DTDs");

string temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".cbr");
try
{
    using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
    using (var writer = new StreamWriter(zip.CreateEntry("ComicInfo.xml").Open()))
        writer.Write("<ComicInfo><Series>Batman</Series></ComicInfo>");
    Check(ArchiveDetector.DetectFile(temp) == ArchiveFormat.Zip, "ZIP mislabeled as CBR");
    Check(ComicInfoDocument.ReadZip(temp)?.Get("Series") == "Batman", "Read mislabeled archive metadata");
}
finally { File.Delete(temp); }
// Integration tests against actual ZIP and TAR archives, including a mislabeled CBR.
string directory = Path.Combine(Path.GetTempPath(), "comicrack-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    string first = Path.Combine(directory, "Batman 1.cbr");
    string second = Path.Combine(directory, "Batman 2.cbz");
    string bad = Path.Combine(directory, "Broken.cbz");
    void CreateZip(string path, bool includeMetadata)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (string name in new[] { "page10.jpg", "page2.jpg", "page1.jpg", "notes.txt", "__MACOSX/page3.jpg" })
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(name);
        }
        if (includeMetadata)
        {
            using var writer = new StreamWriter(zip.CreateEntry("ComicInfo.xml").Open());
            writer.Write("<ComicInfo><Series>Batman</Series><Number>1</Number><Custom keep='yes'/></ComicInfo>");
        }
    }
    CreateZip(first, true);
    CreateZip(second, false);
    File.WriteAllText(bad, "not an archive");
    var pages = ComicArchive.ListPages(first);
    Check(pages.Select(p => p.Name).SequenceEqual(new[] { "page1.jpg", "page2.jpg", "page10.jpg" }), "Natural page order and ignore system files");
    Check(Encoding.UTF8.GetString(ComicArchive.ReadPage(first, pages[1])) == "page2.jpg", "Extract page without unpacking archive");
    Check(ComicArchive.ReadMetadata(first)?.Get("Series") == "Batman", "Read metadata with upstream archive library");

    var originalBytes = File.ReadAllBytes(first);
    var backup = ZipMetadataWriter.Edit(first, new Dictionary<string, string?> { ["Publisher"] = "DC" });
    Check(backup != null && File.ReadAllBytes(backup).SequenceEqual(originalBytes), "Backup preserves original archive bytes");
    Check(ComicArchive.ReadMetadata(first)?.Get("Publisher") == "DC", "Persist metadata to archive");
    Check(ComicArchive.ReadMetadata(first)?.Get("Number") == "1", "Unedited issue number retained");
    using (var zip = ZipFile.OpenRead(first))
    {
        using var reader = new StreamReader(zip.GetEntry("notes.txt")!.Open());
        Check(reader.ReadToEnd() == "notes.txt", "Preserve unrelated archive entry");
        using var metadata = zip.GetEntry("ComicInfo.xml")!.Open();
        Check(XDocument.Load(metadata).Root!.Element("Custom")?.Attribute("keep")?.Value == "yes", "Preserve custom metadata");
    }

    var beforeFailure = File.ReadAllBytes(first);
    try
    {
        ZipMetadataWriter.Edit(first, new Dictionary<string, string?> { ["Pages"] = "invalid" });
        throw new Exception("Invalid edit was accepted");
    }
    catch (InvalidOperationException) { }
    Check(beforeFailure.SequenceEqual(File.ReadAllBytes(first)), "Failed edit leaves original intact");
    using (var cancellation = new CancellationTokenSource())
    {
        cancellation.Cancel();
        try
        {
            ZipMetadataWriter.Edit(first, new Dictionary<string, string?> { ["Title"] = "cancelled" }, cancellationToken: cancellation.Token);
            throw new Exception("Cancelled edit was accepted");
        }
        catch (OperationCanceledException) { }
    }
    Check(beforeFailure.SequenceEqual(File.ReadAllBytes(first)), "Cancelled edit leaves original intact");

    var results = await ZipMetadataWriter.EditBatchAsync(new[] { first, bad, second, first },
        new Dictionary<string, string?> { ["Writer"] = "Test Writer" }, keepBackup: false);
    Check(results.Count == 3 && results.Count(x => x.Success) == 2, "Batch edits distinct files and isolates errors");
    Check(ComicArchive.ReadMetadata(first)?.Get("Writer") == "Test Writer" &&
          ComicArchive.ReadMetadata(second)?.Get("Writer") == "Test Writer", "Batch changes persisted to both issues");
    Check(ComicArchive.ReadMetadata(first)?.Get("Number") == "1", "Batch preserves per-issue fields");

    string tarPath = Path.Combine(directory, "Batman.cbt");
    using (var writer = new System.Formats.Tar.TarWriter(File.Create(tarPath)))
    {
        var entry = new System.Formats.Tar.UstarTarEntry(System.Formats.Tar.TarEntryType.RegularFile, "page1.png");
        using var data = new MemoryStream(Encoding.UTF8.GetBytes("sample page"));
        entry.DataStream = data;
        writer.WriteEntry(entry);
    }
    var tarPages = ComicArchive.ListPages(tarPath);
    Check(tarPages.Count == 1 && Encoding.UTF8.GetString(ComicArchive.ReadPage(tarPath, tarPages[0])) == "sample page", "Read real TAR archive");
    Check(!Directory.EnumerateFiles(directory, "*.tmp").Any(), "No temporary files remain");
    var library = new LocalLibrary();
    var scanned = await LocalLibrary.ScanAsync(directory);
    Check(scanned.Count == 4 && scanned.Any(b => b.ScanError != null), "Recursive library scan isolates malformed archives");
    library.Merge(scanned);
    var item = library.Books.Single(b => b.Path == first);
    item.LastPage = 2; item.Read = true;
    string libraryFile = Path.Combine(directory, "library.json");
    library.Save(libraryFile);
    var loaded = LocalLibrary.Load(libraryFile);
    Check(loaded.Search("Batman", "Read").Single().LastPage == 2, "Persist library and reading position");
    loaded.Merge(await LocalLibrary.ScanAsync(directory));
    Check(loaded.Books.Count == 4 && loaded.Books.Single(b => b.Path == first).Read, "Rescan deduplicates and retains reading progress");
    Check(loaded.Search("Batman", "Unread").Count() == 2, "Filter unread comics");
    var online = new[] { new OnlineIssue("1","First","2020-01-02","Summary","https://comicvine.gamespot.com/"), new OnlineIssue("2","Second","2020-02-03","","") };
    Check(ComicVineClient.Match(online,"001")?.Title == "First" && ComicVineClient.Match(online,"2")?.Title == "Second", "Comic Vine matches different issues in a run");
    Check(ComicVineClient.Match(online,"3") == null && ComicVineClient.Match(online.Append(online[0]),"1") == null, "Reject missing and ambiguous online matches");
    Check(ComicVineClient.Patch(online[0])["Day"] == "2" && !ComicVineClient.Patch(online[1]).ContainsKey("Summary"), "Online metadata patch preserves fields when missing");
    string keyFile = Path.Combine(directory, "api.key");
    LocalApiKey.Save(keyFile,"test-key-not-a-real-credential");
    Check(LocalApiKey.Load(keyFile) == "test-key-not-a-real-credential", "Persist API key");
    if (!OperatingSystem.IsWindows())
        Check(File.GetUnixFileMode(keyFile) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "API key file owner-only permissions");

    string dbPath = Path.Combine(directory, "ComicDb.xml");
    Guid b1 = Guid.NewGuid(), b2 = Guid.NewGuid();
    File.WriteAllText(dbPath, $"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Books>
            <Book Id="{b1}" File="D:\Comics\Batman 1.cbr"><Series>Batman</Series><Number>1</Number><Publisher>DC</Publisher><PageCount>20</PageCount><LastPageRead>19</LastPageRead><CurrentPage>18</CurrentPage><CustomValues>retain</CustomValues></Book>
            <Book Id="{b2}" File="D:\Comics\Batman 2.cbz"><Series>Batman</Series><Number>2</Number><Publisher>DC</Publisher></Book>
          </Books>
          <ComicLists>
            <Item xsi:type="ComicIdListItem"><Name>Ordered run</Name><BookIds><guid>{b2}</guid><guid>{b1}</guid></BookIds></Item>
            <Item xsi:type="ComicSmartListItem" MatcherMode="And"><Name>DC books</Name><Matchers><ComicBookMatcher xsi:type="ComicBookPublisherMatcher"><MatchValue>DC</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Unported</Name><Matchers><ComicBookMatcher xsi:type="ComicBookGroupMatcher"/></Matchers></Item>
          </ComicLists>
        </ComicDatabase>
        """);
    var imported = ComicRackImport.ImportDatabase(dbPath, @"D:\Comics", directory);
    Check(imported.Books.Count == 2 && imported.Books[0].Path == first && imported.Books[0].Read && imported.Books[0].LastPage == 18, "Import original XML paths and reading progress");
    Check(imported.Books[0].OriginalXml!.Contains("retain"), "Preserve original record data");
    Check(imported.Lists[0].Resolve(imported.Books).Select(b=>b.Id).SequenceEqual(new[] { b2,b1 }), "Preserve original reading list order");
    Check(imported.Lists[1].Resolve(imported.Books).Count() == 2, "Evaluate supported imported smart rule");
    Check(imported.Lists[2].UnsupportedReason != null && !imported.Lists[2].Resolve(imported.Books).Any(), "Flag unsupported rules instead of silently matching");
    string cbl = Path.Combine(directory,"run.cbl");
    File.WriteAllText(cbl,$"""<ReadingList><Name>Run</Name><Books><Book Series="Batman" Number="002"/><Book><Id>{b1}</Id></Book><Book Series="Unknown" Number="1"/></Books></ReadingList>""");
    var reading = ComicRackImport.ImportReadingList(cbl, imported.Books);
    Check(reading.List.BookIds.SequenceEqual(new[] { b2,b1 }) && reading.Warnings.Count == 1, "Import CBL matching by ID or issue and report unmatched");
    bool traversalBlocked = false;
    try { ComicRackImport.MapPath(@"D:\Comics\..\outside.cbz", @"D:\Comics", directory); }
    catch (InvalidDataException) { traversalBlocked = true; }
    Check(traversalBlocked, "Reject escaping path mapping");
    var migrated = new LocalLibrary { Books = imported.Books, Lists = imported.Lists };
    migrated.Save(libraryFile);
    var restored = LocalLibrary.Load(libraryFile);
    Check(restored.Lists.Count == 3 && restored.Lists[0].Resolve(restored.Books).First().Id == b2, "Persist imported list relationships");
    restored.Merge(new[] { LocalLibrary.Inspect(first) });
    Check(restored.Books.Single(b=>b.Path==first).Id == b1, "Rescan retains imported ID");

    var patchAll = MetadataFields.Validate(new Dictionary<string,string?> {
        ["Writer"]="New writer", ["Year"]="2026", ["Month"]="02", ["Manga"]="YesAndRightToLeft", ["CommunityRating"]="4.5", ["Summary"]="Local only" });
    Check(patchAll["Month"]=="2" && patchAll["CommunityRating"]=="4.5","Validate original scalar field types");
    bool badRating=false;
    try { MetadataFields.Validate(new Dictionary<string,string?> { ["CommunityRating"]="6" }); } catch (ArgumentException) { badRating=true; }
    Check(badRating,"Reject invalid community rating");
    var editable = new LocalLibrary { Books = new() { LocalLibrary.Inspect(first) } };
    var beforeLocal = File.ReadAllBytes(first);
    editable.Books[0].ApplyFields(patchAll,local:true);
    editable.Save(libraryFile);
    editable=LocalLibrary.Load(libraryFile);
    editable.Merge(new[] {LocalLibrary.Inspect(first)});
    Check(editable.Books[0].Field("Writer")=="New writer" && editable.Books[0].Field("Summary")=="Local only" &&
        editable.Books[0].Year=="2026" && File.ReadAllBytes(first).SequenceEqual(beforeLocal),"Library-only metadata persists across reload and rescan without touching archive");

    string organizedRoot=Path.Combine(directory,"organized");
    var plans=LibraryOrganizer.Plan(editable.Books,organizedRoot);
    Check(plans.Count==1 && plans[0].Error==null && plans[0].Destination.StartsWith(organizedRoot+"/"),"Organizer plans destination");
    var copyResult=await LibraryOrganizer.CopyAsync(plans);
    Check(copyResult.Single().Success && File.Exists(first) && File.ReadAllBytes(plans[0].Destination).SequenceEqual(beforeLocal),"Organizer copies intact and preserves original");
    Check(File.GetLastWriteTimeUtc(plans[0].Destination)==File.GetLastWriteTimeUtc(first),"Organizer preserves last-write timestamp");
    string changedSource=Path.Combine(directory,"organizer-changed.cbz");
    File.Copy(first,changedSource);
    var changedBook=new LibraryBook{Path=changedSource,Series="Changed",Number="7"};
    changedBook.ApplyFields(new Dictionary<string,string?>{{CustomMetadata.Field,CustomMetadata.Set(null,"Shelf","Top")}},true);
    Check(LibraryOrganizer.BuildRelativePath(changedBook,"{Custom(Shelf)}/{Series}/{Number:000}")==
        Path.Combine("Top","Changed","007.cbz"),"Organizer custom metadata and numeric padding");
    changedBook.Number="7A";
    Check(LibraryOrganizer.BuildRelativePath(changedBook,"{Number:000}")=="7A.cbz","Organizer preserves alphanumeric issue identifiers");
    var changedPlan=LibraryOrganizer.Plan(new[]{changedBook},Path.Combine(directory,"organizer-stale")).Single();
    File.AppendAllText(changedSource,"changed after preview");
    var staleResult=(await LibraryOrganizer.CopyAsync(new[]{changedPlan})).Single();
    Check(!staleResult.Success&&!File.Exists(changedPlan.Destination)&&File.Exists(changedSource),"Organizer rejects changed source without publishing partial copy");
    var duplicate = await LibraryOrganizer.FindExactDuplicatesAsync(new[] { editable.Books[0],new LibraryBook { Path=plans[0].Destination },new LibraryBook { Path=second } });
    Check(duplicate.Count==1 && duplicate[0].Count==2,"Exact duplicate detection by hash");
    var noOverwrite=await LibraryOrganizer.CopyAsync(plans);
    Check(!noOverwrite.Single().Success && File.ReadAllBytes(plans[0].Destination).SequenceEqual(beforeLocal),"Organizer refuses existing destination");
    var collision=LibraryOrganizer.Plan(new[] {editable.Books[0],editable.Books[0]},Path.Combine(directory,"collision"));
    Check(collision[1].Error!=null,"Organizer detects planned collision");
    var organizerNumberedPlans=LibraryOrganizer.Plan(new[]{editable.Books[0],editable.Books[0]},organizedRoot,numberCollisions:true);
    Check(organizerNumberedPlans.All(p=>p.Error==null)&&organizerNumberedPlans[0].Destination.EndsWith(" (2).cbr")&&organizerNumberedPlans[1].Destination.EndsWith(" (3).cbr"),"Organizer numbers existing and in-batch collisions");
    var numberedCopies=await LibraryOrganizer.CopyAsync(organizerNumberedPlans);
    Check(numberedCopies.All(p=>p.Success)&&File.ReadAllBytes(plans[0].Destination).SequenceEqual(beforeLocal),"Numbered copies never overwrite existing comics");
    var savedOrganizer=new LocalLibrary{OrganizerTemplate="{Series}/{Number:000}",OrganizerNumberCollisions=true};
    string organizerSettingsPath=Path.Combine(directory,"organizer-settings.json");
    savedOrganizer.Save(organizerSettingsPath);
    var loadedOrganizer=LibraryRecovery.ReadValidated(organizerSettingsPath);
    Check(loadedOrganizer.OrganizerTemplate=="{Series}/{Number:000}"&&loadedOrganizer.OrganizerNumberCollisions,"Organizer preferences survive validated library reload");
    string legacyOrganizerPath=Path.Combine(directory,"legacy-organizer.lop");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profiles>
          <Profile Name="Simple" Version="2.1"><BaseFolder>D:\Comics</BaseFolder><FolderTemplate>{&lt;publisher&gt;}\{&lt;series&gt;}</FolderTemplate><FileTemplate>{&lt;series&gt;}{ #&lt;number3&gt;}</FileTemplate></Profile>
          <Profile Name="Custom" Version="2.1"><FolderTemplate>{&lt;Custom(Shelf)&gt;}</FolderTemplate><UseFileName>false</UseFileName></Profile>
          <Profile Name="Unsupported"><FileTemplate>{&lt;unrecognizedToken&gt;}</FileTemplate></Profile>
        </Profiles>
        """);
    var legacyOrganizerPatterns=LegacyOrganizerImport.Import(legacyOrganizerPath);
    Check(legacyOrganizerPatterns.Count==3&&legacyOrganizerPatterns[0].Template=="{Publisher||}/{Series||}/{Series||}{Number:000| #|}"&&legacyOrganizerPatterns[1].Template=="{Custom(Shelf)||}/{FileName}"&&legacyOrganizerPatterns[2].Error!=null,"Import original Organizer naming subset and report unsupported patterns");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Conditional"><FolderTemplate>{&lt;series&gt;}</FolderTemplate><FileTemplate>{&lt;series&gt;}{ - &lt;title&gt;}{ [Annual]&lt;?format(Annual)&gt;}{ [No year]&lt;!year&gt;}</FileTemplate></Profile>
        """);
    var organizerConditional=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var organizerConditionalBook=new LibraryBook{Path=first,Series="Batman",Title="",Format="Annual",Year=""};
    Check(organizerConditional.Template!=null&&LibraryOrganizer.BuildRelativePath(organizerConditionalBook,organizerConditional.Template)==Path.Combine("Batman","Batman [Annual] [No year].cbr"),"Imported optional and literal conditional affixes");
    organizerConditionalBook.Title="Return";organizerConditionalBook.Format="Series";organizerConditionalBook.Year="2020";
    Check(LibraryOrganizer.BuildRelativePath(organizerConditionalBook,organizerConditional.Template!)==Path.Combine("Batman","Batman - Return.cbr"),"Optional affix and conditional exclusion");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Defaults"><FolderTemplate>{&lt;publisher&gt;}</FolderTemplate><FileTemplate>{&lt;series&gt;}{ - &lt;title&gt;}{ #&lt;number3&gt;}</FileTemplate><EmptyData><Item Name="Publisher" Value="Independent"/><Item Name="ShadowTitle" Value=" (Untitled)"/><Item Name="ShadowNumber" Value=" Special"/></EmptyData></Profile>
        """);
    var organizerDefaultsProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var organizerDefaultsBook=new LibraryBook{Path=first,Series="Batman",Publisher="",Title="",Number=""};
    Check(organizerDefaultsProfile.Template!=null&&LibraryOrganizer.BuildRelativePath(organizerDefaultsBook,organizerDefaultsProfile.Template)==Path.Combine("Independent","Batman(Untitled)Special.cbr"),"Imported empty defaults replace absent values without normal affixes");
    organizerDefaultsBook.Publisher="DC";organizerDefaultsBook.Title="Return";organizerDefaultsBook.Number="7";
    Check(LibraryOrganizer.BuildRelativePath(organizerDefaultsBook,organizerDefaultsProfile.Template!)==Path.Combine("DC","Batman - Return #007.cbr"),"Present values retain normal affixes and padding");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Regex"><FolderTemplate>{&lt;series&gt;}</FolderTemplate><FileTemplate>{&lt;series&gt;}{ [Annual]&lt;?format(!^Ann.*)&gt;}{ [Other]&lt;!format(!^Ann.*)&gt;}</FileTemplate></Profile>
        """);
    var organizerRegexProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var organizerRegexBook=new LibraryBook{Path=first,Series="Batman",Format="Annual"};
    Check(organizerRegexProfile.Template!=null&&LibraryOrganizer.BuildRelativePath(organizerRegexBook,organizerRegexProfile.Template)==Path.Combine("Batman","Batman [Annual].cbr"),"Legacy Organizer anchored regex match");
    organizerRegexBook.Format="Not Annual";
    Check(LibraryOrganizer.BuildRelativePath(organizerRegexBook,organizerRegexProfile.Template!)==Path.Combine("Batman","Batman [Other].cbr"),"Legacy regex uses beginning-of-string semantics");
    Check(new[]{"10","2","1"}.OrderBy(x=>x,LocalLibrary.IssueNumberComparer).SequenceEqual(new[]{"1","2","10"}),"Public issue comparer supports desktop numeric sorting");
    var organizerFiltered=LibraryOrganizer.Plan(new[]{organizerRegexBook,editable.Books[0]},Path.Combine(directory,"filtered-organizer"),includedIds:new HashSet<Guid>{organizerRegexBook.Id});
    Check(organizerFiltered[0].Error==null&&organizerFiltered[1].Error=="Excluded by Organizer filter","Organizer plan filters by saved-list membership");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Excluded"><FolderTemplate>{&lt;series&gt;}</FolderTemplate><FileTemplate>{&lt;number&gt;}</FileTemplate><ExcludeRules Operator="All" ExcludeMode="Do not"><ExcludeRule Field="Publisher" Operator="is" Value="DC"/><ExcludeRule Field="Year" Operator="greater than" Value="2000"/></ExcludeRules></Profile>
        """);
    var organizerExclusionProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var organizerExclusionBook=new LibraryBook{Path=first,Publisher="DC",Year="2020"};
    Check(organizerExclusionProfile.Filter!=null&&!organizerExclusionProfile.Filter.Includes(organizerExclusionBook),"Original Do not All exclusion");
    organizerExclusionBook.Year="1999";
    Check(organizerExclusionProfile.Filter!.Includes(organizerExclusionBook),"Original All requires every rule");
    var organizerOnlyFilter=organizerExclusionProfile.Filter with{Mode="Only",Operator="Any"};
    Check(organizerOnlyFilter.Includes(organizerExclusionBook),"Original Only Any inclusion");
    organizerExclusionBook.Publisher="dc";
    Check(!organizerOnlyFilter.Includes(organizerExclusionBook),"Original exclusions use case-sensitive equality");
    var organizerFilterLibrary=new LocalLibrary{OrganizerTemplate=organizerExclusionProfile.Template,OrganizerImportedFilter=organizerOnlyFilter};
    organizerFilterLibrary.Save(organizerSettingsPath);
    Check(LibraryRecovery.ReadValidated(organizerSettingsPath).OrganizerImportedFilter?.Rules.Length==2,"Imported exclusion filter persists through library reload");
    File.WriteAllText(legacyOrganizerPath,"<!DOCTYPE Profile [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><Profile Name='unsafe'><FileTemplate>&x;</FileTemplate></Profile>");
    bool legacyOrganizerXmlBlocked=false;
    try{LegacyOrganizerImport.Import(legacyOrganizerPath);}catch(System.Xml.XmlException){legacyOrganizerXmlBlocked=true;}
    Check(legacyOrganizerXmlBlocked,"Original Organizer importer rejects external XML entities");
    var organizerNamedProfiles=OrganizerProfile.Upsert(Array.Empty<OrganizerProfile>(),new OrganizerProfile("Marvel","{Publisher}/{Series}/{Number:000}",true,null));
    organizerNamedProfiles=OrganizerProfile.Upsert(organizerNamedProfiles,new OrganizerProfile("DC","{Series}/{Number}",false,organizerOnlyFilter));
    organizerNamedProfiles=OrganizerProfile.Upsert(organizerNamedProfiles,new OrganizerProfile("marvel","{Series}/{Title}",false,null));
    Check(organizerNamedProfiles.Count==2&&organizerNamedProfiles[0].Template=="{Series}/{Title}","Organizer profiles are case-insensitive and reusable");
    var organizerProfileLibrary=new LocalLibrary{OrganizerProfiles=organizerNamedProfiles};
    organizerProfileLibrary.Save(organizerSettingsPath);
    Check(LibraryRecovery.ReadValidated(organizerSettingsPath).OrganizerProfiles[1].Filter?.Rules.Length==2,"Organizer named profiles persist with imported filters");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Alphabetical"><FolderTemplate>{&lt;first(Series)&gt;}\{&lt;month&gt;}</FolderTemplate><FileTemplate>{&lt;series&gt;}{ #&lt;number3&gt;}</FileTemplate></Profile>
        """);
    var organizerLetterProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var organizerLetterBook=new LibraryBook{Path=first,Series="The Avengers",Number="4"};
    organizerLetterBook.ApplyFields(new Dictionary<string,string?>{["Month"]="3"},true);
    Check(organizerLetterProfile.Template!=null&&LibraryOrganizer.BuildRelativePath(organizerLetterBook,organizerLetterProfile.Template)==Path.Combine("A","March","The Avengers #004.cbr"),"Original first-letter and month-name tokens");
    Check(LibraryOrganizer.BuildRelativePath(organizerLetterBook,"{FirstLetter(Series)}/{MonthName}/{Number}")==Path.Combine("A","March","4.cbr"),"Native Organizer alphabetic folders and month names");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Formatting"><FolderTemplate>{&lt;publisher&gt;}\{&lt;month&gt;}</FolderTemplate><FileTemplate>{&lt;series&gt;}</FileTemplate><EmptyFolder>Independent</EmptyFolder><ReplaceMultipleSpaces>true</ReplaceMultipleSpaces><IllegalCharacters><Item Name=":" Value=" - "/><Item Name="/" Value="../"/></IllegalCharacters><Months><Item Name="3" Value="Mars"/></Months></Profile>
        """);
    var organizerFormattingProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var organizerFormattingBook=new LibraryBook{Path=first,Series="Batman:   Returns",Publisher=""};
    organizerFormattingBook.ApplyFields(new Dictionary<string,string?>{["Month"]="3"},true);
    Check(organizerFormattingProfile.Template!=null&&organizerFormattingProfile.Formatting!=null&&LibraryOrganizer.BuildRelativePath(organizerFormattingBook,organizerFormattingProfile.Template,organizerFormattingProfile.Formatting)==Path.Combine("Independent","Mars","Batman - Returns.cbr"),"Organizer imports replacement, empty-folder, spacing and month formatting");
    organizerFormattingBook.Series="../Escape";
    Check(!LibraryOrganizer.BuildRelativePath(organizerFormattingBook,organizerFormattingProfile.Template!,organizerFormattingProfile.Formatting).Split(Path.DirectorySeparatorChar).Any(p=>p==".."),"Imported replacements cannot introduce path traversal");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Run bounds"><FolderTemplate>{&lt;series&gt;}\{&lt;startyear&gt;}-{&lt;EndYear&gt;}</FolderTemplate><FileTemplate>{&lt;firstissuenumber3&gt;}-{&lt;lastissuenumber3&gt;}{ #&lt;number3&gt;}</FileTemplate></Profile>
        """);
    var organizerBoundsProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var boundFirst=new LibraryBook{Path=first,Series="Bounds",Publisher="DC",Volume="1",Year="2018",Number="1"};
    var boundLast=new LibraryBook{Path=second,Series="Bounds",Publisher="DC",Volume="1",Year="2022",Number="12"};
    var boundDifferent=new LibraryBook{Path=second,Series="Bounds",Publisher="DC",Volume="2",Year="2026",Number="99"};
    var boundRoot=Path.Combine(directory,"bounds-organizer");
    var boundsPlan=LibraryOrganizer.Plan(new[]{boundFirst},boundRoot,organizerBoundsProfile.Template!,wholeLibrary:new[]{boundFirst,boundLast,boundDifferent}).Single();
    Check(organizerBoundsProfile.Error==null&&boundsPlan.Destination==Path.Combine(boundRoot,"Bounds","2018-2022","001-012 #001.cbr"),"Original Organizer series bounds use whole library, grouped by publisher series and volume");
    string organizerReportPath=Path.Combine(directory,"organizer-preview.csv");
    LibraryOrganizer.ExportPlanCsv(organizerReportPath,new[]{boundsPlan,new OrganizePlan("=formula","", "Excluded")});
    string organizerReport=File.ReadAllText(organizerReportPath);
    Check(organizerReport.Contains("Source,Destination,Status,Source bytes")&&organizerReport.Contains("\"'=formula\"")&&organizerReport.Contains("Excluded"),"Organizer preview export includes skipped entries and protects spreadsheet formulas");
    bool organizerReportCollision=false;
    try{LibraryOrganizer.ExportPlanCsv(organizerReportPath,new[]{boundsPlan});}catch(IOException){organizerReportCollision=true;}
    Check(organizerReportCollision&&File.ReadAllText(organizerReportPath)==organizerReport,"Organizer report never overwrites existing files");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Counter"><FolderTemplate>{&lt;series&gt;}</FolderTemplate><FileTemplate>{&lt;counter(10)(2)(3)&gt;}{ - &lt;series&gt;}</FileTemplate></Profile>
        """);
    var counterProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var counterPlans=LibraryOrganizer.Plan(new[]{boundFirst,boundDifferent,boundLast},boundRoot,counterProfile.Template!,includedIds:new HashSet<Guid>{boundFirst.Id,boundLast.Id});
    Check(counterProfile.Error==null&&Path.GetFileName(counterPlans[0].Destination)=="010 - Bounds.cbr"&&counterPlans[1].Error!=null&&Path.GetFileName(counterPlans[2].Destination)=="012 - Bounds.cbz","Organizer counter numbering is deterministic and skips excluded records");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Status"><FileTemplate>{&lt;series&gt;}{ - &lt;read(Finished)(=)(100)&gt;}{ - &lt;manga(Manga)&gt;}{ - &lt;BlackAndWhite(Color)(!)&gt;}</FileTemplate></Profile>
        """);
    var statusProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var statusBook=new LibraryBook{Path=first,Series="Status",Read=true};
    statusBook.ApplyFields(new Dictionary<string,string?>{["Manga"]="YesAndRightToLeft",["BlackAndWhite"]="No"},true);
    Check(statusProfile.Error==null&&LibraryOrganizer.BuildRelativePath(statusBook,statusProfile.Template!)=="Status - Finished - Manga - Color.cbr","Imported read and yes/no naming conditions");
    statusBook.Read=false;statusBook.LastPage=4;statusBook.ApplyFields(new Dictionary<string,string?>{["PageCount"]="10",["Manga"]="Unknown",["BlackAndWhite"]="Unknown"},true);
    Check(LibraryOrganizer.BuildRelativePath(statusBook,statusProfile.Template!)=="Status.cbr"&&LibraryOrganizer.BuildRelativePath(statusBook,"{Series}{ReadStatus(gt,40,In progress)| - |}")=="Status - In progress.cbr","Native read status and missing enum handling");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Multiple values"><FileTemplate>{&lt;series&gt;}{ - &lt;writer( + )(series)&gt;}</FileTemplate></Profile>
        """);
    var multiOrganizerProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    boundFirst.ApplyFields(new Dictionary<string,string?>{["Writer"]="Alice, Bob"},true);
    boundLast.ApplyFields(new Dictionary<string,string?>{["Writer"]="Bob, Carol"},true);
    var multiOrganizerGroups=LibraryOrganizer.ValueGroups(multiOrganizerProfile.Template!,new[]{boundFirst},new[]{boundFirst,boundLast,boundDifferent});
    Check(multiOrganizerProfile.Error==null&&multiOrganizerGroups.Single().Values.SequenceEqual(new[]{"Alice","Bob","Carol"}),"Imported multiple-value series selection uses whole run");
    var multiOrganizerSelections=multiOrganizerGroups.ToDictionary(g=>g.Key,g=>new[]{"Alice","Carol"});
    Check(LibraryOrganizer.BuildRelativePath(boundFirst,multiOrganizerProfile.Template!,valueSelections:multiOrganizerSelections)=="Bounds - Alice + Carol.cbr","Selected multi-value names use configured separator");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="Dates and automatic padding"><FolderTemplate>{&lt;AddedDate(yyyy-MM)&gt;}</FolderTemplate><FileTemplate>{&lt;series&gt;}{ #&lt;number0&gt;}{ - &lt;read(Started)(&gt;)(20)&gt;}{ - &lt;seriesComplete(Complete)&gt;}</FileTemplate></Profile>
        """);
    var autoPadProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var autoPadBook=new LibraryBook{Path=first,Series="Auto",Number="1.5",LastPage=4};
    autoPadBook.ApplyFields(new Dictionary<string,string?>{["AddedTime"]="2026-12-01",["PageCount"]="10",["SeriesComplete"]="Yes"},true);
    var autoPadEnd=new LibraryBook{Path=second,Series="Auto",Number="100"};
    Check(autoPadProfile.Error==null&&LibraryOrganizer.BuildRelativePath(autoPadBook,autoPadProfile.Template!,seriesBounds:new OrganizerSeriesBounds(autoPadBook,autoPadEnd))==Path.Combine("2026-12","Auto #001.5 - Started - Complete.cbr"),"Legacy automatic decimal padding, dates, greater read and series-complete status");
    File.WriteAllText(legacyOrganizerPath,"""
        <Profile Name="In place required title"><UseFolder>false</UseFolder><FileTemplate>{&lt;series&gt;}{ - &lt;title&gt;}</FileTemplate><FailEmptyValues>true</FailEmptyValues><FailedFields><Item>ShadowTitle</Item></FailedFields></Profile>
        """);
    var inplaceProfile=LegacyOrganizerImport.Import(legacyOrganizerPath).Single();
    var inplaceBook=new LibraryBook{Path=first,Series="In place"};
    var missingRequired=LibraryOrganizer.Plan(new[]{inplaceBook},"",inplaceProfile.Template!,formatting:inplaceProfile.Formatting,inPlace:true).Single();
    Check(inplaceProfile.Error==null&&inplaceProfile.InPlace&&missingRequired.Error=="Required metadata is missing: Title","Original in-place profile imports and required empty field skips only this comic");
    inplaceBook.Title="Named";
    var inPlacePlan=LibraryOrganizer.Plan(new[]{inplaceBook},"",inplaceProfile.Template!,formatting:inplaceProfile.Formatting,inPlace:true).Single();
    Check(inPlacePlan.Error==null&&inPlacePlan.Destination==Path.Combine(directory,"In place - Named.cbr"),"In-place rename preview retains original folder and never overwrites");
    var unsafeName = new LibraryBook {Path=first,Series="../escape",Publisher="../outside",Number="1"};
    var sanitized=LibraryOrganizer.Plan(new[] {unsafeName},organizedRoot).Single();
    Check(Path.GetFullPath(sanitized.Destination).StartsWith(organizedRoot+"/"),"Organizer sanitizes metadata path separators");

    var complex = new SavedComicList { Smart=true,MaxResults=1,Rules=new() {
        new ComicRule { Field="Publisher",Operator="Equals",Value="DC" },
        new ComicRule { Children=new() {
            new ComicRule { Field="Number",Operator="Between",Value="1",Value2="2" },
            new ComicRule { Field="Title",Operator="Contains",Value="Special" } },MatchAny=true } } };
    foreach(var rule in complex.Rules)rule.Validate();
    Check(complex.Resolve(imported.Books).Single().Id==b1,"Nested AND/OR rules and deterministic result limits");
    Check(new ComicRule{Field="Series",Operator="Regex",Value="^batman$"}.Matches(imported.Books[0]),"Regex smart rule");
    Check(new ComicRule{Field="Publisher",Operator="List contains",Value="DC"}.Matches(imported.Books[0]),"List membership smart rule");
    bool invalidRange=false;
    try{new ComicRule{Field="Year",Operator="Between",Value="2020",Value2="2010"}.Validate();}catch(ArgumentException){invalidRange=true;}
    Check(invalidRange,"Reject reversed numeric range");
    editable.Books[0].Bookmarks.Add(2);editable.Books[0].RightToLeft=true;
    editable.Save(libraryFile);editable=LocalLibrary.Load(libraryFile);editable.Merge(new[]{LocalLibrary.Inspect(first)});
    Check(editable.Books[0].Bookmarks.SequenceEqual(new[]{2})&&editable.Books[0].RightToLeft,"Reader preferences survive reload and rescan");
    string converted=Path.Combine(directory,"converted.cbz");
    byte[] tarOriginal=File.ReadAllBytes(tarPath);
    ArchiveConverter.ConvertToCbz(tarPath,converted);
    Check(ArchiveDetector.DetectFile(converted)==ArchiveFormat.Zip && ComicArchive.ListPages(converted).Count==1 &&
        Encoding.UTF8.GetString(ComicArchive.ReadPage(converted,ComicArchive.ListPages(converted)[0]))=="sample page" &&
        File.ReadAllBytes(tarPath).SequenceEqual(tarOriginal),"TAR to CBZ conversion preserves source and page bytes");
    string convertedMeta=Path.Combine(directory,"metadata-converted.cbz");
    ArchiveConverter.ConvertToCbz(first,convertedMeta);
    Check(ComicArchive.ReadMetadata(convertedMeta)?.Get("Writer")==ComicArchive.ReadMetadata(first)?.Get("Writer"),"Conversion preserves embedded metadata");
    string convertedWithLocal=Path.Combine(directory,"metadata-local-converted.cbz");
    byte[] conversionOriginal=File.ReadAllBytes(first);
    ArchiveConverter.ConvertToCbz(first,convertedWithLocal,metadata:new Dictionary<string,string?>{["Title"]="Converted local title"});
    Check(ComicArchive.ReadMetadata(convertedWithLocal)?.Get("Title")=="Converted local title"&&File.ReadAllBytes(first).SequenceEqual(conversionOriginal),"Conversion embeds selected local metadata only in new verified copy");
    bool collisionBlocked=false;
    try{ArchiveConverter.ConvertToCbz(first,convertedMeta);}catch(IOException){collisionBlocked=true;}
    Check(collisionBlocked,"Conversion refuses overwrite");
    string unsafeZip=Path.Combine(directory,"unsafe.zip");
    using(var archive=ZipFile.Open(unsafeZip,ZipArchiveMode.Create))
    using(var writer=new StreamWriter(archive.CreateEntry("../escape.jpg").Open()))writer.Write("unsafe");
    string blockedOutput=Path.Combine(directory,"blocked.cbz");bool unsafeBlocked=false;
    try{ArchiveConverter.ConvertToCbz(unsafeZip,blockedOutput);}catch(InvalidDataException){unsafeBlocked=true;}
    Check(unsafeBlocked&&!File.Exists(blockedOutput),"Conversion rejects traversal and cleans incomplete output");

    // A valid two-page PDF fixture, with explicit xref offsets.
    string pdf=Path.Combine(directory,"fixture.pdf");
    var pdfText=new StringBuilder("%PDF-1.4\n");
    var offsets=new List<int>{0};
    string pageContent="0 0 1 rg 20 20 100 100 re f\n";
    string[] objects={
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Count 2 /Kids [3 0 R 4 0 R] >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Resources << >> /Contents 5 0 R >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources << >> /Contents 5 0 R >>",
        $"<< /Length {pageContent.Length} >>\nstream\n{pageContent}endstream"
    };
    for(int i=0;i<objects.Length;i++){
        offsets.Add(pdfText.Length);pdfText.Append($"{i+1} 0 obj\n{objects[i]}\nendobj\n");
    }
    int xref=pdfText.Length;
    pdfText.Append($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
    foreach(int offset in offsets.Skip(1))pdfText.Append(offset.ToString("D10")+" 00000 n \n");
    pdfText.Append($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    File.WriteAllText(pdf,pdfText.ToString(),Encoding.ASCII);
    var pdfPages=ComicArchive.ListPages(pdf);
    Check(pdfPages.Count==2 && ComicArchive.ReadMetadata(pdf)?.Get("PageCount")=="2","Real PDF page enumeration and metadata");
    Check(ComicArchive.ReadPage(pdf,pdfPages[1]).AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}),"Real PDF page rendered to PNG");
    Check(LocalLibrary.Inspect(pdf).ScanError==null,"PDF library inspection");
    string pdfConversion=Path.Combine(directory,"pdf-converted.cbz");
    var pdfOriginal=File.ReadAllBytes(pdf);
    ArchiveConverter.ConvertToCbz(pdf,pdfConversion,metadata:new Dictionary<string,string?>{["Series"]="PDF copy"});
    Check(ComicArchive.ListPages(pdfConversion).Count==2&&ComicArchive.ReadMetadata(pdfConversion)?.Get("Series")=="PDF copy"&&File.ReadAllBytes(pdf).SequenceEqual(pdfOriginal),"PDF conversion produces verified CBZ with metadata and retains source");

    var sevenFolder=Path.Combine(directory,"7z-fixture");
    Directory.CreateDirectory(sevenFolder);
    File.WriteAllText(Path.Combine(sevenFolder,"page1.jpg"),"seven zip test");
    File.WriteAllText(Path.Combine(sevenFolder,"ComicInfo.xml"),"<ComicInfo><Series>Seven Zip</Series></ComicInfo>");
    string seven=Path.Combine(directory,"fixture.cb7");
    var sevenStart=new System.Diagnostics.ProcessStartInfo("7z"){UseShellExecute=false,WorkingDirectory=sevenFolder};
    foreach(string arg in new[]{"a","-t7z",seven,"page1.jpg","ComicInfo.xml"})sevenStart.ArgumentList.Add(arg);
    using(var process=System.Diagnostics.Process.Start(sevenStart)!){
        if(!process.WaitForExit(30000)){process.Kill(true);throw new Exception("7z fixture creation timed out");}
        Check(process.ExitCode==0,"Generate real 7-Zip fixture");
    }
    var sevenPages=ComicArchive.ListPages(seven);
    Check(sevenPages.Count==1 && Encoding.UTF8.GetString(ComicArchive.ReadPage(seven,sevenPages[0]))=="seven zip test","Read real 7-Zip page");
    Check(ComicArchive.ReadMetadata(seven)?.Get("Series")=="Seven Zip","Read real 7-Zip metadata");
    string sevenCbz=Path.Combine(directory,"seven-converted.cbz");
    ArchiveConverter.ConvertToCbz(seven,sevenCbz);
    Check(ComicArchive.ReadMetadata(sevenCbz)?.Get("Series")=="Seven Zip","Convert actual 7-Zip to CBZ");
    byte[] originalSeven=File.ReadAllBytes(seven);
    string? sevenBackup=MetadataSync.Write(seven,new Dictionary<string,string?>{{"Publisher","Fixture publisher"}});
    Check(sevenBackup!=null&&File.ReadAllBytes(sevenBackup).SequenceEqual(originalSeven),"7z edit retains byte-exact backup");
    Check(ArchiveDetector.DetectFile(seven)==ArchiveFormat.SevenZip&&ComicArchive.ReadMetadata(seven)?.Get("Publisher")=="Fixture publisher"&&ComicArchive.ReadMetadata(seven)?.Get("Series")=="Seven Zip","7z edit preserves archive type and prior metadata");
    Check(Encoding.UTF8.GetString(ComicArchive.ReadPage(seven,ComicArchive.ListPages(seven).Single()))=="seven zip test","7z edit preserves page bytes");
    _=MetadataSync.WritePages(seven,new[]{new PageMetadata(0,"FrontCover","7z cover",false)});
    Check(ComicArchive.ReadMetadata(seven)!.GetPages().Single().Bookmark=="7z cover","7z page metadata update");
    byte[] editedSeven=File.ReadAllBytes(seven);bool cancelledSeven=false;
    using(var cancelled=new CancellationTokenSource()){
        cancelled.Cancel();
        try{MetadataSync.Write(seven,new Dictionary<string,string?>{{"Title","Cancelled"}},cancelled.Token);}catch(OperationCanceledException){cancelledSeven=true;}
    }
    Check(cancelledSeven&&File.ReadAllBytes(seven).SequenceEqual(editedSeven),"Cancelled 7z update retains original");
    Check(!Directory.EnumerateDirectories(directory,".comicrack-*").Any(),"7z update removes staging folders");


    var stackBooks=new[]{
        new LibraryBook{Series="Batman",Publisher="DC",Volume="1",Number="10"},
        new LibraryBook{Series="batman",Publisher="dc",Volume="1",Number="2"},
        new LibraryBook{Series="Batman",Publisher="DC",Volume="2",Number="1"},
        new LibraryBook{Series="Batman",Publisher="Other",Volume="1",Number="1"}
    };
    var stacks=BrowserGroups.Create(stackBooks,true);
    Check(stacks.Count==3 && stacks[0].Books.Count==2 && stacks[0].Cover.Number=="2","Stack by series, volume and publisher; use earliest issue");
    Check(BrowserGroups.Create(stackBooks,false).Count==4,"Individual cover browser preserves all issues");

    var managed=new LibraryBook{Series="Batman",Publisher="DC Comics",Number="1"};
    managed.ApplyFields(new Dictionary<string,string?> {["Tags"]="Action, Classic",["Writer"]="  Writer  "},local:true);
    var skipped=new LibraryBook{Series="Spider-Man",Publisher="Marvel"};
    var preset=new DataRuleSet{Name="Normalize DC",Conditions=new(){new ComicRule{Field="Publisher",Operator="Contains",Value="DC"}},Actions=new(){
        new MetadataAction{Field="Publisher",Operation="Replace text",Value=" Comics",Replacement=""},
        new MetadataAction{Field="Tags",Operation="Append",Value="classic, Superhero"},
        new MetadataAction{Field="Writer",Operation="Trim"},
        new MetadataAction{Field="SeriesGroup",Operation="Copy field",Value="Publisher"},
        new MetadataAction{Field="Title",Operation="Set if empty",Value="Untitled"}
    }};
    var plansData=DataManager.Preview(new[]{managed,skipped},preset);
    Check(plansData.Count==1&&plansData[0].Changes.Count==5&&managed.Publisher=="DC Comics","Data Manager preview matches conditions without mutation");
    DataManager.ApplyLocal(managed,plansData[0]);
    Check(managed.Publisher=="DC"&&managed.Field("SeriesGroup")=="DC"&&managed.Field("Tags")=="Action, Classic, Superhero"&&managed.Field("Writer")=="Writer","Ordered data actions and duplicate-free append");
    var dataLibrary=new LocalLibrary{Books=new(){managed,skipped},DataRules=new(){preset},LastDataEdits=plansData.ToList()};
    dataLibrary.Save(libraryFile);dataLibrary=LocalLibrary.Load(libraryFile);
    Check(dataLibrary.DataRules.Single().Name=="Normalize DC"&&dataLibrary.LastDataEdits.Count==1,"Persist presets and undo journal");
    managed=dataLibrary.Books[0];
    DataManager.UndoLocal(managed,dataLibrary.LastDataEdits[0]);
    Check(managed.Publisher=="DC Comics"&&managed.Field("Writer")=="  Writer  "&&managed.LocalOverrides.ContainsKey("Writer")&&!managed.LocalOverrides.ContainsKey("Publisher"),"Undo restores prior values and override state");
    var stale=DataManager.Preview(new[]{managed},preset).Single();
    managed.ApplyFields(new Dictionary<string,string?>{["Publisher"]="DC New"},true);
    bool staleBlocked=false;
    try{DataManager.ApplyLocal(managed,stale);}catch(InvalidOperationException){staleBlocked=true;}
    Check(staleBlocked&&managed.Publisher=="DC New","Stale preview cannot overwrite later edits");
    var invalidSet=new DataRuleSet{Name="Bad transform",Actions=new(){new MetadataAction{Field="Year",Operation="Copy field",Value="Series"}}};
    Check(DataManager.Preview(new[]{managed},invalidSet).Single().Error!=null,"Invalid transformed values reported without edits");

    var originalLinkBook=new LibraryBook{Path=first,Series="Batman",Number="1",Year="2020"};
    originalLinkBook.LastPage=3;originalLinkBook.Bookmarks.Add(2);
    var linkLibrary=new LocalLibrary{Books=new(){originalLinkBook},Lists=new(){new SavedComicList{Name="Run",BookIds=new(){originalLinkBook.Id}}}};
    string newRoot=Path.Combine(directory,"custom-organized");
    var linkPlan=LibraryOrganizer.Plan(linkLibrary.Books,newRoot,"{Year}/{Series}/{Series} - {Number}").Single();
    Check(linkPlan.Destination==Path.Combine(newRoot,"2020","Batman","Batman - 1.cbr"),"Custom organizer naming template");
    var linkResult=(await LibraryOrganizer.CopyAsync(new[]{linkPlan})).Single();
    var organizerUndoEntry=LibraryOrganizer.Relink(linkLibrary,linkResult);
    linkLibrary.LastOrganizerRelinks.Add(organizerUndoEntry);
    Check(originalLinkBook.Path==linkPlan.Destination&&File.Exists(first)&&originalLinkBook.LastPage==3&&linkLibrary.Lists[0].Resolve(linkLibrary.Books).Single().Id==originalLinkBook.Id,"Verified relink retains original and library identity");
    bool badTemplate=false;
    try{LibraryOrganizer.BuildRelativePath(originalLinkBook,"../{Series}");}catch(ArgumentException){badTemplate=true;}
    Check(badTemplate,"Reject organizer template traversal");
    string tampered=Path.Combine(directory,"tampered.cbz");File.WriteAllText(tampered,"different");
    bool badRelink=false;
    try{LibraryOrganizer.Relink(linkLibrary,new OrganizeResult(new OrganizePlan(originalLinkBook.Path,tampered,null),true,null));}catch(IOException){badRelink=true;}
    Check(badRelink&&originalLinkBook.Path==linkPlan.Destination,"Refuse relink to mismatching archive");
    if(!OperatingSystem.IsWindows()){
        string symlinkRoot=Path.Combine(directory,"linked-destination");
        Directory.CreateSymbolicLink(symlinkRoot,newRoot);
        Check(LibraryOrganizer.Plan(linkLibrary.Books,symlinkRoot,"{Series}/{Number}").Single().Error!=null,"Reject symlinked destination folders");
    }
    string organizerUndoPath=Path.Combine(directory,"organizer-undo.json");
    linkLibrary.Save(organizerUndoPath);
    var organizerUndoLibrary=LibraryRecovery.ReadValidated(organizerUndoPath);
    bool organizerSaveFailed=false;
    try{LibraryOrganizer.UndoRelinks(organizerUndoLibrary,()=>throw new IOException("simulated save failure"));}catch(IOException){organizerSaveFailed=true;}
    Check(organizerSaveFailed&&organizerUndoLibrary.Books.Single().Path==linkPlan.Destination&&organizerUndoLibrary.LastOrganizerRelinks.Count==1,"Undo relink rolls back on persistence failure");
    File.AppendAllText(linkPlan.Destination,"changed");
    bool organizerUndoRefused=false;
    try{LibraryOrganizer.UndoRelinks(organizerUndoLibrary,()=>{});}catch(IOException){organizerUndoRefused=true;}
    Check(organizerUndoRefused&&organizerUndoLibrary.Books.Single().Path==linkPlan.Destination,"Undo refuses modified copies");
    File.Copy(first,linkPlan.Destination,true);
    Check(LibraryOrganizer.UndoRelinks(organizerUndoLibrary,()=>organizerUndoLibrary.Save(organizerUndoPath))==1&&
        organizerUndoLibrary.Books.Single().Path==first&&organizerUndoLibrary.Books.Single().LastPage==3&&
        organizerUndoLibrary.LastOrganizerRelinks.Count==0&&File.Exists(first)&&File.Exists(linkPlan.Destination),"Undo restores original link, preserves reading state and both files");
    string relocationSource=Path.Combine(directory,"relocation-fixture.cbr");
    File.Copy(first,relocationSource);
    var relocationBook=new LibraryBook{Path=relocationSource,Series="Relocation",Number="1",LastPage=2};
    var relocationLibrary=new LocalLibrary{Books=new(){relocationBook}};
    var relocationPlan=LibraryOrganizer.Plan(relocationLibrary.Books,Path.Combine(directory,"relocation-target")).Single();
    var relocationCopy=(await LibraryOrganizer.CopyAsync(new[]{relocationPlan})).Single();
    var relocationEntry=LibraryOrganizer.Relink(relocationLibrary,relocationCopy);
    relocationLibrary.LastOrganizerRelinks.Add(relocationEntry);
    string relocationJournalPath=Path.Combine(directory,"relocation-journal.json");
    relocationLibrary.Save(relocationJournalPath);
    string relocationRecovery=LibraryOrganizer.RecoveryPath(relocationEntry);
    Check(LibraryOrganizer.ParkOriginals(relocationLibrary)==1&&!File.Exists(relocationSource)&&File.Exists(relocationRecovery)&&File.Exists(relocationPlan.Destination)&&!LocalLibrary.IsComicPath(relocationRecovery),"Recoverable relocation removes original from normal scanning without deleting bytes");
    var relocationReloaded=LibraryRecovery.ReadValidated(relocationJournalPath);
    Check(LibraryOrganizer.HasParkedOriginals(relocationReloaded)&&LibraryOrganizer.ParkOriginals(relocationReloaded)==0,"Recoverable relocation journal survives reload and retry");
    File.WriteAllText(relocationSource,"occupied");
    bool relocationBlocked=false;
    try{LibraryOrganizer.UndoRelinks(relocationReloaded,()=>{});}catch(IOException){relocationBlocked=true;}
    Check(relocationBlocked&&File.ReadAllText(relocationSource)=="occupied"&&File.Exists(relocationRecovery),"Undo refuses occupied original path");
    File.Delete(relocationSource); // remove only the disposable test fixture
    Check(LibraryOrganizer.UndoRelinks(relocationReloaded,()=>relocationReloaded.Save(relocationJournalPath))==1&&
        File.Exists(relocationSource)&&!File.Exists(relocationRecovery)&&File.Exists(relocationPlan.Destination)&&
        relocationReloaded.Books.Single().Path==relocationSource&&relocationReloaded.Books.Single().LastPage==2,"Undo restores original filename and library identity");
    string finalizeSource=Path.Combine(directory,"finalize-fixture.cbr");File.Copy(first,finalizeSource);
    var finalizeBook=new LibraryBook{Path=finalizeSource,Series="Finalize",Number="1"};
    var finalizeLibrary=new LocalLibrary{Books=new(){finalizeBook}};
    var finalizePlan=LibraryOrganizer.Plan(finalizeLibrary.Books,Path.Combine(directory,"finalize-target")).Single();
    var finalizeCopy=(await LibraryOrganizer.CopyAsync(new[]{finalizePlan})).Single();
    var finalizeEntry=LibraryOrganizer.Relink(finalizeLibrary,finalizeCopy);
    finalizeLibrary.LastOrganizerRelinks.Add(finalizeEntry);
    string finalizeJournal=Path.Combine(directory,"finalize-journal.json");finalizeLibrary.Save(finalizeJournal);
    LibraryOrganizer.ParkOriginals(finalizeLibrary);
    string finalizeBackup=LibraryOrganizer.RecoveryPath(finalizeEntry);
    bool finalizeSaveFailed=false;
    try{LibraryOrganizer.FinalizeMoves(finalizeLibrary,()=>throw new IOException("save failed"));}catch(IOException){finalizeSaveFailed=true;}
    Check(finalizeSaveFailed&&File.Exists(finalizeBackup)&&finalizeLibrary.LastOrganizerRelinks.Single().FinalizationHash==null,"Move finalization requires durable verified journal before removing backup");
    Check(LibraryOrganizer.FinalizeMoves(finalizeLibrary,()=>finalizeLibrary.Save(finalizeJournal))==1&&!File.Exists(finalizeBackup)&&File.Exists(finalizePlan.Destination),"Finalization removes only verified recovery file");
    var finalizedReload=LibraryRecovery.ReadValidated(finalizeJournal);
    Check(LibraryOrganizer.FinalizeMoves(finalizedReload,()=>finalizedReload.Save(finalizeJournal))==0,"Finalization is restartable");
    File.AppendAllText(finalizePlan.Destination,"changed");
    bool finalizeUndoBlocked=false;
    try{LibraryOrganizer.UndoRelinks(finalizedReload,()=>{});}catch(IOException){finalizeUndoBlocked=true;}
    Check(finalizeUndoBlocked&&!File.Exists(finalizeSource),"Finalized undo refuses changed destination");
    File.Copy(first,finalizePlan.Destination,true);
    Check(LibraryOrganizer.UndoRelinks(finalizedReload,()=>finalizedReload.Save(finalizeJournal))==1&&File.Exists(finalizeSource)&&File.Exists(finalizePlan.Destination)&&finalizedReload.Books.Single().Path==finalizeSource,"Finalized undo reconstructs original from verified destination");
    string syncPath=Path.Combine(directory,"sync.cbz");File.Copy(first,syncPath);
    var syncBook=LocalLibrary.Inspect(syncPath);
    syncBook.ApplyFields(new Dictionary<string,string?>{["Publisher"]="Sync publisher",["Year"]="2025"},true);
    var originalOverrides=new Dictionary<string,string?>(syncBook.LocalOverrides);
    var syncPatch=MetadataSync.Prepare(syncBook);
    string? syncBackup=MetadataSync.Write(syncPath,syncPatch);
    syncBook.ApplyFields(new Dictionary<string,string?>{["Year"]="2026"},true);
    MetadataSync.Complete(syncBook,originalOverrides,syncPatch);
    Check(syncBackup!=null&&File.Exists(syncBackup)&&ComicArchive.ReadMetadata(syncPath)?.Get("Publisher")=="Sync publisher","Metadata synchronization writes embedded fields and preserves backup");
    Check(!syncBook.LocalOverrides.ContainsKey("Publisher")&&syncBook.LocalOverrides["Year"]=="2026"&&syncBook.Year=="2026","Synchronization preserves newer local overrides");
    var missingSync=new LibraryBook{Path=Path.Combine(directory,"missing-sync.cbz")};
    missingSync.ApplyFields(new Dictionary<string,string?>{["Title"]="Pending"},true);
    bool missingWriteFailed=false;
    try{MetadataSync.Write(missingSync.Path,MetadataSync.Prepare(missingSync));}catch(IOException){missingWriteFailed=true;}
    Check(missingWriteFailed&&missingSync.LocalOverrides["Title"]=="Pending","Failed synchronization retains pending overrides");

    string backupFolder=Path.Combine(directory,"library-recovery");
    var recoveryBook=new LibraryBook{Path=first,Series="Recovery",Number="1"};
    var recoveryLibrary=new LocalLibrary{Books=new(){recoveryBook},Lists=new(){new SavedComicList{Name="Recovery list",BookIds=new(){recoveryBook.Id}}}};
    string snapshot=LibraryRecovery.CreateBackup(recoveryLibrary,backupFolder);
    string corruptLive=Path.Combine(directory,"corrupt-library.json");
    File.WriteAllText(corruptLive,"corrupt data");
    var recovered=LibraryRecovery.Restore(snapshot,corruptLive,backupFolder);
    Check(recovered.Books.Single().Id==recoveryBook.Id&&recovered.Lists.Single().Resolve(recovered.Books).Single().Id==recoveryBook.Id,"Restore snapshot with stable IDs and reading lists");
    Check(Directory.GetFiles(backupFolder,"before-restore-*.json").Any(p=>File.ReadAllText(p)=="corrupt data"),"Recovery preserves raw corrupted database");
    string invalidSnapshot=Path.Combine(directory,"invalid-snapshot.json");File.WriteAllText(invalidSnapshot,"{\"Books\":null}");
    bool restoreBlocked=false;var liveBytes=File.ReadAllBytes(corruptLive);
    try{LibraryRecovery.Restore(invalidSnapshot,corruptLive,backupFolder);}catch(InvalidDataException){restoreBlocked=true;}
    Check(restoreBlocked&&File.ReadAllBytes(corruptLive).SequenceEqual(liveBytes),"Invalid snapshot cannot replace live database");
    string legacyScript=Path.Combine(directory,"legacy.py");
    File.WriteAllText(legacyScript,"#@Name Test\n#@Hook Books\ndef update(books):\n    pass\n#@Hook Startup\ndef init():\n    pass\n");
    var discovered=PluginCatalog.Discover(legacyScript);
    Check(discovered.Count==2&&discovered[0].Supported&&discovered[1].Supported&&discovered[1].IsEvent,"Discover supported legacy Books annotation without execution");
    var scriptInput=ScriptPlans.Snapshot(discovered[0],new[]{recoveryBook});
    var modified=scriptInput.Books.Select(b=>b with{Fields=new Dictionary<string,string?>(b.Fields){["Publisher"]="Script publisher"}}).ToArray();
    var scriptPlans=ScriptPlans.Preview(scriptInput,modified,new[]{recoveryBook});
    Check(scriptPlans.Count==1&&recoveryBook.Publisher=="","Script plan preview does not mutate library");
    DataManager.ApplyLocal(recoveryBook,scriptPlans[0]);
    Check(recoveryBook.Publisher=="Script publisher","Validated script plan can apply locally");
    bool scriptPathBlocked=false;
    try{ScriptPlans.Preview(scriptInput,modified.Select(b=>b with{Path="different"}),new[]{recoveryBook});}catch(InvalidDataException){scriptPathBlocked=true;}
    Check(scriptPathBlocked,"Script preview rejects identity/path changes");

    string incrementalRoot=Path.Combine(directory,"incremental");
    Directory.CreateDirectory(incrementalRoot);
    string incrementalFile=Path.Combine(incrementalRoot,"Batman 1.cbz");
    File.Copy(first,incrementalFile);
    var initialScan=await IncrementalScan.RunAsync(new[]{incrementalRoot},Array.Empty<LibraryBook>());
    Check(initialScan.Progress.Inspected==1&&initialScan.Changed.Count==1,"Initial incremental scan inspects new files");
    var incrementalLibrary=new LocalLibrary();
    incrementalLibrary.Merge(initialScan.Changed);
    var repeatScan=await IncrementalScan.RunAsync(new[]{incrementalRoot,incrementalRoot},incrementalLibrary.Books);
    Check(repeatScan.Progress.Reused==1&&repeatScan.Changed.Count==0,"Skip unchanged files and overlapping scan roots");
    File.SetLastWriteTimeUtc(incrementalFile,DateTime.UtcNow.AddMinutes(-10));
    var changedScan=await IncrementalScan.RunAsync(new[]{incrementalRoot},incrementalLibrary.Books);
    Check(changedScan.Progress.Inspected==1,"Changed fingerprint triggers inspection");
    var fullScan=await IncrementalScan.RunAsync(new[]{incrementalRoot},incrementalLibrary.Books,force:true);
    Check(fullScan.Progress.Inspected==1,"Forced rescan inspects all files");
    incrementalLibrary.ScanRoots.Add(incrementalRoot);
    incrementalLibrary.Save(libraryFile);
    Check(LocalLibrary.Load(libraryFile).ScanRoots.Single()==incrementalRoot,"Persist scan folders");
    var stored=incrementalLibrary.Books.Single();stored.Publisher="Preserve this";
    incrementalLibrary.Merge(new[]{new LibraryBook{Path=incrementalFile,ScanError="first error"}});
    incrementalLibrary.Merge(new[]{new LibraryBook{Path=incrementalFile,ScanError="second error"}});
    Check(incrementalLibrary.Books.Single().Publisher=="Preserve this","Repeated scan failure retains metadata");

    string repairRoot=Path.Combine(directory,"repair");
    Directory.CreateDirectory(repairRoot);
    string repairFile=Path.Combine(repairRoot,"Repair 1.cbz");File.Copy(first,repairFile);
    var lost=new LibraryBook{Path=Path.Combine(directory,"old","Repair 1.cbz"),Series="Repair",Number="1",LastPage=4};
    var repairLibrary=new LocalLibrary{Books=new(){lost},Lists=new(){new SavedComicList{Name="Repair list",BookIds=new(){lost.Id}}}};
    var missing=await LibraryMaintenance.FindMissingAsync(repairLibrary.Books);
    Check(missing.Count==1&&missing[0].Id==lost.Id,"Missing path detection");
    var relocation=(await LibraryMaintenance.PlanRelocationAsync(missing,repairRoot)).Single();
    Check(relocation.Error==null&&relocation.NewPath==repairFile,"Unique replacement filename");
    string other=Path.Combine(repairRoot,"other");Directory.CreateDirectory(other);File.Copy(first,Path.Combine(other,"Repair 1.cbz"));
    Check((await LibraryMaintenance.PlanRelocationAsync(missing,repairRoot)).Single().Error!=null,"Ambiguous candidate is not automatically matched");
    LibraryMaintenance.ApplyRelocation(repairLibrary,relocation);
    Check(lost.Path==repairFile&&lost.LastPage==4&&repairLibrary.Lists[0].BookIds.Single()==lost.Id,"Relocate preserves record identity and reading state");
    Check(LibraryMaintenance.RemoveRecords(repairLibrary,new[]{lost.Id})==1&&repairLibrary.Lists[0].BookIds.Count==0&&File.Exists(repairFile),"Remove library records without deleting comic archives");

    string backupZip=Path.Combine(directory,"original-backup.zip");
    Guid migratedId=Guid.NewGuid();
    using(var zip=ZipFile.Open(backupZip,ZipArchiveMode.Create))
    using(var writer=new StreamWriter(zip.CreateEntry("ComicDb.xml").Open()))
    writer.Write($"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
        <Books><Book Id="{migratedId}" File="D:\Comics\Batman 1.cbr"><Series>Batman</Series><Publisher>Imported publisher</Publisher><Year>2020</Year><Number>1</Number></Book></Books>
        <ComicLists><Item xsi:type="ComicSmartListItem"><Name>Nested year and publisher</Name><Matchers>
          <ComicBookMatcher xsi:type="ComicBookGroupMatcher" MatcherMode="Or">
            <Matchers><ComicBookMatcher xsi:type="ComicBookPublisherMatcher"><MatchValue>Imported publisher</MatchValue></ComicBookMatcher>
            <ComicBookMatcher xsi:type="ComicBookWriterMatcher"><MatchValue>Other writer</MatchValue></ComicBookMatcher></Matchers>
          </ComicBookMatcher>
          <ComicBookMatcher xsi:type="ComicBookYearMatcher" MatchOperator="3"><MatchValue>2019</MatchValue><MatchValue2>2021</MatchValue2></ComicBookMatcher>
        </Matchers></Item></ComicLists></ComicDatabase>
        """);
    var backupImport=ComicRackImport.ImportDatabase(backupZip,@"D:\Comics",directory);
    Check(backupImport.Books.Single().Id==migratedId&&backupImport.Lists.Single().Resolve(backupImport.Books).Count()==1,"Original ZIP backup with nested group and numeric range");
    Check(backupImport.Books.Single().LocalOverrides["Publisher"]=="Imported publisher","Imported explicit metadata retained as local overrides");
    var preservedImport=new LocalLibrary{Books=backupImport.Books};
    var replacement=new LibraryBook{Path=backupImport.Books.Single().Path,Publisher="Archive publisher"};
    preservedImport.Merge(new[]{replacement});
    Check(preservedImport.Books.Single().Publisher=="Imported publisher","Rescan preserves original database metadata");
    Check(new ComicRule{Field="Year",Operator="Numeric equals",Value="02020"}.Matches(backupImport.Books.Single()),"Numeric equality normalizes numeric values");

    string exportedCbl=Path.Combine(directory,"exported-reading.cbl");
    var exportedList=new SavedComicList{Name="Ordered export",BookIds=new(){backupImport.Books.Single().Id}};
    ComicRackImport.ExportReadingList(exportedCbl,exportedList,backupImport.Books);
    var roundtripList=ComicRackImport.ImportReadingList(exportedCbl,backupImport.Books);
    Check(roundtripList.List.Name=="Ordered export"&&roundtripList.List.BookIds.SequenceEqual(exportedList.BookIds)&&roundtripList.Warnings.Count==0,"CBL export and reimport preserve issue IDs");
    bool exportCollision=false;
    try{ComicRackImport.ExportReadingList(exportedCbl,exportedList,backupImport.Books);}catch(IOException){exportCollision=true;}
    Check(exportCollision,"CBL export refuses overwrite");

    string pageArchive=Path.Combine(directory,"page-metadata.cbz");
    using(var archive=ZipFile.Open(pageArchive,ZipArchiveMode.Create)){
        using(var imageWriter=new StreamWriter(archive.CreateEntry("page1.jpg").Open()))imageWriter.Write("original page one");
        using(var imageWriter=new StreamWriter(archive.CreateEntry("page2.jpg").Open()))imageWriter.Write("original page two");
        using(var xmlWriter=new StreamWriter(archive.CreateEntry("ComicInfo.xml").Open()))
            xmlWriter.Write("<ComicInfo><Series>Page test</Series><Unknown>keep</Unknown><Pages><Page Image=\"0\" Type=\"FrontCover\" Custom=\"retain\"/><Page Image=\"1\" Type=\"Story\" Bookmark=\"old\"/></Pages></ComicInfo>");
    }
    byte[] beforePageEdit=File.ReadAllBytes(pageArchive);
    var pageBackup=ZipMetadataWriter.EditPages(pageArchive,new[]{new PageMetadata(1,"Advertisement","Bonus",true)});
    var updatedPages=ComicArchive.ReadMetadata(pageArchive)!.GetPages();
    Check(updatedPages.Count==2&&updatedPages[0].Type=="FrontCover"&&updatedPages[1]==new PageMetadata(1,"Advertisement","Bonus",true),"Edit structured page metadata without disturbing other pages");
    Check(pageBackup!=null&&File.ReadAllBytes(pageBackup).SequenceEqual(beforePageEdit),"Page edit preserves original backup");
    Check(Encoding.UTF8.GetString(ComicArchive.ReadPage(pageArchive,ComicArchive.ListPages(pageArchive)[1]))=="original page two","Page metadata edit preserves image bytes");
    using(var archive=ZipFile.OpenRead(pageArchive))
    using(var reader=new StreamReader(archive.GetEntry("ComicInfo.xml")!.Open())){
        string pageXml=reader.ReadToEnd();Check(pageXml.Contains("Custom=\"retain\"")&&pageXml.Contains("<Unknown>keep</Unknown>"),"Page edit preserves unknown XML");
    }
    bool badPageBlocked=false;var validPageBytes=File.ReadAllBytes(pageArchive);
    try{ZipMetadataWriter.EditPages(pageArchive,new[]{new PageMetadata(-1,"Story","",false)});}catch(ArgumentException){badPageBlocked=true;}
    Check(badPageBlocked&&File.ReadAllBytes(pageArchive).SequenceEqual(validPageBytes),"Invalid page metadata cannot replace archive");

    foreach(bool rar5 in new[]{false,true})
    {
        string rarFile=Path.Combine(directory,rar5?"fixture-rar5.cbr":"fixture-rar4.cbr");
        var contents=new[]{("page1.jpg",Encoding.UTF8.GetBytes("RAR stored page")),("ComicInfo.xml",Encoding.UTF8.GetBytes("<ComicInfo><Series>RAR fixture</Series></ComicInfo>"))};
        if(rar5)RarFixtures.WriteRar5(rarFile,contents);else RarFixtures.WriteRar4(rarFile,contents);
        var rarPages=ComicArchive.ListPages(rarFile);
        Check(rarPages.Count==1&&Encoding.UTF8.GetString(ComicArchive.ReadPage(rarFile,rarPages[0]))=="RAR stored page","Read actual stored "+(rar5?"RAR5":"RAR4")+" page");
        Check(ComicArchive.ReadMetadata(rarFile)?.Get("Series")=="RAR fixture","Read actual RAR metadata");
        string convertedRar=Path.ChangeExtension(rarFile,".cbz");
        ArchiveConverter.ConvertToCbz(rarFile,convertedRar);
        Check(ComicArchive.ReadMetadata(convertedRar)?.Get("Series")=="RAR fixture"&&Encoding.UTF8.GetString(ComicArchive.ReadPage(convertedRar,ComicArchive.ListPages(convertedRar)[0]))=="RAR stored page","Convert RAR to CBZ preserving content");
    }

    string reordered=Path.Combine(directory,"reordered.cbz");
    var originalPageFile=File.ReadAllBytes(pageArchive);
    PageExport.CreateComic(pageArchive,reordered,new[]{1,0});
    var reorderedPages=ComicArchive.ListPages(reordered);
    var reorderedInfo=ComicArchive.ReadMetadata(reordered)!;
    Check(reorderedPages.Count==2&&Encoding.UTF8.GetString(ComicArchive.ReadPage(reordered,reorderedPages[0]))=="original page two","Reordered CBZ contains requested first page");
    Check(reorderedInfo.GetPages()[0].Type=="Advertisement"&&reorderedInfo.GetPages()[0].Bookmark=="Bonus"&&reorderedInfo.Get("PageCount")=="2","Page attributes follow reordered images");
    Check(File.ReadAllBytes(pageArchive).SequenceEqual(originalPageFile),"Page export preserves source bytes");
    string subset=Path.Combine(directory,"subset.cbz");
    PageExport.CreateComic(pageArchive,subset,new[]{0});
    Check(ComicArchive.ListPages(subset).Count==1&&ComicArchive.ReadMetadata(subset)?.Get("PageCount")=="1","Export selected subset and update count");
    string imageExport=Path.Combine(directory,"exported-page.jpg");
    PageExport.ExportImage(pageArchive,ComicArchive.ListPages(pageArchive)[1],imageExport);
    Check(File.ReadAllText(imageExport)=="original page two","Export page bytes");
    bool duplicateOrderBlocked=false;
    try{PageExport.CreateComic(pageArchive,Path.Combine(directory,"duplicate-order.cbz"),new[]{0,0});}catch(ArgumentException){duplicateOrderBlocked=true;}
    Check(duplicateOrderBlocked&&!File.Exists(Path.Combine(directory,"duplicate-order.cbz")),"Reject duplicate source page indexes");
    bool overwriteExportBlocked=false;
    try{PageExport.CreateComic(pageArchive,reordered,new[]{0});}catch(IOException){overwriteExportBlocked=true;}
    Check(overwriteExportBlocked,"Page export refuses existing destination");
    string pdfCbz=Path.Combine(directory,"rendered-pdf.cbz");
    PageExport.CreateComic(pdf,pdfCbz,new[]{1});
    Check(ComicArchive.ListPages(pdfCbz).Count==1&&ComicArchive.ReadPage(pdfCbz,ComicArchive.ListPages(pdfCbz)[0]).AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}),"Export selected PDF page to CBZ");

    var annotationLayout=new Dictionary<int,PageMetadata>{
        [0]=new(0,"FrontCover","",false),[3]=new(3,"Story","Spread",true),[6]=new(6,"BackCover","",false)};
    Check(ReaderLayout.SpreadSize(0,7,true,annotationLayout)==1&&ReaderLayout.SpreadSize(1,7,true,annotationLayout)==2&&ReaderLayout.SpreadSize(3,7,true,annotationLayout)==1,"Cover and annotated spreads stay single");
    Check(ReaderLayout.Previous(4,7,true,annotationLayout)==3&&ReaderLayout.Previous(3,7,true,annotationLayout)==1,"Reverse navigation respects variable spread sizes");
    Check(ReaderLayout.CoverIndex(reorderedInfo,2)==1,"Reordered comic cover selected using preserved metadata");

    Check(ArchiveVerification.Verify(pageArchive).Success,"ZIP integrity checks all stored entries");
    Check(ArchiveVerification.Verify(pdf).Success,"PDF integrity renders all pages");
    string corruptRar=Path.Combine(directory,"corrupt-rar.cbr");
    RarFixtures.WriteRar4(corruptRar,("page.jpg",Encoding.UTF8.GetBytes("unique integrity fixture")));
    Check(ArchiveVerification.Verify(corruptRar).Success,"Valid stored RAR integrity");
    byte[] corruptRarBytes=File.ReadAllBytes(corruptRar);
    int corruptPosition=corruptRarBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes("unique integrity fixture"));
    Check(corruptPosition>=0,"Locate stored corruption fixture");
    corruptRarBytes[corruptPosition]^=0x20;File.WriteAllBytes(corruptRar,corruptRarBytes);
    Check(!ArchiveVerification.Verify(corruptRar).Success,"Detect corrupted stored RAR CRC");
    string? fixtureRoot=Environment.GetEnvironmentVariable("COMICRACK_RAR_FIXTURES");
    if(!string.IsNullOrEmpty(fixtureRoot))
    {
        foreach(string fixture in new[]{"Rar.rar","Rar5.rar","Rar.solid.rar","Rar5.solid.rar"})
        {
            string fixturePath=Path.Combine(fixtureRoot,fixture);
            var verified=ArchiveVerification.Verify(fixturePath);
            Check(verified.Success&&verified.Entries>0,"Compressed RAR integrity: "+fixture+" "+verified.Error);
            var fixturePages=ComicArchive.ListPages(fixturePath);
            foreach(var page in fixturePages)Check(ComicArchive.ReadPage(fixturePath,page).LongLength==page.Size,"Read compressed RAR image: "+fixture);
            string fixtureCbz=Path.Combine(directory,fixture+".cbz");
            ArchiveConverter.ConvertToCbz(fixturePath,fixtureCbz);
            Check(ArchiveVerification.Verify(fixtureCbz).Success,"Compressed RAR conversion: "+fixture);
        }
    }
    string sessionDir=Path.Combine(directory,"session");
    string sessionPath=Path.Combine(sessionDir,"library.json");
    Directory.CreateDirectory(sessionDir);
    var sessionLibrary=new LocalLibrary{Books=new(){new LibraryBook{Path=first,Series="Snapshot"}}};
    sessionLibrary.Save(sessionPath);
    using(var session=LibrarySession.Open(sessionPath))
    {
        bool secondSessionBlocked=false;
        try{using var otherSession=LibrarySession.Open(sessionPath);}catch(IOException){secondSessionBlocked=true;}
        Check(secondSessionBlocked,"Second application session cannot acquire library lock");
        string daily=Path.Combine(sessionDir,"automatic-backups");
        LibraryRecovery.CreateDailyBackup(sessionPath,daily);
        sessionLibrary.Books[0].Series="Changed";
        sessionLibrary.Save(sessionPath);
        LibraryRecovery.CreateDailyBackup(sessionPath,daily);
        Check(Directory.GetFiles(daily,"auto-*.json").Length==1&&LibraryRecovery.ReadValidated(Directory.GetFiles(daily,"auto-*.json").Single()).Books[0].Series=="Snapshot","Daily backup retains original committed state");
    }
    using(var reopened=LibrarySession.Open(sessionPath))Check(true,"Library session lock released on close");

    string exportedPresets=Path.Combine(directory,"presets.json");
    DataPresetExchange.Export(exportedPresets,new[]{preset});
    var importedPresets=DataPresetExchange.Import(exportedPresets);
    Check(importedPresets.Count==1&&importedPresets[0].Id!=preset.Id&&importedPresets[0].Name==preset.Name&&importedPresets[0].Actions.Count==preset.Actions.Count,"Portable Data Manager presets roundtrip with new ID");
    string packagePath=Path.Combine(directory,"legacy.crplugin");
    using(var package=ZipFile.Open(packagePath,ZipArchiveMode.Create)){
        using(var writer=new StreamWriter(package.CreateEntry("package.ini").Open()))writer.Write("Name=Fixture Plugin");
        using(var writer=new StreamWriter(package.CreateEntry("scripts/metadata.py").Open()))writer.Write("#@Name Fixture command\n#@Hook Books\ndef update(books):\n    pass\n");
    }
    string pluginRoot=Path.Combine(directory,"installed-plugins");
    var installed=PluginPackages.Install(packagePath,pluginRoot);
    Check(installed.Name=="Fixture Plugin"&&installed.Commands.Single().Supported&&PluginPackages.List(pluginRoot).Count==1,"Install and discover annotated .crplugin package");
    PluginPackages.SetEnabled(pluginRoot,installed,false);
    Check(PluginPackages.List(pluginRoot).Count==0&&PluginPackages.List(pluginRoot,true).Single().Enabled==false,"Disabled plugin excluded from runnable list");
    var disabled=PluginPackages.List(pluginRoot,true).Single();
    Check(File.Exists(Path.Combine(disabled.Folder,"scripts","metadata.py")),"Disabling preserves plugin files");
    PluginPackages.SetEnabled(pluginRoot,disabled,true);
    Check(PluginPackages.List(pluginRoot).Single().Enabled&&PluginPackages.List(pluginRoot).Single().Commands.Single().Supported,"Re-enable plugin and rediscover supported command");
    string unsafePlugin=Path.Combine(directory,"unsafe.crplugin");
    using(var package=ZipFile.Open(unsafePlugin,ZipArchiveMode.Create))
    using(var writer=new StreamWriter(package.CreateEntry("../escape.py").Open()))writer.Write("not executed");
    bool blockedPlugin=false;
    try{PluginPackages.Install(unsafePlugin,pluginRoot);}catch(InvalidDataException){blockedPlugin=true;}
    Check(blockedPlugin&&PluginPackages.List(pluginRoot).Count==1&&!Directory.EnumerateDirectories(pluginRoot,".pending-*").Any(),"Reject path traversal and clean failed package staging");

    var batchBook=new LibraryBook{Path=first,Series="Transaction",Publisher="Original"};
    var batchLibrary=new LocalLibrary{Books=new(){batchBook}};
    var batchRule=new DataRuleSet{Name="Transactional test",Actions=new(){new MetadataAction{Field="Publisher",Operation="Set",Value="Updated"}}};
    var batchPlans=DataManager.Preview(batchLibrary.Books,batchRule);
    bool failedBatch=false;
    try{DataManager.CommitBatch(batchLibrary,batchPlans,()=>throw new IOException("fixture save failure"));}catch(IOException){failedBatch=true;}
    Check(failedBatch&&batchBook.Publisher=="Original"&&!batchBook.LocalOverrides.ContainsKey("Publisher")&&batchLibrary.LastDataEdits.Count==0,"Failed batch save rolls back metadata and journal");
    Check(DataManager.CommitBatch(batchLibrary,batchPlans,()=>{}).Updated==1&&batchBook.Publisher=="Updated","Successful transactional batch");
    bool failedUndo=false;
    try{DataManager.UndoBatch(batchLibrary,()=>throw new IOException("fixture undo save failure"));}catch(IOException){failedUndo=true;}
    Check(failedUndo&&batchBook.Publisher=="Updated"&&batchLibrary.LastDataEdits.Count==1,"Failed undo save restores applied state");
    Check(DataManager.UndoBatch(batchLibrary,()=>{}).Updated==1&&batchBook.Publisher=="Original","Successful transactional undo");

    var searchBook=new LibraryBook{Path="/fixture/search.cbz",Series="Search fixture"};
    searchBook.ApplyFields(new Dictionary<string,string?>{{"Writer","Specific Writer"},{"Characters","Specific Character"},{"Tags","Specific Tag"}},true);
    var searchLibrary=new LocalLibrary{Books=new(){searchBook}};
    Check(searchLibrary.Search("specific writer","All").Single().Id==searchBook.Id&&searchLibrary.Search("specific character","All").Count()==1&&searchLibrary.Search("specific tag","All").Count()==1,"Quick search includes creators, characters and tags");

    var numbered=new LocalLibrary{Books=new(){new LibraryBook{Path="/fixture/a.cbz",Number="8"},new LibraryBook{Path="/fixture/b.cbz",Number="4"}}};
    var numberPlans=AutoNumber.Preview(numbered.Books,3,false,10);
    Check(DataManager.CommitBatch(numbered,numberPlans,()=>{}).Updated==2&&numbered.Books[0].Number=="3"&&numbered.Books[1].Number=="4"&&numbered.Books[0].Field("Count")=="10","Autonumber honors supplied order and total");
    DataManager.UndoBatch(numbered,()=>{});
    Check(numbered.Books[0].Number=="8"&&numbered.Books[0].Field("Count")==null,"Autonumber undo");
    var altPlans=AutoNumber.Preview(numbered.Books,1,true,2);
    DataManager.CommitBatch(numbered,altPlans,()=>{});
    Check(numbered.Books[0].Number=="8"&&numbered.Books[1].Field("AlternateNumber")=="2"&&numbered.Books[0].Field("AlternateCount")=="2","Alternate numbering preserves primary issue");
    bool badTotal=false;try{AutoNumber.Preview(numbered.Books,5,false,4);}catch(ArgumentException){badTotal=true;}
    Check(badTotal,"Autonumber rejects invalid total");

    string csharpPackage=Path.Combine(directory,"source.crplugin");
    using(var package=ZipFile.Open(csharpPackage,ZipArchiveMode.Create)){
        using(var writer=new StreamWriter(package.CreateEntry("Fixture.csplugin").Open()))writer.Write("[Plugin]");
        using(var writer=new StreamWriter(package.CreateEntry("Fixture.cs").Open()))writer.Write("not compiled during installation");
    }
    var sourcePlugin=PluginPackages.Install(csharpPackage,Path.Combine(directory,"source-plugins"));
    Check(sourcePlugin.Commands.Count==17&&sourcePlugin.Commands.All(c=>c.Method=="Execute"&&c.Path.EndsWith(".csplugin"))&&sourcePlugin.Commands.Select(c=>c.Hook).ToHashSet().SetEquals(new[]{"Books","Library","Editor","CreateBookList","NewBooks","Startup","Shutdown","ConfigScript","BookOpened","NetSearch","ComicInfoHtml","QuickOpenHtml","ParseComicPath","ReaderResized","ComicInfoUI","QuickOpenUI","DrawThumbnailOverlay"}),"Discover C# plugin marker without compilation");

    string relatedDb=Path.Combine(directory,"related-lists.xml");
    Guid folderId=Guid.NewGuid(),baseId=Guid.NewGuid(),dependentId=Guid.NewGuid(),excludedId=Guid.NewGuid(),outsideId=Guid.NewGuid(),allId=Guid.NewGuid();
    File.WriteAllText(relatedDb,$"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
        <Books><Book Id="{b1}" File="/fixture/a.cbz"><Series>Batman</Series><Number>1</Number></Book>
        <Book Id="{b2}" File="/fixture/b.cbz"><Series>Batman</Series><Number>2</Number></Book>
        <Book Id="{outsideId}" File="/fixture/c.cbz"><Series>Batman</Series><Number>3</Number></Book></Books>
        <ComicLists>
          <Item xsi:type="ComicLibraryListItem" Id="{allId}"><Name>Library</Name></Item>
          <Item xsi:type="ComicListItemFolder" Id="{folderId}" CombineMode="Or"><Name>Group</Name><Items>
            <Item xsi:type="ComicIdListItem" Id="{baseId}"><Name>Base</Name><BookIds><guid>{b2}</guid><guid>{b1}</guid></BookIds></Item>
            <Item xsi:type="ComicSmartListItem" Id="{dependentId}"><Name>First in base</Name><BaseListId>{baseId}</BaseListId><Limit>true</Limit><LimitType>Count</LimitType><LimitSelectionType>Position</LimitSelectionType><LimitValue>1</LimitValue><Matchers><ComicBookMatcher xsi:type="ComicBookSeriesMatcher"><MatchValue>Batman</MatchValue></ComicBookMatcher></Matchers></Item>
          </Items></Item>
          <Item xsi:type="ComicSmartListItem" Id="{excludedId}"><Name>Outside folder</Name><BaseListId>{folderId}</BaseListId><NotInBaseList>true</NotInBaseList><Matchers><ComicBookMatcher xsi:type="ComicBookSeriesMatcher"><MatchValue>Batman</MatchValue></ComicBookMatcher></Matchers></Item>
        </ComicLists></ComicDatabase>
        """);
    var related=ComicRackImport.ImportDatabase(relatedDb,"","");
    SavedComicList Related(Guid id)=>related.Lists.Single(l=>l.Id==id);
    Check(related.Warnings.Count==0&&Related(folderId).ChildListIds.SequenceEqual(new[]{baseId,dependentId}),"Preserve original folder relationships");
    Check(Related(dependentId).Resolve(related.Books,related.Lists).Single().Id==b2,"Positional count limit follows base list order");
    Check(Related(folderId).Resolve(related.Books,related.Lists).Select(b=>b.Id).ToHashSet().SetEquals(new[]{b1,b2}),"Folder union resolves children");
    Check(Related(excludedId).Resolve(related.Books,related.Lists).Single().Id==outsideId,"Inverse base-list membership");
    Check(Related(allId).Resolve(related.Books,related.Lists).Count()==3,"Original library list identity");
    Related(dependentId).FilteredIds.Add(b2);
    Check(!Related(dependentId).Resolve(related.Books,related.Lists).Any(),"Exclusions applied after count limit");
    Related(dependentId).ShowFiltered=true;
    Check(Related(dependentId).Resolve(related.Books,related.Lists).Single().Id==b2,"Show filtered items");
    Related(dependentId).BaseListId=folderId;
    bool cycleBlocked=false;try{Related(folderId).Resolve(related.Books,related.Lists).ToArray();}catch(InvalidOperationException){cycleBlocked=true;}
    Check(cycleBlocked,"Reject circular folder and smart-list dependencies");

    var sizedBooks=new[]{new LibraryBook{Id=Guid.Parse("00000000-0000-0000-0000-000000000001"),Path="/missing/a.cbz",Series="Sized",Number="1",ImportedFileSize=300000},new LibraryBook{Id=Guid.Parse("00000000-0000-0000-0000-000000000002"),Path="/missing/b.cbz",Series="Sized",Number="2",ImportedFileSize=748576},new LibraryBook{Id=Guid.Parse("00000000-0000-0000-0000-000000000003"),Path="/missing/c.cbz",Series="Sized",Number="3",ImportedFileSize=10}};
    var sizedList=new SavedComicList{Smart=true,MaxResults=1,LimitUnit="MB",LimitByPosition=true,Rules=new(){new ComicRule{Field="Series",Operator="Equals",Value="Sized"}}};
    Check(sizedList.Resolve(sizedBooks).Single().Id==sizedBooks[0].Id,"Size limit uses strict original cutoff and stops at first oversized item");
    sizedList.LimitUnit="GB";Check(sizedList.Resolve(sizedBooks).Count()==3,"GB limit");
    sizedList.LimitUnit="Count";sizedList.MaxResults=2;sizedList.LimitRandom=true;sizedList.LimitSeed=12345;
    var randomResult=sizedList.Resolve(sizedBooks).Select(x=>x.Id).ToArray();
    Check(randomResult.Length==2&&randomResult.SequenceEqual(sizedList.Resolve(sizedBooks.Reverse()).Select(x=>x.Id)),"Seeded random limits stable across input order");
    Check(sizedList.Resolve(sizedBooks.Take(1)).Count()==1&&sizedList.Resolve(Array.Empty<LibraryBook>()).Count()==0,"Random limits handle empty and single records");
    sizedList.LimitRandom=false;sizedList.LimitUnit="MB";sizedList.MaxResults=1;sizedBooks[0].ImportedFileSize=null;
    bool unknownSizeBlocked=false;try{sizedList.Resolve(sizedBooks).ToArray();}catch(InvalidOperationException){unknownSizeBlocked=true;}
    Check(unknownSizeBlocked,"Unknown archive size is reported rather than silently counted as zero");
    string sizeDb=Path.Combine(directory,"size-limits.xml");
    File.WriteAllText(sizeDb,$"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
        <Books><Book Id="{b1}" File="/fixture/size.cbz"><Series>Sized</Series><FileSize>1024</FileSize></Book></Books>
        <ComicLists><Item xsi:type="ComicSmartListItem"><Name>Random MB</Name><Limit>true</Limit><LimitType>MB</LimitType><LimitSelectionType>Random</LimitSelectionType><LimitRandomSeed>777</LimitRandomSeed><LimitValue>1</LimitValue><Matchers><ComicBookMatcher xsi:type="ComicBookSeriesMatcher"><MatchValue>Sized</MatchValue></ComicBookMatcher></Matchers></Item></ComicLists>
        </ComicDatabase>
        """);
    var importedSize=ComicRackImport.ImportDatabase(sizeDb,"","");
    Check(importedSize.Warnings.Count==0&&importedSize.Books.Single().ImportedFileSize==1024&&importedSize.Lists.Single().LimitSeed==777&&importedSize.Lists.Single().LimitRandom&&importedSize.Lists.Single().Resolve(importedSize.Books).Count()==1,"Import original random MB limit and stored file size");

    string legacyProfileFile=Path.Combine(directory,"dataMan.dat");
    File.WriteAllText(legacyProfileFile,"""
        <collection name="Legacy fixture" version="2.07.06.830">
          <ruleset name="After group" rulesetmode="AND"><rule field="Publisher" modifier="Is" value="New publisher"/><action field="Title" modifier="SetValue" value="{Series}"/></ruleset>
          <group name="Batman defaults">
            <filtersanddefaults rulesetmode="AND"><rule field="Series" modifier="Is" value="Batman"/><action field="Publisher" modifier="SetValue" value="New publisher"/></filtersanddefaults>
            <ruleset name="Before defaults" rulesetmode="AND"><rule field="Publisher" modifier="Is" value="Original"/><action field="Imprint" modifier="SetValue" value="Group child"/></ruleset>
          </group>
          <disabled><ruleset rulesetmode="AND"><action field="Title" modifier="Calc" value="unsupported and disabled"/></ruleset></disabled>
        </collection>
        """);
    var legacyProfile=LegacyDataManagerImport.Import(legacyProfileFile);
    var profileBook=new LibraryBook{Path="/fixture/legacy.cbz",Series="Batman",Publisher="Original",Title="Before"};
    var otherProfileBook=new LibraryBook{Path="/fixture/other.cbz",Series="Other",Publisher="Original",Title="Before"};
    var profileLibrary=new LocalLibrary{Books=new(){profileBook,otherProfileBook}};
    var profilePlans=DataManager.Preview(profileLibrary.Books,legacyProfile);
    Check(profilePlans.Count==1&&profilePlans[0].Changes.Count==3&&profileBook.Publisher=="Original","Legacy hierarchical profile previews without mutating live books");
    Check(DataManager.CommitBatch(profileLibrary,profilePlans,()=>{}).Updated==1&&profileBook.Publisher=="New publisher"&&profileBook.Title=="Batman"&&profileBook.Field("Imprint")=="Group child"&&otherProfileBook.Title=="Before","Legacy group filters, child order, post-child defaults and sequential rules");
    Check(DataManager.UndoBatch(profileLibrary,()=>{}).Updated==1&&profileBook.Publisher=="Original"&&profileBook.Title=="Before","Legacy profile transactional undo");
    string legacyExchange=Path.Combine(directory,"legacy-exchange.json");
    DataPresetExchange.Export(legacyExchange,new[]{legacyProfile});
    Check(DataPresetExchange.Import(legacyExchange).Single().Steps!.Count==2,"Legacy profile native backup roundtrip");
    File.WriteAllText(legacyProfileFile,"""<collection version="2"><ruleset rulesetmode="AND"><action field="Title" modifier="Calc" value="1+1"/></ruleset></collection>""");
    bool unsupportedLegacy=false;try{LegacyDataManagerImport.Import(legacyProfileFile);}catch(NotSupportedException){unsupportedLegacy=true;}
    Check(unsupportedLegacy,"Unsupported legacy action rejects whole profile without execution");

    File.WriteAllText(legacyProfileFile,"""
        <collection name="Extended legacy fixture" version="2">
          <ruleset name="List and numeric conditions" rulesetmode="AND">
            <rule field="Writer" modifier="IsAnyOf" value="Somebody||Jane Doe"/>
            <rule field="Year" modifier="GreaterEq" value="2020"/>
            <rule field="Title" modifier="Contains" value="{Series}"/>
            <action field="Summary" modifier="SetValue" value="{Series}{newline}{Title}{tab}{Year}"/>
            <action field="Tags" modifier="Add" value="New||existing"/>
            <action field="Tags" modifier="Remove" value="old"/>
            <action field="Title" modifier="RemoveLeading" value="Batman "/>
            <action field="Title" modifier="RegexReplace" value="^issue||Chapter"/>
          </ruleset>
        </collection>
        """);
    var extendedLegacy=LegacyDataManagerImport.Import(legacyProfileFile);
    var legacyBook=new LibraryBook{Path="/fixture/extended.cbz",Series="Batman",Title="Batman Issue 1",Year="2020"};
    legacyBook.ApplyFields(new Dictionary<string,string?>{{"Writer","Jane Doe, John Doe"},{"Tags","existing, old"}},true);
    var extendedPlans=DataManager.Preview(new[]{legacyBook},extendedLegacy);
    Check(extendedPlans.Count==1&&extendedPlans[0].Error==null,"Extended legacy list and dynamic conditions match");
    DataManager.ApplyLocal(legacyBook,extendedPlans[0]);
    Check(legacyBook.Title=="Chapter 1"&&legacyBook.Field("Tags")=="existing, New"&&legacyBook.Field("Summary")=="Batman"+Environment.NewLine+"Batman Issue 1    2020","Legacy field references, list changes, prefix removal and regex replacement");
    DataManager.UndoLocal(legacyBook,extendedPlans[0]);
    Check(legacyBook.Title=="Batman Issue 1"&&legacyBook.Field("Tags")=="existing, old","Extended legacy operations undo");
    File.WriteAllText(legacyProfileFile,"""<collection version="2"><ruleset rulesetmode="AND"><action field="Title" modifier="SetValue" value="{UnknownField}"/></ruleset></collection>""");
    bool unknownReference=false;try{LegacyDataManagerImport.Import(legacyProfileFile);}catch(NotSupportedException){unknownReference=true;}
    Check(unknownReference,"Reject unresolved custom field references explicitly");

    File.WriteAllText(legacyProfileFile,"""
        #@ GROUP Batman @ FILTERSANDDEFAULTS <Series.Is:Batman> => <Publisher.SetValue:Legacy publisher>
        #@ NAME Child rule
        <Publisher.Is:Original> => <Imprint.SetValue:Child>
        #@ END_GROUP
        #@ NAME Subsequent rule
        |<Publisher.Is:Legacy publisher> <Year.Is:2020> => <Title.SetValue:{Series} #1>
        #@ END_RULES
        """);
    var textProfile=LegacyDataManagerImport.Import(legacyProfileFile);
    var textBook=new LibraryBook{Path="/fixture/text.cbz",Series="Batman",Publisher="Original",Year="2019"};
    var textPlans=DataManager.Preview(new[]{textBook},textProfile);
    Check(textPlans.Count==1&&textPlans[0].Error==null,"Import original text profile with group and OR rule");
    DataManager.ApplyLocal(textBook,textPlans[0]);
    Check(textBook.Publisher=="Legacy publisher"&&textBook.Field("Imprint")=="Child"&&textBook.Title=="Batman #1","Original text profile executes group defaults and subsequent rules in order");
    File.WriteAllText(legacyProfileFile,"#@ GROUP broken\n<Series.Is:Batman> => <Publisher.SetValue:DC>");
    bool incompleteText=false;try{LegacyDataManagerImport.Import(legacyProfileFile);}catch(InvalidDataException){incompleteText=true;}
    Check(incompleteText,"Reject unclosed legacy text group");

    var listCommand=new ScriptCommand("/fixture/list.py","run","Generated","CreateBookList","");
    var listRequest=ScriptPlans.Snapshot(listCommand,new[]{recoveryBook});
    Check(ScriptPlans.ValidateList(listRequest,new[]{recoveryBook.Id},new[]{recoveryBook}).Single()==recoveryBook.Id,"Script-generated list identity validation");
    bool duplicateListId=false;try{ScriptPlans.ValidateList(listRequest,new[]{recoveryBook.Id,recoveryBook.Id},new[]{recoveryBook});}catch(InvalidDataException){duplicateListId=true;}
    bool unknownListId=false;try{ScriptPlans.ValidateList(listRequest,new[]{Guid.NewGuid()},new[]{recoveryBook});}catch(InvalidDataException){unknownListId=true;}
    Check(duplicateListId&&unknownListId,"Reject duplicate and foreign script list results");
    var scriptList=new SavedComicList{Name="Generated",BookIds=new(){recoveryBook.Id},ScriptSource=new(listCommand,"A","B")};
    Check(!scriptList.IsStatic&&scriptList.Resolve(new[]{recoveryBook}).Single().Id==recoveryBook.Id,"Script snapshot resolves without executing plugin");
    var persistedScriptList=System.Text.Json.JsonSerializer.Deserialize<SavedComicList>(System.Text.Json.JsonSerializer.Serialize(scriptList))!;
    Check(persistedScriptList.ScriptSource?.ParameterB=="B"&&persistedScriptList.BookIds.SequenceEqual(scriptList.BookIds),"Script list definition persists with snapshot");

    string eventRoot=Path.Combine(directory,"event-plugins"),eventFolder=Path.Combine(eventRoot,"plugin-fixture");
    Directory.CreateDirectory(eventFolder);
    string eventScript=Path.Combine(eventFolder,"event.py"),approvals=Path.Combine(directory,"event-trust.json");
    File.WriteAllText(eventScript,"#@Hook Startup\n#@Enabled false\ndef start():\n    pass\n");
    var eventCommand=PluginCatalog.Discover(eventScript).Single();
    Check(eventCommand.IsEvent&&!eventCommand.DefaultEnabled&&PluginEventTrust.Authorized(eventRoot,approvals,"Startup").Count==0,"Startup event disabled absent approval");
    PluginEventTrust.Save(approvals,new[]{new PluginEventApproval(eventScript,"start","Startup",PluginEventTrust.Fingerprint(eventFolder))});
    Check(PluginEventTrust.Authorized(eventRoot,approvals,"Startup").Single().Path==eventScript,"Explicit unchanged-package event approval");
    File.WriteAllText(Path.Combine(eventFolder,"helper.py"),"pass");
    Check(PluginEventTrust.Authorized(eventRoot,approvals,"Startup").Count==0,"Package changes invalidate event approval");
    PluginEventTrust.Save(approvals,new[]{new PluginEventApproval(eventScript,"start","Startup",PluginEventTrust.Fingerprint(eventFolder))});
    PluginPackages.SetEnabled(eventRoot,PluginPackages.List(eventRoot).Single(),false);
    Check(PluginEventTrust.Authorized(eventRoot,approvals,"Startup").Count==0,"Disabled package cannot run events");

    var fileless=BundledScriptActions.NewFilelessSeries(new[]{new LibraryBook{Series="Fixture",Volume="1",Number="2"}},"Fixture",1,1,3);
    Check(fileless.Select(b=>b.Number).SequenceEqual(new[]{"1","3"})&&fileless.All(b=>b.Path=="unlinked:"+b.Id)&&fileless.Select(b=>b.Path).Distinct().Count()==2,"Fileless series creates unique records and skips existing issues");
    bool largeSeriesBlocked=false;try{BundledScriptActions.NewFilelessSeries(Array.Empty<LibraryBook>(),"Fixture",1,1,102);}catch(ArgumentException){largeSeriesBlocked=true;}
    Check(largeSeriesBlocked,"Fileless series respects original range limit");
    var proposedBook=new LibraryBook{Path="/fixture/Batman 3.cbz",Series="Existing"};
    var proposedPlan=BundledScriptActions.Proposed(new[]{proposedBook},false);
    Check(proposedPlan.Single().Changes.All(x=>x.Field!="Series")&&proposedPlan.Single().Changes.Any(x=>x.Field=="Number"&&x.After=="3"),"Commit proposed fills only missing fields by default");
    Check(BundledScriptActions.Proposed(new[]{proposedBook},true).Single().Changes.Any(x=>x.Field=="Series"&&x.After=="Batman"),"Explicit overwrite enables proposed series change");
    string csv=Path.Combine(directory,"fixture-export.csv");
    BundledScriptActions.ExportCsv(csv,new[]{new LibraryBook{Series="=1+1",Title="Title, with \"quotes\"",Number="1"}});
    string csvText=File.ReadAllText(csv);
    Check(csvText.Contains("\"'=1+1\"")&&csvText.Contains("\"Title, with \"\"quotes\"\"\""),"CSV quotes delimiters and neutralizes spreadsheet formulas");
    bool existingCsvBlocked=false;try{BundledScriptActions.ExportCsv(csv,fileless);}catch(IOException){existingCsvBlocked=true;}
    Check(existingCsvBlocked&&File.ReadAllText(csv)==csvText,"CSV export never overwrites existing file");

    var graphicalPanel=new[]{new PluginPanelRow("Heading","","Test"),new PluginPanelRow("Link","More","https://example.com/")};
    Check(PluginVisuals.ValidatePanel(graphicalPanel).Count==2,"Native graphical panel validation");
    bool linkBlocked=false;try{PluginVisuals.ValidatePanel(new[]{new PluginPanelRow("Link","Bad","file:///etc/passwd")});}catch(InvalidDataException){linkBlocked=true;}
    Check(linkBlocked,"Reject non-web graphical panel links");
    var visualRequest=ScriptPlans.Snapshot(new ScriptCommand("/fixture/overlay.py","draw","Overlay","DrawThumbnailOverlay",""),new[]{recoveryBook});
    var visualRows=new[]{new PluginOverlayResult(recoveryBook.Id,new(){new("FillRectangle",0,0,10,10,"#FF0000")})};
    Check(PluginVisuals.ValidateOverlay(visualRequest,visualRows).Count==1,"Native overlay command validation");
    bool outOfBounds=false;try{PluginVisuals.ValidateOverlay(visualRequest,new[]{new PluginOverlayResult(recoveryBook.Id,new(){new("FillRectangle",150,0,20,20,"#FF0000")})});}catch(InvalidDataException){outOfBounds=true;}
    Check(outOfBounds,"Reject out-of-bounds graphical overlay");
    bool foreignOverlay=false;try{PluginVisuals.ValidateOverlay(visualRequest,new[]{new PluginOverlayResult(Guid.NewGuid(),new())});}catch(InvalidDataException){foreignOverlay=true;}
    Check(foreignOverlay,"Reject unknown overlay book identity");

    string xmlPluginFolder=Path.Combine(directory,"xml-plugin");Directory.CreateDirectory(xmlPluginFolder);
    string plainScript=Path.Combine(xmlPluginFolder,"plain.py"),xmlCommands=Path.Combine(xmlPluginFolder,"commands.xml");
    File.WriteAllText(plainScript,"def change(books):\n    pass\n");
    File.WriteAllText(xmlCommands,"""<ArrayOfCommand xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><Command xsi:type="PythonCommand" Hook="Books, Editor" Enabled="false"><Name>Plain command</Name><Method>change</Method><ScriptFile>plain.py</ScriptFile><PCount>0</PCount></Command></ArrayOfCommand>""");
    var xmlDiscovered=PluginCatalog.DiscoverXml(xmlCommands);
    Check(xmlDiscovered.Count==2&&xmlDiscovered.All(c=>c.Path==plainScript&&c.DefinitionPath==xmlCommands&&!c.DefaultEnabled&&c.ParameterCount==0),"Original XML-defined unannotated Python hook discovery");
    Check(PluginCatalog.Discover(plainScript).Count==0&&ScriptPlans.Snapshot(xmlDiscovered[0],new[]{recoveryBook}).DefinitionPath==xmlCommands,"XML hook request carries exact declaration");
    File.WriteAllText(xmlCommands,"""<ArrayOfCommand xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><Command xsi:type="PythonCommand" Hook="Books"><Method>change</Method><ScriptFile>../outside.py</ScriptFile></Command></ArrayOfCommand>""");
    bool xmlEscape=false;try{PluginCatalog.DiscoverXml(xmlCommands);}catch(InvalidDataException){xmlEscape=true;}
    Check(xmlEscape,"Reject escaping XML plugin script path");

    var archivedPackage=PluginPackages.List(eventRoot,true).Single();
    PluginPackages.Archive(eventRoot,archivedPackage,true);
    Check(PluginPackages.List(eventRoot,true).Count==0&&PluginPackages.List(eventRoot,true,true).Single().Archived,"Remove plugin preserves its archived package");
    var removedPackage=PluginPackages.List(eventRoot,true,true).Single();
    Check(File.Exists(Path.Combine(removedPackage.Folder,"event.py")),"Removed plugin retains code and settings");
    PluginPackages.Archive(eventRoot,removedPackage,false);
    Check(!PluginPackages.List(eventRoot,true).Single().Enabled&&PluginPackages.List(eventRoot).Count==0,"Restored package remains disabled");

    var newBooksRequest=ScriptPlans.Snapshot(new ScriptCommand("/fixture/new.py","create","Create","NewBooks",""),Array.Empty<LibraryBook>());
    var newBookId=Guid.NewGuid();
    var newBookFields=MetadataFields.All.ToDictionary(f=>f,f=>(string?)null);newBookFields["Series"]="Fixture";newBookFields["Number"]="1";
    var newBookRow=new ScriptBook(newBookId,"unlinked:"+newBookId,newBookFields);
    var newBookPreview=ScriptPlans.PreviewNewBooks(newBooksRequest,new[]{newBookRow},Array.Empty<LibraryBook>());
    var newBookLibrary=new LocalLibrary();
    bool newRollback=false;try{ScriptPlans.CommitNewBooks(newBookLibrary,Array.Empty<DataPlan>(),newBookPreview,()=>throw new IOException("fixture"));}catch(IOException){newRollback=true;}
    Check(newRollback&&newBookLibrary.Books.Count==0,"NewBooks fileless additions rollback on failed persistence");
    Check(ScriptPlans.CommitNewBooks(newBookLibrary,Array.Empty<DataPlan>(),newBookPreview,()=>{}).Created==1&&newBookLibrary.Books.Single().Id==newBookId,"NewBooks fileless addition commits stable identity");
    bool invalidNewPath=false;try{ScriptPlans.PreviewNewBooks(newBooksRequest,new[]{newBookRow with{Path="/fixture/file.cbz"}},Array.Empty<LibraryBook>());}catch(InvalidDataException){invalidNewPath=true;}
    Check(invalidNewPath,"NewBooks cannot assign an arbitrary existing archive path");

    var customStore=CustomMetadata.Set(null,"Review,Status","yes=done");
    Check(CustomMetadata.Get(customStore,"review,status")=="yes=done","Original custom values escape punctuation and match case-insensitively");
    customStore=CustomMetadata.Set(customStore,"Other","value");
    var customBook=new LibraryBook{Path="/fixture/custom.cbz"};
    customBook.ApplyFields(MetadataFields.Validate(new Dictionary<string,string?>{{CustomMetadata.Field,customStore},{"Title","Local"}}),true);
    var customRequest=ScriptPlans.Snapshot(new ScriptCommand("/fixture/custom.py","update","Custom","Books",""),new[]{customBook});
    var customResult=customRequest.Books.Select(b=>b with{Fields=new Dictionary<string,string?>(b.Fields)}).ToArray();
    customResult[0].Fields[CustomMetadata.Field]=CustomMetadata.Set(customStore,"OTHER",null);
    var customPlans=ScriptPlans.Preview(customRequest,customResult,new[]{customBook});
    var customLib=new LocalLibrary{Books=new(){customBook}};
    Check(DataManager.CommitBatch(customLib,customPlans,()=>{}).Updated==1&&CustomMetadata.Get(customBook.Field(CustomMetadata.Field),"Other")==null,"Custom values are reviewed and applied");
    Check(DataManager.UndoBatch(customLib,()=>{}).Updated==1&&CustomMetadata.Get(customBook.Field(CustomMetadata.Field),"Other")=="value","Custom metadata transactional undo");
    var customSyncPatch=MetadataSync.Prepare(customBook);
    Check(customSyncPatch.Count==1&&customSyncPatch.ContainsKey("Title"),"Custom fields never sync to ComicInfo.xml");
    MetadataSync.Complete(customBook,new Dictionary<string,string?>(customBook.LocalOverrides),customSyncPatch);
    Check(customBook.LocalOverrides.ContainsKey(CustomMetadata.Field)&&!customBook.LocalOverrides.ContainsKey("Title"),"Archive sync preserves local custom values");
    customLib.Merge(new[]{new LibraryBook{Path=customBook.Path}});
    Check(CustomMetadata.Get(customLib.Books.Single().Field(CustomMetadata.Field),"Other")=="value","Rescan preserves library-only custom data");
    var batchA=new LibraryBook{Series="Batman",Volume="1",Number="001",Title="Original"};
    var batchB=new LibraryBook{Series=" batman ",Volume="1",Number="2"};
    var batchC=new LibraryBook{Series="Batman",Volume="2",Number="1"};
    var batchD=new LibraryBook{Series="Superman",Volume="1",Number="1"};
    var runGroups=ComicVineBatch.Group(new[]{batchA,batchB,batchC,batchD,batchA});
    Check(runGroups.Count==3&&runGroups.Single(g=>g.Books.Count==2).Books.Select(b=>b.Id).ToHashSet().SetEquals(new[]{batchA.Id,batchB.Id}),"Multi-series batch groups separately by series and volume and deduplicates selection");
    var issueIndex=ComicVineBatch.UniqueIndex(new[]{new OnlineIssue("1","New","2020-01-01","","",1),new OnlineIssue("02","A","","","",2),new OnlineIssue("2.0","B","","","",3),new OnlineIssue("","Invalid","","","",4)});
    Check(issueIndex.Count==1&&issueIndex.ContainsKey(ComicVineClient.NormalizeIssue(batchA.Number)),"Unique issue index rejects ambiguous and missing online issue numbers");
    var batchPatch=ComicVineBatch.Changes(batchA,issueIndex["1"],new OnlineVolume(123,"Online Batman","2020","DC",5),true);
    Check(!batchPatch.ContainsKey("Series")&&!batchPatch.ContainsKey("Number")&&!batchPatch.ContainsKey("Title")&&batchPatch["Publisher"]=="DC","Batch only-empty patch preserves local identity and existing metadata");

    string expandedMatcherDb=Path.Combine(directory,"expanded-matcher.xml");
    var expandedMatcherId=Guid.NewGuid();
    File.WriteAllText(expandedMatcherDb,$"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Books><Book Id="{expandedMatcherId}" File="/fixture/missing.cbz"><Series>Fixture</Series><Number>2.5</Number><BlackAndWhite>Yes</BlackAndWhite><CustomValuesStore>,Status=Reviewed</CustomValuesStore></Book></Books>
          <ComicLists>
            <Item xsi:type="ComicSmartListItem"><Name>Custom values</Name><Matchers><ComicBookMatcher xsi:type="ComicBookCustomValuesMatcher" MatchOperator="0"><MatchValue>Status</MatchValue><MatchValue2>reviewed</MatchValue2></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Missing and black and white</Name><Matchers><ComicBookMatcher xsi:type="ComicBookIsMissingMatcher" MatchOperator="0"/><ComicBookMatcher xsi:type="ComicBookBlackAndWhiteMatcher" MatchOperator="0"/></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Number range</Name><Matchers><ComicBookMatcher xsi:type="ComicBookNumberMatcher" MatchOperator="3"><MatchValue>2</MatchValue><MatchValue2>3</MatchValue2></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>File name</Name><Matchers><ComicBookMatcher xsi:type="ComicBookFileMatcher" MatchOperator="0"><MatchValue>missing.cbz</MatchValue></ComicBookMatcher></Matchers></Item>
          </ComicLists>
        </ComicDatabase>
        """);
    var expandedMatcherImport=ComicRackImport.ImportDatabase(expandedMatcherDb,"","");
    Check(expandedMatcherImport.Warnings.Count==0&&expandedMatcherImport.Lists.Count==4&&expandedMatcherImport.Lists.All(l=>l.Resolve(expandedMatcherImport.Books).Single().Id==expandedMatcherId),"Original custom values, yes/no, missing file, numeric issue and filename matcher import");
    Check(!new ComicRule{Field="IsMissing",Operator="Equals",Value="Yes"}.Matches(new LibraryBook{Path="unlinked:"+Guid.NewGuid()}),"Fileless record is not a missing linked comic");

    string namedCustomProfile=Path.Combine(directory,"named-custom-profile.dat");
    File.WriteAllText(namedCustomProfile,"""
        <collection version="2"><ruleset name="Custom fields" rulesetmode="AND">
          <rule field="Custom(Status)" modifier="Is" value="Reviewed"/>
          <action field="Custom(Note)" modifier="SetValue" value="{Series} — {Custom(Status)}"/>
          <action field="Custom(Status)" modifier="SetValue" value="Complete"/>
        </ruleset></collection>
        """);
    var namedCustomRules=LegacyDataManagerImport.Import(namedCustomProfile);
    var namedCustomBook=expandedMatcherImport.Books.Single();
    var namedCustomPlans=DataManager.Preview(new[]{namedCustomBook},namedCustomRules);
    Check(namedCustomPlans.Count==1&&namedCustomPlans[0].Error==null,"Original explicit custom Data Manager profile previews");
    DataManager.ApplyLocal(namedCustomBook,namedCustomPlans[0]);
    Check(CustomMetadata.Get(namedCustomBook.Field(CustomMetadata.Field),"Status")=="Complete"&&CustomMetadata.Get(namedCustomBook.Field(CustomMetadata.Field),"Note")=="Fixture — Reviewed","Custom rule conditions, references and ordered actions");
    DataManager.UndoLocal(namedCustomBook,namedCustomPlans[0]);
    Check(CustomMetadata.Get(namedCustomBook.Field(CustomMetadata.Field),"Status")=="Reviewed"&&CustomMetadata.Get(namedCustomBook.Field(CustomMetadata.Field),"Note")==null,"Undo named custom rule changes");

    string arithmeticProfile=Path.Combine(directory,"arithmetic-profile.dat");
    File.WriteAllText(arithmeticProfile,"""
        <collection version="2"><ruleset name="Capture and calculate" rulesetmode="AND">
          <action field="Title" modifier="RegExVarReplace" value="^(?&lt;Series&gt;.+) #(?&lt;Number&gt;[0-9]+)$"/>
          <action field="Number" modifier="Calc" value="({Number}+2)*3"/>
          <action field="Year" modifier="Calc" value="{Year}+1"/>
        </ruleset></collection>
        """);
    var arithmeticBook=new LibraryBook{Path="/fixture/arithmetic.cbz",Title="Batman #4",Series="Original",Year="2020"};
    var arithmeticPlan=DataManager.Preview(new[]{arithmeticBook},LegacyDataManagerImport.Import(arithmeticProfile));
    Check(arithmeticPlan.Count==1&&arithmeticPlan[0].Error==null,"Legacy named captures and arithmetic preview");
    DataManager.ApplyLocal(arithmeticBook,arithmeticPlan[0]);
    Check(arithmeticBook.Series=="Batman"&&arithmeticBook.Number=="18"&&arithmeticBook.Year=="2021","Named capture changes visible to following arithmetic actions");
    Check(LegacyArithmetic.Evaluate("2 + 3 * (4 - 1)") == 11 && LegacyArithmetic.Evaluate("5.5 % 2") == 1.5m,"Arithmetic precedence and decimal remainder");
    Check(LegacyArithmetic.Evaluate("2 ** 3 ** 2")==512m && LegacyArithmetic.Evaluate("-2 ** 2")==-4m && LegacyArithmetic.Evaluate("2 ** -3")==0.125m && LegacyArithmetic.Evaluate("-7 // 2")==-4m,"Bounded power precedence, negative powers and floor division");
    Check(LegacyArithmetic.Evaluate("max(abs(-3), round(4.25,1)) + int(2.9)")==6.3m&&LegacyArithmetic.Evaluate("min(9, floor(4.9), ceil(2.1))")==3m&&LegacyArithmetic.Evaluate("-7 % 3")==2m,"Bounded numeric functions and signed modulo");
    bool unknownCalcFunction=false;try{LegacyArithmetic.Evaluate("exec(1)");}catch(ArgumentException){unknownCalcFunction=true;}
    Check(unknownCalcFunction,"Reject unknown calculation functions");
    bool excessivePower=false;try{LegacyArithmetic.Evaluate("2 ** 1000");}catch(ArgumentException){excessivePower=true;}
    Check(excessivePower,"Reject excessive exponent");
    File.WriteAllText(arithmeticProfile,"""
        <collection version="2">
          <ruleset name="Duplicate lists" rulesetmode="AND">
            <rule field="Tags" modifier="Is" value="A, A"/>
            <action field="Publisher" modifier="SetValue" value="Incorrect"/>
          </ruleset>
          <ruleset name="Regex quantifier" rulesetmode="AND">
            <rule field="Title" modifier="RegEx" value="^x{100}$"/>
            <action field="Year" modifier="Calc" value="2 ** 3 + 10 // 3"/>
          </ruleset>
        </collection>
        """);
    var quantifierBook=new LibraryBook{Path="/fixture/quantifier.cbz",Title=new string('x',100),Publisher="Original"};
    quantifierBook.ApplyFields(new Dictionary<string,string?>{{"Tags","A, B"}},true);
    var quantifierPlan=DataManager.Preview(new[]{quantifierBook},LegacyDataManagerImport.Import(arithmeticProfile));
    Check(quantifierPlan.Count==1&&quantifierPlan[0].Error==null,"Regex quantifiers survive template validation");
    DataManager.ApplyLocal(quantifierBook,quantifierPlan[0]);
    Check(quantifierBook.Year=="11"&&quantifierBook.Publisher=="Original","Power and floor division in imported profiles; duplicate list values do not falsely match");
    string stageSixFixture=Path.Combine(directory,"stage-six.xml");
    File.WriteAllText(stageSixFixture,"""
        <collection version="2"><ruleset name="Issue comparison" rulesetmode="AND"><rule field="Number" modifier="Greater" value="2A"/><action field="Writer" modifier="Replace" value="Smith||Jones"/><action field="Title" modifier="RegExVarAppend" value="^(?&lt;Notes&gt;.*)$"/></ruleset></collection>
        """);
    var stageSixBook=new LibraryBook{Path=first,Number="12A",Title="New note"};
    stageSixBook.ApplyFields(new Dictionary<string,string?>{["Writer"]="Smith, Smithson",["Notes"]="Old note"},true);
    var stageSixPlan=DataManager.Preview(new[]{stageSixBook},LegacyDataManagerImport.Import(stageSixFixture)).Single();
    Check(stageSixPlan.Error==null&&stageSixPlan.Changes.Any(c=>c.Field=="Writer"&&c.After=="Jones, Smithson")&&stageSixPlan.Changes.Any(c=>c.Field=="Notes"&&c.After=="Old note"+Environment.NewLine+"New note"),"Data Manager pseudo-numeric ordering, exact list replacement and multiline capture append");
    File.WriteAllText(stageSixFixture,"""
        <collection version="2"><ruleset name="Division" rulesetmode="AND"><action field="Number" modifier="Calc" value="12 / {Volume}"/></ruleset></collection>
        """);
    var stageSixZero=new LibraryBook{Path=first,Volume="0",Number="1"};
    var stageSixNonzero=new LibraryBook{Path=second,Volume="3",Number="1"};
    var stageSixBatch=DataManager.Preview(new[]{stageSixZero,stageSixNonzero},LegacyDataManagerImport.Import(stageSixFixture));
    Check(stageSixBatch.Count==2&&stageSixBatch[0].Error!=null&&stageSixBatch[1].Changes.Single().After=="4","Arithmetic error affects only the invalid comic, not whole batch");
    var stageSixReadBook=new LibraryBook{Path=first,LastPage=4,Bookmarks=new(){1,3},ScannedLength=2097152};
    stageSixReadBook.ApplyFields(new Dictionary<string,string?>{["PageCount"]="10"},true);
    var stageSixReadRule=new DataRuleSet{Name="Read progress",Conditions=new(){new ComicRule{Field="ReadPercentage",Operator="Numeric equals",Value="50"},new ComicRule{Field="BookmarkCount",Operator="Numeric equals",Value="2"},new ComicRule{Field="FileSizeMB",Operator="Numeric equals",Value="2"}},Actions=new(){new MetadataAction{Field="Publisher",Value="Verified"}}};
    Check(DataManager.Preview(new[]{stageSixReadBook},stageSixReadRule).Single().Changes.Single().After=="Verified","Working preview preserves read progress, bookmarks and file size");
    bool unsafeCalculation=false;try{LegacyArithmetic.Evaluate("__import__('os')");}catch(ArgumentException){unsafeCalculation=true;}
    Check(unsafeCalculation,"Calculation never evaluates arbitrary Python");

    string dataPreviewCsv=Path.Combine(directory,"data-manager-preview.csv");
    DataManager.ExportPreviewCsv(dataPreviewCsv,stageSixBatch.Append(new DataPlan(Guid.NewGuid(),"=formula",Array.Empty<FieldChange>(),"fixture error")));
    string dataPreviewText=File.ReadAllText(dataPreviewCsv);
    Check(dataPreviewText.Contains("Book ID,Path,Field,Before,After,Error")&&dataPreviewText.Contains("\"'=formula\"")&&dataPreviewText.Contains("fixture error"),"Data Manager preview report includes per-book errors and neutralizes formulas");
    bool dataPreviewExists=false;
    try{DataManager.ExportPreviewCsv(dataPreviewCsv,stageSixBatch);}catch(IOException){dataPreviewExists=true;}
    Check(dataPreviewExists&&File.ReadAllText(dataPreviewCsv)==dataPreviewText,"Data Manager preview report refuses overwrite");
    var editedStageSix=DataPresetExchange.ParseEdited(DataPresetExchange.EditableJson(LegacyDataManagerImport.Import(stageSixFixture)).Replace("12 / {Volume}","24 / {Volume}"));
    Check(DataManager.Preview(new[]{stageSixNonzero},editedStageSix).Single().Changes.Single().After=="8","Editable hierarchical profile validates and changes nested actions");
    var workspace=new BrowserWorkspace("Unread run",new[]{"Series","Number","Rating"},"Batman","Unread","Batman","DC",8,true,Guid.NewGuid());
    var workspaceList=BrowserWorkspace.Upsert(Array.Empty<BrowserWorkspace>(),workspace);
    workspaceList=BrowserWorkspace.Upsert(workspaceList,workspace with{Name="unread run",Search="Detective"});
    Check(workspaceList.Count==1&&workspaceList[0].Search=="Detective","Workspace names are case-insensitive and replaceable");
    var workspaceLibrary=new LocalLibrary{BrowserWorkspaces=workspaceList};
    workspaceLibrary.Save(libraryFile);
    var workspaceReload=LibraryRecovery.ReadValidated(libraryFile).BrowserWorkspaces.Single();
    Check(workspaceReload.Columns.SequenceEqual(workspace.Columns)&&workspaceReload.ListId==workspace.ListId&&workspaceReload.Descending,"Workspace layout, list and sort settings persist");
    var columnLibrary=new LocalLibrary{BrowserColumns=new(){"Series","Writer","ReadingProgress"}};
    columnLibrary.Save(libraryFile);
    Check(LibraryRecovery.ReadValidated(libraryFile).BrowserColumns.SequenceEqual(columnLibrary.BrowserColumns),"Custom browser columns persist in order");
    using(var retryHttp=new HttpClient(new RetryComicVineHandler())){
        var retryClient=new ComicVineClient(retryHttp,TimeSpan.Zero);
        Check((await retryClient.SearchVolumesAsync("fixture-key","Retry")).Single().Id==123,"Comic Vine retries a rate-limited request");
    }
    File.WriteAllText(stageSixFixture,"""
        <collection version="2"><ruleset name="File and read filters" rulesetmode="AND"><rule field="FileFormat" modifier="Is" value="CBR"/><rule field="FileIsMissing" modifier="Is" value="False"/><rule field="HasBeenRead" modifier="Is" value="Yes"/><rule field="ReadPercentage" modifier="GreaterEq" value="100"/><action field="Notes" modifier="SetValue" value="{FileName}"/></ruleset></collection>
        """);
    var collectionBook=new LibraryBook{Path=first};
    var collectionPatch=MetadataFields.Validate(new Dictionary<string,string?>{["Rating"]="4.5",["BookPrice"]="12.99",["BookOwner"]="Fixture",["BookLocation"]="Shelf A",["AddedTime"]="2026-12-10T14:00:00"});
    collectionBook.ApplyFields(collectionPatch,true);
    var collectionLibrary=new LocalLibrary{Books=new(){collectionBook}};
    collectionLibrary.Merge(new[]{LocalLibrary.Inspect(first)});
    Check(collectionLibrary.Books.Single().Field("BookOwner")=="Fixture"&&MetadataSync.Prepare(collectionLibrary.Books.Single()).Count==0,"Collection metadata survives rescan and stays out of archive synchronization");
    bool collectionWriteBlocked=false;
    try{ZipMetadataWriter.Edit(first,collectionPatch);}catch(ArgumentException){collectionWriteBlocked=true;}
    Check(collectionWriteBlocked,"Reject embedded collection metadata");
    string collectionRuleFile=Path.Combine(directory,"collection-rule.xml");
    File.WriteAllText(collectionRuleFile,"""
        <collection version="2"><ruleset name="Collection date" rulesetmode="AND"><rule field="AddedTime" modifier="Range" value="2026-12-10||2026-12-10"/><rule field="Rating" modifier="GreaterEq" value="4"/><action field="BookLocation" modifier="SetValue" value="Favorites"/></ruleset></collection>
        """);
    Check(DataManager.Preview(new[]{collectionBook},LegacyDataManagerImport.Import(collectionRuleFile)).Single().Changes.Single().After=="Favorites","Legacy collection rating and inclusive date range");
    string prefsPath=Path.Combine(directory,"legacy-dataman-user.ini");
    File.WriteAllText(prefsPath,"SortLists = True\nCaseSensitive = True\nBreakAfterFirstError = False\n");
    var importedPreferences=LegacyDataManagerImport.ImportPreferences(prefsPath);
    var prefRule=new DataRuleSet{Name="Legacy settings",LegacyPreferences=importedPreferences,Actions=new(){new MetadataAction{Field="Writer",LegacyModifier="Replace",Value="z||A"},new MetadataAction{Field="Writer",LegacyModifier="Add",Value="C"}}};
    var prefBook=new LibraryBook{Path=first};
    prefBook.ApplyFields(new Dictionary<string,string?>{["Writer"]="Z, B"},true);
    Check(DataManager.Preview(new[]{prefBook},prefRule).Single().Changes.Single().After=="A, B, C","Legacy settings import controls list sorting and replacement");
    var stopRule=LegacyDataManagerImport.Import(stageSixFixture);
    // Explicit arithmetic fixture, independent of the most recent stageSixFixture contents.
    stopRule=new DataRuleSet{Name="Stop",LegacyPreferences=new(false,false,true),Actions=new(){new MetadataAction{Field="Number",LegacyModifier="Calc",Value="12 / {Volume}"}}};
    Check(DataManager.Preview(new[]{stageSixZero,stageSixNonzero},stopRule).Count==1,"Legacy stop-on-error preference prevents processing subsequent records");
    var derivedLegacyBook=new LibraryBook{Path=first,Read=true};
    var derivedLegacyPlan=DataManager.Preview(new[]{derivedLegacyBook},LegacyDataManagerImport.Import(stageSixFixture)).Single();
    Check(derivedLegacyPlan.Error==null&&derivedLegacyPlan.Changes.Single().After==Path.GetFileName(first),"Legacy read and file conditions and field references");
    var mock=new FixtureComicVineHandler();
    using(var http=new HttpClient(mock))
    {
        var cv=new ComicVineClient(http,TimeSpan.Zero);
        var volumes=await cv.SearchVolumesAsync("fixture-key","Batman & Robin");
        Check(volumes.Count==1&&volumes[0].Id==123&&volumes[0].Publisher=="DC"&&volumes[0].Year=="2020","Search volumes and parse publisher/year");
        var issues=await cv.GetVolumeIssuesAsync("fixture-key",123);
        Check(issues.Count==2&&ComicVineClient.Match(issues,"002")?.Id==202,"Paginate volume issues and match normalized number");
        var detailed=await cv.GetIssueDetailsAsync("fixture-key",202);
        var patch=ComicVineClient.Patch(detailed);
        Check(patch["Writer"]=="Writer A"&&patch["Penciller"]=="Artist B"&&patch["Characters"]=="Batman"&&patch["StoryArc"]=="Arc A","Map detailed Comic Vine credits to metadata");
        Check(mock.Requests.Count==4&&mock.Requests[0].Contains("Batman%20%26%20Robin")&&mock.Requests[2].Contains("offset=1"),"Encode search and request next page");
        await cv.TestConnectionAsync("fixture-key");
        Check(mock.Requests.Count==5&&mock.Requests[4].Contains("limit=1"),"Read-only Comic Vine connection probe");
        var verifiedVolume=await cv.GetVolumeAsync("fixture-key",123);
        Check(verifiedVolume.Id==123&&verifiedVolume.Publisher=="DC","Explicit volume ID is verified against provider response");
        var sameNames=ComicVineBatch.Group(new[]{new LibraryBook{Series="Batman",Volume="1",Publisher="DC",Year="2020"},new LibraryBook{Series="Batman",Volume="1",Publisher="Other",Year="2020"}});
        Check(sameNames.Count==2,"Identically named series from different publishers remain distinct");
        var ranked=ComicVineBatch.RankVolumes(sameNames.Single(r=>r.Publisher=="DC"),new[]{new OnlineVolume(999,"Batman","2020","Other",5),new OnlineVolume(123,"Batman","2020","DC",5)});
        Check(ranked[0].Id==123,"Volume suggestions prioritize matching publisher and title");
    }

    // Native calendar smart-list operators: no host timezone conversion or partial publication dates.
    var calendarBook=new LibraryBook{Year="2024",Path="/fixture/calendar.cbz"};
    calendarBook.ApplyFields(new Dictionary<string,string?>{{"Month","2"},{"Day","29"},{"AddedTime","2024-03-01T00:15:00+14:00"},{"ReleasedTime","2024-02-29T23:59:59-06:00"}},true);
    var calendarRule=new ComicRule{Field="Published",Operator="Date is",Value="2024-02-29"};
    calendarRule.Validate();
    Check(calendarRule.Matches(calendarBook),"Smart list publication leap day");
    calendarRule.Field="AddedTime";calendarRule.Value="2024-03-01";
    Check(calendarRule.Matches(calendarBook),"Smart list keeps stored calendar date across timezones");
    calendarRule.Field="ReleasedTime";calendarRule.Operator="Date between";calendarRule.Value="2024-02-01";calendarRule.Value2="2024-02-29";
    calendarRule.Validate();
    Check(calendarRule.Matches(calendarBook),"Smart list inclusive date range");
    calendarRule.Operator="Date before";calendarRule.Value="2024-03-01";
    Check(calendarRule.Matches(calendarBook),"Smart list strict date before");
    calendarRule.Operator="Date after";calendarRule.Value="2024-02-29";
    Check(!calendarRule.Matches(calendarBook),"Smart list strict date after");
    calendarRule.Field="Published";calendarBook.ApplyFields(new Dictionary<string,string?>{{"Day","30"}},true);
    Check(!calendarRule.Matches(calendarBook),"Smart list rejects impossible publication date");
    calendarRule.Negate=true;Check(calendarRule.Matches(calendarBook),"Negated date rule includes missing dates");
    bool invalidDateRule=false;
    try{new ComicRule{Field="Published",Operator="Date between",Value="2024-03-01",Value2="2024-02-01"}.Validate();}catch(ArgumentException){invalidDateRule=true;}
    Check(invalidDateRule,"Smart list rejects reversed date range");
    invalidDateRule=false;
    try{new ComicRule{Field="Series",Operator="Date is",Value="2024-01-01"}.Validate();}catch(ArgumentException){invalidDateRule=true;}
    Check(invalidDateRule,"Smart list rejects date operator on text");
    var calendarList=new SavedComicList{Name="Calendar list",Smart=true,Rules=new(){new ComicRule{Field="AddedTime",Operator="Date is",Value="2024-03-01"}}};
    var calendarLibrary=new LocalLibrary{Books=new(){calendarBook},Lists=new(){calendarList}};
    string calendarSnapshot=Path.Combine(directory,"calendar.json");calendarLibrary.Save(calendarSnapshot);
    var calendarReload=LibraryRecovery.ReadValidated(calendarSnapshot);
    Check(calendarReload.Lists.Single().Resolve(calendarReload.Books).Single().Id==calendarBook.Id,"Date smart list persists across library reload");
    
    var recentRule=new ComicRule{Field="AddedTime",Operator="Date in last days",Value="7"};
    recentRule.Validate();
    var referenceDay=new DateOnly(2024,3,7);
    Check(recentRule.Matches(calendarBook,referenceDay),"Rolling seven-day rule includes today and previous six dates");
    Check(!recentRule.Matches(calendarBook,new DateOnly(2024,3,8)),"Rolling seven-day rule excludes eighth date");
    Check(!recentRule.Matches(calendarBook,new DateOnly(2024,2,29)),"Rolling rule excludes future dates");
    recentRule.Operator="Date older than days";
    Check(recentRule.Matches(calendarBook,new DateOnly(2024,3,8))&&!recentRule.Matches(calendarBook,referenceDay),"Older-than rule complementary boundary");
    var nestedDate=new ComicRule{Children=new(){recentRule}};
    Check(nestedDate.Matches(calendarBook,new DateOnly(2024,3,8)),"Nested date rule shares reference date");
    bool badDays=false;
    try{new ComicRule{Field="AddedTime",Operator="Date in last days",Value="0"}.Validate();}catch(ArgumentException){badDays=true;}
    Check(badDays,"Rolling date rules reject zero days");
    var admissionLibrary=new LocalLibrary();
    var admitted=new LibraryBook{Path="/fixture/admitted.cbz"};
    admissionLibrary.Merge(new[]{admitted});
    string? firstAdded=admitted.Field("AddedTime");
    Check(DateTimeOffset.TryParse(firstAdded,out _)&&!admitted.LocalOverrides.ContainsKey("AddedTime"),"New native records receive collection admission date");
    admissionLibrary.Merge(new[]{new LibraryBook{Path=admitted.Path}});
    Check(admissionLibrary.Books.Single().Field("AddedTime")==firstAdded,"Rescan retains original admission date");
    var historical=new LibraryBook{Path="/fixture/historical.cbz"};
    admissionLibrary.Books.Add(historical);
    admissionLibrary.Merge(new[]{new LibraryBook{Path=historical.Path}});
    Check(admissionLibrary.Books.Single(b=>b.Path==historical.Path).Field("AddedTime")==null,"Rescan does not invent historical admission dates");
    var importedHistorical=new LibraryBook{Path="/fixture/imported.cbz",OriginalXml="<Book/>"};
    admissionLibrary.Merge(new[]{importedHistorical});
    Check(importedHistorical.Field("AddedTime")==null,"Imported records without date remain unknown");
    var suppliedDate=new LibraryBook{Path="/fixture/supplied.cbz"};
    suppliedDate.ApplyFields(new Dictionary<string,string?>{{"AddedTime","2001-01-01"}},true);
    admissionLibrary.Merge(new[]{suppliedDate});
    Check(suppliedDate.Field("AddedTime")=="2001-01-01","Explicit added date preserved");
    
    // Original XML uses Added/Released aliases; matcher types come from the Windows engine.
    string legacyDatesPath=Path.Combine(directory,"legacy-dates.xml");
    File.WriteAllText(legacyDatesPath,"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Books><Book><Series>Legacy dates</Series><Year>2024</Year><Added>2024-03-01T10:00:00</Added><Released>2024-02-29T00:00:00</Released><BookOwner>Fixture owner</BookOwner></Book></Books>
          <ComicLists>
            <Item xsi:type="ComicSmartListItem"><Name>Added</Name><Matchers><ComicBookMatcher xsi:type="ComicBookAddedMatcher" MatchOperator="3"><MatchValue>7</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Released</Name><Matchers><ComicBookMatcher xsi:type="ComicBookReleasedMatcher" MatchOperator="4"><MatchValue>2024-02-01</MatchValue><MatchValue2>2024-02-29</MatchValue2></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Published</Name><Matchers><ComicBookMatcher xsi:type="ComicBookPublishedMatcher"><MatchValue>2024-01-01</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Unrated</Name><Matchers><ComicBookMatcher xsi:type="ComicBookRatingMatcher"><MatchValue>0</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Owner</Name><Matchers><ComicBookMatcher xsi:type="ComicBookBookOwnerMatcher"><MatchValue>Fixture owner</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Unknown completion</Name><Matchers><ComicBookMatcher xsi:type="ComicBookSeriesCompleteMatcher" MatchOperator="2"/></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Ambiguous date</Name><Matchers><ComicBookMatcher xsi:type="ComicBookAddedMatcher"><MatchValue>02/03/2024</MatchValue></ComicBookMatcher></Matchers></Item>
          </ComicLists>
        </ComicDatabase>
        """);
    var legacyDates=ComicRackImport.ImportDatabase(legacyDatesPath,"","");
    var legacyDateBook=legacyDates.Books.Single();
    Check(legacyDateBook.Field("AddedTime")=="2024-03-01T10:00:00"&&legacyDateBook.Field("ReleasedTime")=="2024-02-29T00:00:00","Original date element aliases survive import");
    Check(legacyDates.Lists.Take(6).All(l=>l.UnsupportedReason==null),"Import six original date and collection matcher types");
    var legacyRolling=legacyDates.Lists[0].Rules.Single();
    Check(legacyRolling.Matches(legacyDateBook,new DateOnly(2024,3,8))&&!legacyRolling.Matches(legacyDateBook,new DateOnly(2024,3,9)),"Legacy rolling filter includes cutoff date");
    Check(legacyRolling.Matches(legacyDateBook,new DateOnly(2024,2,29)),"Legacy rolling filter preserves future-date behavior");
    Check(legacyDates.Lists.Skip(1).Take(5).All(l=>l.Resolve(legacyDates.Books).Single().Id==legacyDateBook.Id),"Legacy date range, partial publication, zero rating, owner and unknown completion");
    Check(legacyDates.Lists.Last().UnsupportedReason!=null,"Ambiguous localized date is flagged rather than guessed");
    var legacyDateSnapshot=new LocalLibrary{Books=legacyDates.Books,Lists=legacyDates.Lists};
    string legacyDateJson=Path.Combine(directory,"legacy-dates.json");legacyDateSnapshot.Save(legacyDateJson);
    var legacyDateReload=LibraryRecovery.ReadValidated(legacyDateJson);
    Check(legacyDateReload.Lists[0].Rules.Single().LegacyDateSemantics&&legacyDateReload.Lists[3].Rules.Single().MissingNumericAsZero,"Legacy matcher semantics persist in native library");
    
    // Last opened is collection state, not an archive metadata field.
    string openedFixture=Path.Combine(directory,"legacy-opened.xml");
    File.WriteAllText(openedFixture,"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Books><Book><Series>Opened fixture</Series><Opened>2024-03-01T12:30:00</Opened><CurrentPage>0</CurrentPage></Book></Books>
          <ComicLists><Item xsi:type="ComicSmartListItem"><Name>Opened dates</Name><Matchers><ComicBookMatcher xsi:type="ComicBookOpenedMatcher" MatchOperator="0"><MatchValue>2024-03-01</MatchValue></ComicBookMatcher></Matchers></Item></ComicLists>
        </ComicDatabase>
        """);
    var openedImport=ComicRackImport.ImportDatabase(openedFixture,"","");
    var openedBook=openedImport.Books.Single();
    Check(openedBook.Field("OpenedTime")=="2024-03-01T12:30:00","Import original Opened element");
    Check(openedImport.Lists.Single().Resolve(openedImport.Books).Single().Id==openedBook.Id,"Original last-opened matcher migration");
    var openedRule=new ComicRule{Field="OpenedTime",Operator="Date in last days",Value="7"};
    openedRule.Validate();
    Check(openedRule.Matches(openedBook,new DateOnly(2024,3,7)),"Native recently opened smart list");
    Check(MetadataFields.IsLocalOnlyField("OpenedTime")&&!MetadataFields.IsArchiveField("OpenedTime"),"Last opened excluded from archive writes");
    Check(MetadataFields.Validate(new Dictionary<string,string?>{{"OpenedTime","2024-03-01"}})["OpenedTime"]!=null,"Validate last-opened collection metadata");
    var legacyOpenedCondition=new ComicRule{Field="HasBeenOpened",LegacyModifier="Is",Value="True"};
    legacyOpenedCondition.Validate();
    Check(legacyOpenedCondition.Matches(openedBook),"Legacy opened condition includes first-page sessions");
    var neverOpened=new LibraryBook{Path="/fixture/never-opened.cbz"};
    neverOpened.ApplyFields(new Dictionary<string,string?>{{"OpenedTime","0001-01-01"}},true);
    Check(!legacyOpenedCondition.Matches(neverOpened),"Original minimum date does not imply opened");
    var openedLibrary=new LocalLibrary{Books=openedImport.Books};
    openedLibrary.Merge(new[]{new LibraryBook{Path=openedBook.Path}});
    Check(openedLibrary.Books.Single().Field("OpenedTime")==openedBook.Field("OpenedTime"),"Rescan retains last-opened metadata");
    
    var comparisonBook=new LibraryBook{Series="Fixture",Publisher="Fixture",Number="4",Title="Fixture #4"};
    comparisonBook.ApplyFields(new Dictionary<string,string?>{{"Count","4"},{"AlternateCount","5"},{"AlternateNumber","3"}},false);
    var compareText=new ComicRule{Field="Series",Operator="Equals",Value="{Publisher}",UseFieldReferences=true};
    compareText.Validate();Check(compareText.Matches(comparisonBook),"Smart list text field comparison");
    compareText.UseFieldReferences=false;Check(!compareText.Matches(comparisonBook),"Literal brace values remain literal unless enabled");
    var compareRange=new ComicRule{Field="Number",Operator="Between",Value="{AlternateNumber}",Value2="{AlternateCount}",UseFieldReferences=true};
    compareRange.Validate();Check(compareRange.Matches(comparisonBook),"Numeric range with two metadata references");
    comparisonBook.ApplyFields(new Dictionary<string,string?>{{"AlternateCount","2"}},false);
    Check(!compareRange.Matches(comparisonBook),"Reversed per-record range does not match");
    bool unsupportedReference=false;
    try{new ComicRule{Field="Number",Operator="Numeric equals",Value="{StatsUnsupported}",UseFieldReferences=true}.Validate();}catch(NotSupportedException){unsupportedReference=true;}
    Check(unsupportedReference,"Unsupported aggregate references are rejected");
    string compareFixture=Path.Combine(directory,"legacy-compare.xml");
    File.WriteAllText(compareFixture,"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Books><Book><Series>Fixture</Series><Publisher>Fixture</Publisher><Title>AB12</Title><Number>4</Number><Count>4</Count></Book></Books>
          <ComicLists>
            <Item xsi:type="ComicSmartListItem"><Name>Text reference</Name><Matchers><ComicBookMatcher xsi:type="ComicBookSeriesMatcher"><MatchValue>{Publisher}</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Numeric reference</Name><Matchers><ComicBookMatcher xsi:type="ComicBookNumberMatcher"><MatchValue>{Count}</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Regex quantifier</Name><Matchers><ComicBookMatcher xsi:type="ComicBookTitleMatcher" MatchOperator="7"><MatchValue>^[A-Z]{2}[0-9]{2}$</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Unknown reference</Name><Matchers><ComicBookMatcher xsi:type="ComicBookNumberMatcher"><MatchValue>{StatsUnsupported}</MatchValue></ComicBookMatcher></Matchers></Item>
          </ComicLists>
        </ComicDatabase>
        """);
    var comparisonImport=ComicRackImport.ImportDatabase(compareFixture,"","");
    Check(comparisonImport.Lists.Take(3).All(l=>l.UnsupportedReason==null&&l.Resolve(comparisonImport.Books).Count()==1),"Original field references and regular-expression quantifiers migrate");
    Check(comparisonImport.Lists.Last().UnsupportedReason!=null,"Unknown original aggregate reference remains flagged");
    string compareJson=Path.Combine(directory,"legacy-compare.json");
    new LocalLibrary{Books=comparisonImport.Books,Lists=comparisonImport.Lists}.Save(compareJson);
    var compareReload=LibraryRecovery.ReadValidated(compareJson);
    Check(compareReload.Lists[0].Rules.Single().UseFieldReferences&&compareReload.Lists[1].Resolve(compareReload.Books).Count()==1,"Field reference smart lists persist across reload");
    
    var seriesA=new LibraryBook{Series="Aggregate",Volume="1",Number="1",Read=true,Path="/fixture/aggregate-1.cbz",Year="2020"};
    var seriesB=new LibraryBook{Series="Aggregate",Volume="01",Number="2",Path="/fixture/aggregate-2.cbz",Year="2022"};
    var otherVolume=new LibraryBook{Series="Aggregate",Volume="2",Number="1",Path="/fixture/aggregate-v2.cbz"};
    seriesA.ApplyFields(new Dictionary<string,string?>{{"Rating","4"},{"Count","2"},{"PageCount","20"},{"SeriesComplete","Yes"}},false);
    seriesB.ApplyFields(new Dictionary<string,string?>{{"Rating","0"},{"Count","3"},{"PageCount","30"},{"SeriesComplete","No"}},false);
    var aggregateBooks=new[]{seriesA,seriesB,otherVolume};
    var aggregateBase=new SavedComicList{Name="One issue only",BookIds=new(){seriesB.Id}};
    var aggregateList=new SavedComicList{Name="Aggregate context",Smart=true,BaseListId=aggregateBase.Id,Rules=new(){
        new ComicRule{Field="StatsCount",Operator="Numeric equals",Value="2"},
        new ComicRule{Field="StatsAverageRating",Operator="Numeric equals",Value="4"},
        new ComicRule{Field="StatsReadPercentage",Operator="Numeric equals",Value="50"},
        new ComicRule{Field="StatsPageCount",Operator="Numeric equals",Value="50"},
        new ComicRule{Field="StatsRunningTimeYears",Operator="Numeric equals",Value="2"},
        new ComicRule{Field="StatsAllComplete",Operator="Equals",Value="Unknown"},
        new ComicRule{Field="Number",Operator="Numeric equals",Value="{StatsCount}",UseFieldReferences=true}
    }};
    foreach(var rule in aggregateList.Rules)rule.Validate();
    Check(aggregateList.Resolve(aggregateBooks,new[]{aggregateBase,aggregateList}).Single().Id==seriesB.Id,"Series aggregates use whole-library series and volume, not just base-list selection");
    string aggregateFixture=Path.Combine(directory,"legacy-series-stats.xml");
    File.WriteAllText(aggregateFixture,"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Books><Book><Series>Aggregate</Series><Volume>1</Volume><Number>1</Number></Book><Book><Series>Aggregate</Series><Volume>1</Volume><Number>2</Number></Book></Books>
          <ComicLists>
            <Item xsi:type="ComicSmartListItem"><Name>Count</Name><Matchers><ComicBookMatcher xsi:type="SmartListSeriesCountMatcher"><MatchValue>2</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Last issue</Name><Matchers><ComicBookMatcher xsi:type="ComicBookNumberMatcher"><MatchValue>{StatsCount}</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Unknown completion</Name><Matchers><ComicBookMatcher xsi:type="SmartListSeriesAllCompleteMatcher" MatchOperator="2"/></Matchers></Item>
          </ComicLists>
        </ComicDatabase>
        """);
    var aggregateImport=ComicRackImport.ImportDatabase(aggregateFixture,"","");
    Check(aggregateImport.Lists.All(l=>l.UnsupportedReason==null),"Original series aggregate matchers migrate");
    Check(aggregateImport.Lists[0].Resolve(aggregateImport.Books).Count()==2&&aggregateImport.Lists[1].Resolve(aggregateImport.Books).Single().Number=="2"&&aggregateImport.Lists[2].Resolve(aggregateImport.Books).Count()==2,"Original aggregate and dynamic statistic references resolve");
    string aggregateJson=Path.Combine(directory,"aggregate.json");
    new LocalLibrary{Books=aggregateImport.Books,Lists=aggregateImport.Lists}.Save(aggregateJson);
    var aggregateReload=LibraryRecovery.ReadValidated(aggregateJson);
    Check(aggregateReload.Lists[1].Resolve(aggregateReload.Books).Single().Number=="2","Series aggregate references persist across reload");
    
    var gapA=new LibraryBook{Series="Gap fixture",Volume="1",Number="1-3",Path="/fixture/gap-a.cbz",Year="2024",FurthestPageRead=10,LastPage=1};
    var gapB=new LibraryBook{Series="Gap fixture",Volume="1",Number="3",Path="/fixture/gap-b.cbz",Year="2025"};
    var gapC=new LibraryBook{Series="Gap fixture",Volume="1",Number="7A",Path="/fixture/gap-c.cbz",Year="2025",FurthestPageRead=4};
    gapC.ApplyFields(new Dictionary<string,string?>{{"OpenedTime","2025-03-01T01:00:00"},{"AddedTime","2025-02-01"}},false);
    var gapBooks=new[]{gapA,gapB,gapC};
    var gapList=new SavedComicList{Name="Series gap statistics",Smart=true,Rules=new(){
        new ComicRule{Field="StatsGapCount",Operator="Numeric equals",Value="1"},
        new ComicRule{Field="StatsMaxGapSize",Operator="Numeric equals",Value="4"},
        new ComicRule{Field="StatsFirstNumber",Operator="Numeric equals",Value="1"},
        new ComicRule{Field="StatsLastNumber",Operator="Numeric equals",Value="7"},
        new ComicRule{Field="StatsPageReadCount",Operator="Numeric equals",Value="14"},
        new ComicRule{Field="StatsLastOpenedTime",Operator="Date is",Value="2025-03-01"},
        new ComicRule{Field="StatsStartOfGap",Operator="Equals",Value="Yes"}
    }};
    foreach(var rule in gapList.Rules)rule.Validate();
    Check(gapList.Resolve(gapBooks).Single().Id==gapB.Id,"Gap start, issue ranges, date maxima and historical pages read");
    gapList.Rules.Last().Field="StatsEndOfGap";
    Check(gapList.Resolve(gapBooks).Single().Id==gapC.Id,"Gap end matches following issue");
    string gapFixture=Path.Combine(directory,"legacy-gap.xml");
    File.WriteAllText(gapFixture,"""
        <ComicDatabase xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Books><Book><Series>Gap</Series><Number>1</Number><CurrentPage>1</CurrentPage><LastPageRead>8</LastPageRead></Book><Book><Series>Gap</Series><Number>4</Number><Opened>2025-03-01T00:00:00</Opened></Book></Books>
          <ComicLists>
            <Item xsi:type="ComicSmartListItem"><Name>Gaps</Name><Matchers><ComicBookMatcher xsi:type="SmartListSeriesGapsMatcher"><MatchValue>1</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Opened</Name><Matchers><ComicBookMatcher xsi:type="SmartListSeriesLastOpenedTimeMatcher"><MatchValue>2025-03-01</MatchValue></ComicBookMatcher></Matchers></Item>
            <Item xsi:type="ComicSmartListItem"><Name>Pages</Name><Matchers><ComicBookMatcher xsi:type="SmartListSeriesPagesReadMatcher"><MatchValue>8</MatchValue></ComicBookMatcher></Matchers></Item>
          </ComicLists>
        </ComicDatabase>
        """);
    var gapImport=ComicRackImport.ImportDatabase(gapFixture,"","");
    Check(gapImport.Books[0].FurthestPageRead==8&&gapImport.Lists.All(l=>l.UnsupportedReason==null&&l.Resolve(gapImport.Books).Count()==2),"Original series gap, date and pages-read matchers migrate");
    var gapLibrary=new LocalLibrary{Books=gapBooks.ToList()};
    gapLibrary.Merge(new[]{new LibraryBook{Path=gapA.Path}});
    Check(gapLibrary.Books.Single(b=>b.Path==gapA.Path).FurthestPageRead==10,"Rescan preserves furthest reading position");
    
    var folderExclusions=LibraryOrganizer.NormalizeExcludedFolders(new[]{"/fixture/keep-out/","/fixture/keep-out","/fixture/elsewhere/../other"});
    Check(folderExclusions.Length==2,"Normalize and deduplicate excluded source folders");
    Check(LibraryOrganizer.IsExcludedSource(new LibraryBook{Path="/fixture/keep-out/nested/one.cbz"},folderExclusions),"Excluded source subfolder matches");
    Check(!LibraryOrganizer.IsExcludedSource(new LibraryBook{Path="/fixture/keep-outside/one.cbz"},folderExclusions),"Folder exclusions respect path boundaries");
    Check(!LibraryOrganizer.IsExcludedSource(new LibraryBook{Path="/fixture/Keep-Out/one.cbz"},folderExclusions),"Folder exclusion preserves Linux case semantics");
    bool rejectedRelativeFolder=false;
    try{LibraryOrganizer.NormalizeExcludedFolders(new[]{"relative/folder"});}catch(ArgumentException){rejectedRelativeFolder=true;}
    Check(rejectedRelativeFolder,"Reject relative exclusion paths");
    var folderPreferences=new LocalLibrary{OrganizerExcludedFolders=folderExclusions.ToList()};
    string folderJson=Path.Combine(directory,"excluded-folders.json");folderPreferences.Save(folderJson);
    Check(LibraryRecovery.ReadValidated(folderJson).OrganizerExcludedFolders.SequenceEqual(folderExclusions),"Organizer exclusions persist in validated library backups");
    
    gapA.Bookmarks.Add(2);
    foreach(var rule in new[]{
        new ComicRule{Field="CurrentPage",LegacyModifier="Is",Value="1"},
        new ComicRule{Field="LastPageRead",LegacyModifier="Greater",Value="9"},
        new ComicRule{Field="BookmarkCount",LegacyModifier="Is",Value="1"},
        new ComicRule{Field="IsLinked",LegacyModifier="Is",Value="True"},
        new ComicRule{Field="FileNameWithExtension",LegacyModifier="Is",Value="gap-a.cbz"},
        new ComicRule{Field="LastPageRead",Operator="Numeric equals",Value="10"}
    }){rule.Validate();Check(rule.Matches(gapA),"Reading and file state condition: "+rule.Field);}
    
    // TAR metadata updates retain the original archive format, page payloads and backup.
    string tarEditPath=Path.Combine(directory,"tar-edit.cbt");
    File.Copy(tarPath,tarEditPath);
    byte[] originalTarBytes=File.ReadAllBytes(tarEditPath);
    string? tarEditBackup=MetadataSync.Write(tarEditPath,new Dictionary<string,string?>{{"Series","TAR fixture"},{"Number","7"}});
    Check(tarEditBackup!=null&&File.ReadAllBytes(tarEditBackup).SequenceEqual(originalTarBytes),"TAR metadata edit retains exact original backup");
    Check(ArchiveDetector.DetectFile(tarEditPath)==ArchiveFormat.Tar&&ComicArchive.ReadMetadata(tarEditPath)?.Get("Series")=="TAR fixture","TAR metadata remains in original archive format");
    Check(Encoding.UTF8.GetString(ComicArchive.ReadPage(tarEditPath,ComicArchive.ListPages(tarEditPath).Single()))=="sample page","TAR edit retains page payload");
    _=MetadataSync.WritePages(tarEditPath,new[]{new PageMetadata(0,"FrontCover","TAR cover",false)});
    Check(ComicArchive.ReadMetadata(tarEditPath)!.GetPages().Single().Bookmark=="TAR cover","TAR page metadata is writable");
    byte[] editedTarBytes=File.ReadAllBytes(tarEditPath);
    bool tarCancelled=false;
    using(var cancelTar=new CancellationTokenSource()){
        cancelTar.Cancel();
        try{MetadataSync.Write(tarEditPath,new Dictionary<string,string?>{{"Title","Cancelled"}},cancelTar.Token);}catch(OperationCanceledException){tarCancelled=true;}
    }
    Check(tarCancelled&&File.ReadAllBytes(tarEditPath).SequenceEqual(editedTarBytes),"Cancelled TAR edit leaves original intact");
    string unsafeTarPath=Path.Combine(directory,"unsafe-tar.cbt");
    using(var unsafeTarStream=File.Create(unsafeTarPath))
    using(var unsafeTarWriter=new System.Formats.Tar.TarWriter(unsafeTarStream)){
        unsafeTarWriter.WriteEntry(new System.Formats.Tar.UstarTarEntry(System.Formats.Tar.TarEntryType.SymbolicLink,"link"){LinkName="elsewhere"});
    }
    byte[] unsafeTarBytes=File.ReadAllBytes(unsafeTarPath);
    bool blockedTarLink=false;
    try{MetadataSync.Write(unsafeTarPath,new Dictionary<string,string?>{{"Title","Blocked"}});}catch(NotSupportedException){blockedTarLink=true;}
    Check(blockedTarLink&&File.ReadAllBytes(unsafeTarPath).SequenceEqual(unsafeTarBytes),"TAR special entries fail closed without file modification");
    Check(!Directory.EnumerateFiles(directory,"*.tmp").Any(),"TAR edits leave no temporary archives");
    
    var folderValueBook=new LibraryBook{Path="/fixture/folder-values.cbz",Publisher="Fixture",Series="Folders",Volume="1",Number="1"};
    folderValueBook.ApplyFields(new Dictionary<string,string?>{{"Genre","Action, Adventure"}},false);
    var folderValueGroups=LibraryOrganizer.ValueGroups("{ValueFolders(Genre,series)}/{Series}",new[]{folderValueBook},new[]{folderValueBook});
    Check(folderValueGroups.Count==1&&folderValueGroups[0].Values.Length==2,"Nested folders use existing metadata selection workflow");
    var folderValueSelection=new Dictionary<OrganizerValueKey,string[]>{{folderValueGroups[0].Key,new[]{"Adventure","Action"}}};
    Check(LibraryOrganizer.BuildRelativePath(folderValueBook,"{ValueFolders(Genre,series)}/{Series}",valueSelections:folderValueSelection)==Path.Combine("Adventure","Action","Folders.cbz"),"Selected metadata values become separate sanitized folder components");
    folderValueSelection[folderValueGroups[0].Key]=new[]{"../outside","A/B"};
    string safeValueFolders=LibraryOrganizer.BuildRelativePath(folderValueBook,"{ValueFolders(Genre,series)}/{Series}",valueSelections:folderValueSelection);
    Check(!safeValueFolders.Split(Path.DirectorySeparatorChar).Contains("..")&&safeValueFolders.Split(Path.DirectorySeparatorChar).Length==3,"Folder values cannot inject path traversal or extra components");
    bool folderFilenameRejected=false;
    try{LibraryOrganizer.BuildRelativePath(folderValueBook,"{ValueFolders(Genre,series)}");}catch(ArgumentException){folderFilenameRejected=true;}
    Check(folderFilenameRejected,"Nested folder token cannot be used as filename");
    
    var rememberedFolders=OrganizerValuePreference.Remember(Array.Empty<OrganizerValuePreference>(),new Dictionary<OrganizerValueKey,string[]>{{folderValueGroups[0].Key,new[]{"Adventure"}}});
    var rememberedSelection=OrganizerValuePreference.InitialSelections(folderValueGroups,rememberedFolders);
    Check(rememberedSelection[folderValueGroups[0].Key].SequenceEqual(new[]{"Adventure"}),"Remember explicit Organizer value selections");
    var changedFolderValues=new[]{new OrganizerValueGroup(folderValueGroups[0].Key,new[]{"Action","New genre"})};
    Check(OrganizerValuePreference.InitialSelections(changedFolderValues,rememberedFolders).Single().Value.Length==0,"Removed selections are not silently replaced with new values");
    string organizerChoicesJson=Path.Combine(directory,"organizer-choices.json");
    new LocalLibrary{OrganizerValuePreferences=rememberedFolders}.Save(organizerChoicesJson);
    Check(LibraryRecovery.ReadValidated(organizerChoicesJson).OrganizerValuePreferences.Single().Values.SequenceEqual(new[]{"Adventure"}),"Remembered Organizer values survive validated library reload");
    
    foreach(var dock in new[]{"Left","Right","Top","Bottom","Hidden","Floating"})
    foreach(var detailDock in new[]{"Together","Left","Right","Top","Bottom","Hidden","Floating"}){
        var independent=new BrowserPaneLayout(dock,250){DetailsDock=detailDock,DetailsSize=320};
        independent.Validate();
        var restored=System.Text.Json.JsonSerializer.Deserialize<BrowserPaneLayout>(System.Text.Json.JsonSerializer.Serialize(independent));
        Check(restored==independent,"Independent docking round trip: "+dock+"/"+detailDock);
    }
    var paneWorkspace=new BrowserWorkspace("Right pane",new[]{"Series","Number"},"","All",null,null,0,false,null){PaneLayout=new BrowserPaneLayout("Right",360)};
    var paneLibrary=new LocalLibrary{BrowserLayout=new BrowserPaneLayout("Hidden",250),BrowserWorkspaces=new(){paneWorkspace}};
    string panePath=Path.Combine(directory,"pane-workspace.json");paneLibrary.Save(panePath);
    var paneReload=LibraryRecovery.ReadValidated(panePath);
    Check(paneReload.BrowserLayout.Dock=="Hidden"&&paneReload.BrowserWorkspaces.Single().PaneLayout==new BrowserPaneLayout("Right",360),"Native pane layout and workspace position persist");
    bool invalidPane=false;
    try{new BrowserPaneLayout("Top",20).Validate();}catch(InvalidDataException){invalidPane=true;}
    Check(invalidPane,"Unsupported pane positions and sizes fail validation");
    
    string legacyWorkspacePath=Path.Combine(directory,"legacy-workspace.xml");
    File.WriteAllText(legacyWorkspacePath,"""
        <DisplayWorkspace>
          <Name>Original layout</Name>
          <DatabaseView BrowserSplit="320" ShowBrowser="false">
            <ItemViewConfig SortKey="20,1" ItemSortOrder="Descending">
              <Columns><Column Id="20"/><Column Id="1"/><Column Id="7" Visible="false"/><Column Id="999"/></Columns>
            </ItemViewConfig>
          </DatabaseView>
        </DisplayWorkspace>
        """);
    var legacyWorkspace=LegacyWorkspaceImport.Read(legacyWorkspacePath);
    Check(legacyWorkspace.Workspace.Name=="Original layout"&&legacyWorkspace.Workspace.Columns.SequenceEqual(new[]{"Publisher","Series"})&&legacyWorkspace.Workspace.SortIndex==1&&legacyWorkspace.Workspace.Descending,"Original Windows workspace columns and sort migrate");
    Check(legacyWorkspace.Workspace.PaneLayout==new BrowserPaneLayout("Hidden",320)&&legacyWorkspace.Warnings.Any(w=>w.Contains("999"))&&legacyWorkspace.Warnings.Any(w=>w.Contains("Secondary")),"Workspace import reports unsupported configuration");
    File.WriteAllText(legacyWorkspacePath,"<!DOCTYPE DisplayWorkspace [<!ENTITY forbidden SYSTEM 'file:///etc/passwd'>]><DisplayWorkspace><Name>&forbidden;</Name></DisplayWorkspace>");
    bool blockedWorkspaceEntity=false;
    try{LegacyWorkspaceImport.Read(legacyWorkspacePath);}catch(System.Xml.XmlException){blockedWorkspaceEntity=true;}
    Check(blockedWorkspaceEntity,"Workspace import prohibits XML external entities");
    
    var scriptHistory=new LibraryBook{Path="/fixture/history.cbz",Series="History",LastPage=1,FurthestPageRead=9,OpenedCount=4,Bookmarks=new(){2,5}};
    scriptHistory.ApplyFields(new Dictionary<string,string?>{{"PageCount","20"},{"BookCollectionStatus","Owned"}},false);
    Check(scriptHistory.ReadingPercentage==50,"Reading progress uses furthest page, not resume position");
    var historySnapshot=ScriptPlans.Snapshot(new ScriptCommand("/fixture/history.py","inspect","History","Books",""),new[]{scriptHistory});
    Check(historySnapshot.Books.Single().FurthestPageRead==9&&historySnapshot.Books.Single().OpenedCount==4&&historySnapshot.Books.Single().BookmarkCount==2&&historySnapshot.Books.Single().RecordedOpen==true,"Plugin snapshot preserves actual reading history");
    bool protectedHistory=false;
    try{ScriptPlans.Preview(historySnapshot,historySnapshot.Books.Select(b=>b with{OpenedCount=999}),new[]{scriptHistory});}catch(InvalidDataException){protectedHistory=true;}
    Check(protectedHistory,"Plugin output cannot change protected reading history");
    var historyLibrary=new LocalLibrary{Books=new(){scriptHistory}};
    historyLibrary.Merge(new[]{new LibraryBook{Path=scriptHistory.Path}});
    Check(historyLibrary.Books.Single().OpenedCount==4&&historyLibrary.Books.Single().FurthestPageRead==9,"Rescan retains historical open count and furthest page");
    string countXml=Path.Combine(directory,"opened-count.xml");
    File.WriteAllText(countXml,"<ComicDatabase><Books><Book><Series>History</Series><OpenCount>12</OpenCount><CurrentPage>1</CurrentPage><LastPageRead>9</LastPageRead><PageCount>20</PageCount></Book></Books></ComicDatabase>");
    var importedHistory=ComicRackImport.ImportDatabase(countXml,"","").Books.Single();
    Check(importedHistory.OpenedCount==12&&importedHistory.ReadingPercentage==50,"Original open count and progress migrate");
    var historyRule=new ComicRule{Field="OpenedCount",LegacyModifier="Greater",Value="10"};
    historyRule.Validate();Check(historyRule.Matches(importedHistory),"Data Manager uses actual open count");
    
    var localeBook=new LibraryBook{Path="/fixture/locale.cbz",Series="Locale"};
    localeBook.ApplyFields(new Dictionary<string,string?>{{"Month","3"},{"AddedTime","2024-03-01T00:30:00+09:00"}},false);
    var frenchFormat=new OrganizerFormatting("",false,new(),new()){CultureName="fr-FR"};
    Check(LibraryOrganizer.BuildRelativePath(localeBook,"{MonthName}/{DateFormat(AddedTime,yyyy-MM-dd)}",frenchFormat)==Path.Combine("mars","2024-03-01.cbz"),"Organizer locale and stored date offset are honored");
    var offsetPatch=MetadataFields.Validate(new Dictionary<string,string?>{{"AddedTime","2024-03-01T00:30:00+09:00"}});
    Check(offsetPatch["AddedTime"]!.StartsWith("2024-03-01T00:30:00")&&offsetPatch["AddedTime"]!.EndsWith("+09:00"),"Metadata normalization preserves explicit time zone offset");
    string localePath=Path.Combine(directory,"organizer-locale.json");
    new LocalLibrary{OrganizerFormatting=frenchFormat}.Save(localePath);
    Check(LibraryRecovery.ReadValidated(localePath).OrganizerFormatting!.CultureName=="fr-FR","Organizer culture persists as a name");
    
    var scaleTimer=System.Diagnostics.Stopwatch.StartNew();
    var large = new LocalLibrary();
    large.Merge(Enumerable.Range(0, 50000).Select(n => new LibraryBook {
        Path = "/fixture/comics/" + n + ".cbz", Series = "Series " + (n / 100), Number = (n % 100).ToString(), Read = n % 2 == 0 }));
    long buildMs=scaleTimer.ElapsedMilliseconds;scaleTimer.Restart();
    large.Save(libraryFile);long saveMs=scaleTimer.ElapsedMilliseconds;scaleTimer.Restart();
    var largeLoaded = LibraryRecovery.ReadValidated(libraryFile);long loadMs=scaleTimer.ElapsedMilliseconds;scaleTimer.Restart();
    Check(largeLoaded.Books.Count == 50000 && largeLoaded.Search("Series 123", "Unread").Count() == 50, "50,000 synthetic records: persist and filter");
    long filterMs=scaleTimer.ElapsedMilliseconds;scaleTimer.Restart();
    var sortedLarge=LocalLibrary.SortDefault(largeLoaded.Filter("","All")).ToArray();
    Check(sortedLarge.Length==50000&&sortedLarge[0].Series=="Series 0"&&sortedLarge[0].Number=="0"&&sortedLarge[2].Number=="2","50,000 record default sorting");
    long sortMs=scaleTimer.ElapsedMilliseconds;
    scaleTimer.Restart();
    var largeAggregate=new SavedComicList{Name="Large series statistics",Smart=true,Rules=new(){
        new ComicRule{Field="StatsCount",Operator="Numeric equals",Value="100"},
        new ComicRule{Field="StatsReadPercentage",Operator="Numeric equals",Value="50"}
    }};
    Check(largeAggregate.Resolve(largeLoaded.Books).Count()==50000,"50,000 records: indexed series aggregate resolution");
    Console.WriteLine($"50,000 record series aggregate resolution: {scaleTimer.ElapsedMilliseconds}ms");

    Console.WriteLine($"50,000 synthetic record timings: merge={buildMs}ms; save={saveMs}ms; validated load={loadMs}ms; query={filterMs}ms; sort={sortMs}ms; database bytes={new FileInfo(libraryFile).Length}");

}
finally { Directory.Delete(directory, recursive: true); }
Console.WriteLine("Native core smoke and archive integration tests passed.");

sealed class FixtureComicVineHandler : HttpMessageHandler
{
    public List<string> Requests {get;}=new();
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string url=request.RequestUri!.AbsoluteUri;Requests.Add(url);
        string body=request.RequestUri.AbsolutePath switch
        {
            "/api/search/"=>"""{"status_code":1,"results":[{"id":123,"name":"Batman & Robin","start_year":2020,"publisher":{"name":"DC"},"count_of_issues":2}]}""",
            "/api/volume/4050-123/"=>"""{"status_code":1,"results":{"id":123,"name":"Batman & Robin","start_year":2020,"publisher":{"name":"DC"},"count_of_issues":2}}""",
            "/api/issues/" when url.Contains("offset=0")=>"""{"status_code":1,"number_of_total_results":2,"results":[{"id":201,"issue_number":"1","name":"One"}]}""",
            "/api/issues/"=>"""{"status_code":1,"number_of_total_results":2,"results":[{"id":202,"issue_number":"2","name":"Two"}]}""",
            "/api/issue/4000-202/"=>"""{"status_code":1,"results":{"id":202,"issue_number":"2","name":"Two","person_credits":[{"name":"Writer A","role":"writer"},{"name":"Artist B","role":"penciler, cover"}],"character_credits":[{"name":"Batman"}],"story_arc_credits":[{"name":"Arc A"}],"volume":{"name":"Batman & Robin"}}}""",
            _=>throw new InvalidOperationException("Unexpected fixture endpoint")
        };
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")});
    }
}

sealed class RetryComicVineHandler : HttpMessageHandler
{
    private int requests;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(++requests==1){
            var retry=new HttpResponseMessage((System.Net.HttpStatusCode)429);
            retry.Headers.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
            return Task.FromResult(retry);
        }
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent("{\"status_code\":1,\"results\":[{\"id\":123,\"name\":\"Retry\"}]}",Encoding.UTF8,"application/json")});
    }
}
