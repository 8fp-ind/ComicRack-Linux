using System.Xml;
using System.IO.Compression;
using System.Xml.Linq;
using System.Globalization;

namespace ComicRack.Linux.Core;

public sealed record LibraryImportResult(List<LibraryBook> Books, List<SavedComicList> Lists, List<string> Warnings);

public static class ComicRackImport
{
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    private static XDocument Read(string path)
    {
        XDocument Load(Stream input)
        {
            using var reader=XmlReader.Create(input,new XmlReaderSettings{
                DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=512L*1024*1024});
            return XDocument.Load(reader);
        }
        using var stream=File.OpenRead(path);
        if(ArchiveDetector.DetectFile(path)!=ArchiveFormat.Zip)return Load(stream);
        using var archive=new ZipArchive(stream,ZipArchiveMode.Read);
        var entries=archive.Entries.Where(e=>e.FullName.Equals("ComicDb.xml",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(entries.Length!=1||entries[0].Length>512L*1024*1024)throw new InvalidDataException("Expected one root ComicDb.xml in the ComicRack backup.");
        using var database=entries[0].Open();
        return Load(database);
    }
    private static string Value(XElement element, string name) =>
        (string?)element.Element(name) ?? (string?)element.Attribute(name) ?? "";
    private static int Number(XElement e, string field) => int.TryParse(Value(e, field), out int n) ? n : 0;
    private static Guid Id(XElement e) => Guid.TryParse(Value(e, "Id"), out var id) && id != Guid.Empty ? id : Guid.NewGuid();

    public static string MapPath(string original, string windowsRoot, string linuxRoot)
    {
        if (string.IsNullOrWhiteSpace(original)) return "";
        if (string.IsNullOrWhiteSpace(windowsRoot) || string.IsNullOrWhiteSpace(linuxRoot))
            return original;
        string input = original.Replace('\\', '/');
        string prefix = windowsRoot.Replace('\\', '/').TrimEnd('/') + "/";
        if (!input.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return original;
        string root = Path.GetFullPath(linuxRoot);
        string mapped = Path.GetFullPath(Path.Combine(root, input[prefix.Length..]));
        if (!mapped.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal))
            throw new InvalidDataException("Mapped path escapes the selected Linux root.");
        return mapped;
    }

    public static LibraryImportResult ImportDatabase(string path, string windowsRoot, string linuxRoot,
        CancellationToken token = default)
    {
        var root = Read(path).Root ?? throw new InvalidDataException("Empty database.");
        if (root.Name.LocalName != "ComicDatabase" && root.Name.LocalName != "ComicLibrary")
            throw new InvalidDataException("Expected a ComicRack ComicDatabase or ComicLibrary.");
        var entries = root.Element("Books") ?? throw new InvalidDataException("Database has no Books collection.");
        var result = new LibraryImportResult(new(),new(),new());
        var ids = new HashSet<Guid>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in entries.Elements("Book"))
        {
            token.ThrowIfCancellationRequested();
            var id = Id(e);
            if (!ids.Add(id)) { result.Warnings.Add("Duplicate book ID skipped: " + id); continue; }
            string original = Value(e,"File"), mapped = MapPath(original, windowsRoot, linuxRoot);
            if (mapped.Length == 0) mapped = "unlinked:" + id;
            if (!paths.Add(mapped)) { result.Warnings.Add("Duplicate mapped path skipped: " + mapped); continue; }
            int pages = Number(e,"PageCount"), last = Number(e,"LastPageRead");
            var book=new LibraryBook { Id = id, Path = mapped, Series = Value(e,"Series"), Number = Value(e,"Number"),
                Title = Value(e,"Title"), Publisher = Value(e,"Publisher"), Year = Value(e,"Year"), Volume = Value(e,"Volume"),
                Format = Value(e,"Format"), LastPage = Math.Max(0, Number(e,"CurrentPage")), FurthestPageRead=int.TryParse(Value(e,"LastPageRead"),out int furthest)?Math.Max(0,furthest):null,
                OpenedCount=int.TryParse(e.Element("OpenCount")?.Value??Value(e,"OpenedCount"),out int opened)&&opened>=0?opened:null,
                Read = pages > 0 && last > 0 && (last + 1L) * 100 >= pages * 95L,
                ScanError = File.Exists(mapped) ? null : "Imported comic path not found",
                OriginalXml = e.ToString(SaveOptions.DisableFormatting),
                ImportedFileSize=long.TryParse(Value(e,"FileSize"),out long importedSize)&&importedSize>=0?importedSize:null,
                Metadata = MetadataFields.All.Where(field => e.Element(field) != null).ToDictionary(field => field, field => (string?)e.Element(field)) };
            // Original XmlSerializer names differ from the native property names.
            foreach(var (native,legacy) in new[]{("AddedTime","Added"),("ReleasedTime","Released"),("OpenedTime","Opened")})
                if(!book.Metadata.ContainsKey(native)&&e.Element(legacy)!=null)
                    book.Metadata[native]=Value(e,legacy);
            if (bool.TryParse(Value(e,"Checked"),out bool isChecked)) book.Metadata["Checked"]=isChecked?"Yes":"No";
            // Explicit database metadata takes precedence over archive and filename values on rescan.
            book.ApplyFields(book.Metadata.ToDictionary(x=>x.Key,x=>x.Value),local:true);
            result.Books.Add(book);
        }
        var listIds=new HashSet<Guid>();
        List<Guid> ParseItems(XElement? container,string prefix,int depth=0)
        {
            if(depth>64)throw new InvalidDataException("List folder nesting exceeds migration limit.");
            var children=new List<Guid>();
            if(container==null)return children;
            foreach(var e in container.Elements("Item")){
                token.ThrowIfCancellationRequested();
                var type=(string?)e.Attribute(Xsi+"type")??"";
                var name=Value(e,"Name");
                var list=new SavedComicList{Id=Id(e),Name=prefix+name,OriginalXml=e.ToString(SaveOptions.DisableFormatting)};
                if(!listIds.Add(list.Id)){result.Warnings.Add("Duplicate list ID skipped: "+list.Id);continue;}
                result.Lists.Add(list);children.Add(list.Id);
                if(type=="ComicListItemFolder"){
                    list.FolderMode=Value(e,"CombineMode") is ""?"Or":Value(e,"CombineMode");
                    if(list.FolderMode is not ("And" or "Or" or "Empty"))list.UnsupportedReason="Unknown folder combine mode.";
                    list.ChildListIds=ParseItems(e.Element("Items"),prefix+name+" / ",depth+1);
                }else if(type=="ComicLibraryListItem")list.IsLibraryAlias=true;
                else if(type=="ComicIdListItem")list.BookIds=ReadIds(e.Element("BookIds"));
                else if(type=="ComicSmartListItem"){
                    list.Smart=true;
                    var baseId=Value(e,"BaseListId");
                    if(baseId!=""&&!Guid.TryParse(baseId,out _))list.UnsupportedReason="Invalid base list ID.";
                    if(Guid.TryParse(baseId,out var parsed))list.BaseListId=parsed;
                    list.NotInBaseList=Value(e,"NotInBaseList").Equals("true",StringComparison.OrdinalIgnoreCase);
                    list.ShowFiltered=Value(e,"ShowFiltered").Equals("true",StringComparison.OrdinalIgnoreCase);
                    list.FilteredIds=ReadIds(e.Element("FilteredIds"));
                    if(Value(e,"Limit").Equals("true",StringComparison.OrdinalIgnoreCase)||Value(e,"Limit")=="1"){
                        var selection=Value(e,"LimitSelectionType");
                        string limitValue=Value(e,"LimitValue");
                        int max=limitValue==""?25:int.TryParse(limitValue,out var n)?n:-1;
                        string unit=Value(e,"LimitType");
                        if(unit=="")unit="Count";
                        if(selection=="")selection="Random";
                        if(unit is not ("Count" or "MB" or "GB")||selection is not ("SortedBySeries" or "Position" or "Random")||max<=0)
                            list.UnsupportedReason="Unknown or nonpositive upstream limit.";
                        else{
                            list.MaxResults=max;list.LimitUnit=unit;list.LimitByPosition=selection=="Position";list.LimitRandom=selection=="Random";
                            list.LimitSeed=int.TryParse(Value(e,"LimitRandomSeed"),out var seed)&&seed!=0?seed:Random.Shared.Next(1,int.MaxValue);
                        }
                    }
                    if(list.UnsupportedReason==null)ParseRules(e,list);
                }else list.UnsupportedReason="Unknown upstream list type: "+type;
                if(list.UnsupportedReason!=null)result.Warnings.Add(list.Name+": "+list.UnsupportedReason);
            }
            return children;
        }
        ParseItems(root.Element("ComicLists"),"");
        foreach(var list in result.Lists.Where(l=>l.UnsupportedReason==null)){
            if((list.BaseListId!=Guid.Empty&&!listIds.Contains(list.BaseListId))||list.ChildListIds.Any(id=>!listIds.Contains(id))){
                list.UnsupportedReason="Referenced list missing from original database.";result.Warnings.Add(list.Name+": "+list.UnsupportedReason);
            }
        }
        return result;
    }

    private static List<Guid> ReadIds(XElement? parent)=>parent?.Elements().Select(x=>Guid.TryParse(x.Value,out var id)?id:Guid.Empty).Where(id=>id!=Guid.Empty).Distinct().ToList()??[];

    private static readonly HashSet<string> ImportedStrings=new(StringComparer.Ordinal){
        "Series","Title","Publisher","Format","Writer","Genre","SeriesGroup","StoryArc","Imprint","Characters","Teams","Tags","AlternateSeries","AgeRating","Penciller","Inker","Colorist","CoverArtist","Editor","Translator","Letterer","Locations","MainCharacterOrTeam","Notes","Summary","Review","ScanInformation","Web","File","Directory","Path","CustomValue","BookAge","BookNotes","BookOwner","BookCondition","BookCollectionStatus","BookLocation","BookStore","ISBN","Language","FileFormat"};
    private static readonly HashSet<string> ImportedNumbers=new(StringComparer.Ordinal){"Year","Volume","Count","PageCount","AlternateCount","Day","Month","CommunityRating","Number","AlternateNumber","BookmarkCount","FileSizeMB","ReadPercentage","OpenedCount","Rating","BookPrice","Week"};
    private static readonly HashSet<string> ImportedYesNo=new(StringComparer.Ordinal){"BlackAndWhite","Manga","IsLinked","IsMissing","HasCustomValues","SeriesComplete","Checked"};
    private static string LegacyDateValue(string value)
    {
        // Accept unambiguous ISO dates, including the original XML timestamp form.
        // Do not guess the source Windows culture for ambiguous localized dates.
        if(value.Length>=10&&DateOnly.TryParseExact(value[..10],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)&&
           (value.Length==10||DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out _)))
            return date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        if(string.IsNullOrEmpty(value))return "0001-01-01";
        throw new NotSupportedException("Non-ISO legacy date requires explicit migration.");
    }
    private static void ParseRules(XElement e,SavedComicList list)
    {
        try{
            list.MatchAny=ReadMode(e);
            list.Rules=ReadChildren(e,0);
            if(list.Rules.Count==0)throw new NotSupportedException("Empty rule collection");
        }catch(Exception ex) when(ex is ArgumentException or NotSupportedException){
            list.Rules.Clear();list.UnsupportedReason=ex.Message;
        }
    }
    private static bool ReadMode(XElement e)=>Value(e,"MatcherMode") switch{
        "" or "And"=>false,"Or"=>true,_=>throw new NotSupportedException("Unsupported matcher mode")};
    private static List<ComicRule> ReadChildren(XElement e,int depth)
    {
        if(depth>16)throw new NotSupportedException("Matcher nesting too deep.");
        var result=new List<ComicRule>();
        foreach(var matcher in e.Element("Matchers")?.Elements()??[]){
            string type=(string?)matcher.Attribute(Xsi+"type")??matcher.Name.LocalName;
            var rule=new ComicRule{Negate=Value(matcher,"Not")=="true",IgnoreCase=Value(matcher,"IgnoreCase")!="false"};
            if(type=="ComicBookGroupMatcher"){
                rule.MatchAny=ReadMode(matcher);rule.Children=ReadChildren(matcher,depth+1);
                if(rule.Children.Count==0)throw new NotSupportedException("Empty matcher group");
            }else{
                string field;
                if(type.StartsWith("SmartListSeries",StringComparison.Ordinal)&&type.EndsWith("Matcher",StringComparison.Ordinal)){
                    string statistic=type[15..^7];
                    field=statistic switch{"PercentRead"=>"StatsReadPercentage","PagesRead"=>"StatsPageReadCount","Gaps"=>"StatsGapCount","MinYear"=>"StatsFirstYear","MaxYear"=>"StatsLastYear",_=>"Stats"+statistic};
                    if(!SeriesRuleStatistics.Fields.Contains(field))throw new NotSupportedException("Unsupported series matcher: "+type);
                }else if(type.StartsWith("ComicBook")&&type.EndsWith("Matcher"))field=type[9..^7];
                else throw new NotSupportedException("Unsupported matcher: "+type);
                string op=Value(matcher,"MatchOperator");
                rule.Field=field;rule.Value=Value(matcher,"MatchValue");rule.Value2=Value(matcher,"MatchValue2");
                field=field switch{"FullPath"=>"Path","FileSize"=>"FileSizeMB","CustomValues"=>"CustomValue","Added"=>"AddedTime","Released"=>"ReleasedTime","Opened"=>"OpenedTime","OpenCount"=>"OpenedCount",_=>field};rule.Field=field;
                if(field=="CustomValue"){
                    rule.CustomValueName=rule.Value;
                    rule.Value=op=="6"?rule.Value:rule.Value2; // original ListContains regex uses MatchValue (custom key)
                    rule.Value2="";
                }
                if(ComicRule.ContainsReferenceExpression(rule.Value)||ComicRule.ContainsReferenceExpression(rule.Value2)){
                    if(field=="CustomValue"||(ImportedYesNo.Contains(field)||SeriesRuleStatistics.YesNoFields.Contains(field))||(field is "AddedTime" or "ReleasedTime" or "OpenedTime" or "Published"||SeriesRuleStatistics.DateFields.Contains(field)))
                        throw new NotSupportedException("Unsupported dynamic matcher type.");
                    if(ImportedStrings.Contains(field)&&op is not ("" or "0" or "1" or "4" or "5"))
                        throw new NotSupportedException("Dynamic multi-value and regex matchers are unsupported.");
                    rule.UseFieldReferences=true;
                }
                if((field is "AddedTime" or "ReleasedTime" or "OpenedTime" or "Published"||SeriesRuleStatistics.DateFields.Contains(field))){
                    rule.LegacyDateSemantics=true;
                    rule.Operator=op switch{"" or "0"=>"Date is","1"=>"Date after","2"=>"Date before","3"=>"Legacy date since days","4"=>"Date between",_=>throw new NotSupportedException("Unsupported date operator")};
                    if(op!="3"){
                        rule.Value=LegacyDateValue(rule.Value);
                        if(op=="4")rule.Value2=LegacyDateValue(rule.Value2);
                    }
                }else if((ImportedYesNo.Contains(field)||SeriesRuleStatistics.YesNoFields.Contains(field))){
                    rule.Operator="Equals";
                    rule.Value=field=="Manga"?op switch{"" or "0"=>"Yes","1"=>"YesAndRightToLeft","2"=>"No","3"=>"Unknown",_=>throw new NotSupportedException("Unknown manga operator")}:op switch{"" or "0"=>"Yes","1"=>"No","2"=>"Unknown",_=>throw new NotSupportedException("Unknown Yes/No operator")};
                }else if(ImportedStrings.Contains(field)){
                    rule.Operator=op switch{"" or "0"=>"Equals","1"=>"Contains","2"=>"Contains any","3"=>"Contains all","4"=>"Starts with","5"=>"Ends with","6"=>"List contains","7"=>"Regex",_=>throw new NotSupportedException("Unsupported string operator")};
                    if(rule.Operator is "Contains any" or "Contains all"){
                        // Upstream splits whitespace only when there are no comma/semicolon separators.
                        if(!rule.Value.Contains(',')&&!rule.Value.Contains(';'))rule.Value=string.Join(",",rule.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
                        if(string.IsNullOrWhiteSpace(rule.Value))throw new NotSupportedException("Empty multi-value rule");
                    }
                    if(rule.Operator=="Regex")rule.IgnoreCase=false;
                    if(rule.Operator=="List contains")rule.IgnoreCase=true;
                }else if(ImportedNumbers.Contains(field)||SeriesRuleStatistics.NumericFields.Contains(field)){
                    rule.MissingNumericAsZero=field=="Rating";
                    rule.MissingNumericAsMinusOne=field!="Rating";
                    rule.Operator=op switch{"" or "0"=>"Numeric equals","1"=>"Greater than","2"=>"Less than","3"=>"Between",_=>throw new NotSupportedException("Unsupported numeric operator")};
                }else throw new NotSupportedException("Unsupported upstream rule: "+type);
            }
            rule.Validate(depth);result.Add(rule);
        }
        return result;
    }

    // Export the resolved ordered issue list, not a translation of native-only rule operators.
    public static void ExportReadingList(string path,SavedComicList list,IEnumerable<LibraryBook> books,IEnumerable<SavedComicList>? lists=null)
    {
        if(list.UnsupportedReason!=null)throw new NotSupportedException("Unsupported smart list cannot be resolved.");
        var entries=list.Resolve(books,lists).Select(book=>new XElement("Book",
            new XAttribute("Series",book.Series),new XAttribute("Number",book.Number),
            new XAttribute("Volume",int.TryParse(book.Volume,out int volume)?volume:-1),
            new XAttribute("Year",int.TryParse(book.Year,out int year)?year:-1),
            new XAttribute("Format",book.Format),new XElement("Id",book.Id),
            new XElement("FileName",Path.GetFileName(book.Path)))).ToArray();
        var document=new XDocument(new XElement("ReadingList",new XElement("Name",list.Name),new XElement("Books",entries)));
        using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        document.Save(output);
    }

    public static (SavedComicList List, List<string> Warnings) ImportReadingList(string path, IEnumerable<LibraryBook> books)
    {
        var root = Read(path).Root ?? throw new InvalidDataException("Empty reading list.");
        if (root.Name.LocalName != "ReadingList") throw new InvalidDataException("Expected ComicRack ReadingList.");
        var list = new SavedComicList { Name = Value(root,"Name"), OriginalXml = root.ToString(SaveOptions.DisableFormatting) };
        var warnings = new List<string>();
        if (root.Element("Matchers")?.HasElements == true)
        { list.Smart = true; ParseRules(root,list); if (list.UnsupportedReason != null) warnings.Add(list.UnsupportedReason); return (list,warnings); }
        var index = books.GroupBy(b=>b.Id).ToDictionary(g=>g.Key,g=>g.First());
        var bySeriesIssue=index.Values.GroupBy(b=>(b.Series.ToUpperInvariant(),ComicVineClient.NormalizeIssue(b.Number))).ToDictionary(g=>g.Key,g=>g.ToArray());
        foreach (var e in root.Element("Books")?.Elements("Book") ?? [])
        {
            if (Guid.TryParse(Value(e,"Id"),out var id) && index.ContainsKey(id)) { list.BookIds.Add(id); continue; }
            var candidates=bySeriesIssue.GetValueOrDefault((Value(e,"Series").ToUpperInvariant(),ComicVineClient.NormalizeIssue(Value(e,"Number"))))??[];
            var matches = candidates.Where(b => (Value(e,"Year") is "" or "-1" || b.Year == Value(e,"Year"))
                && (Value(e,"Volume") is "" or "-1" || b.Volume == Value(e,"Volume"))
                && (Value(e,"Format") == "" || b.Format.Equals(Value(e,"Format"),StringComparison.OrdinalIgnoreCase))).Take(2).ToArray();
            if (matches.Length == 1) list.BookIds.Add(matches[0].Id);
            else warnings.Add("Unmatched or ambiguous: " + Value(e,"Series") + " #" + Value(e,"Number"));
        }
        return (list,warnings);
    }
}
