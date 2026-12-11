using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record OrganizePlan(string Source, string Destination, string? Error)
{
    public long? SourceLength { get; init; }
    public DateTime? SourceModifiedUtc { get; init; }
}
public sealed record OrganizeResult(OrganizePlan Plan, bool Success, string? Error);
public sealed record OrganizerSeriesBounds(LibraryBook First,LibraryBook Last);
public sealed class OrganizerRequiredFieldException(string field):ArgumentException("Required metadata is missing: "+field) { }
public sealed record OrganizerValueKey(string Field,string Mode,string Publisher,string Series,string Volume,string Number)
{
    public override string ToString()=>Field+" — "+Series+" vol. "+Volume+(Mode=="issue"?" #"+Number:"")+" ("+Publisher+")";
}
public sealed record OrganizerValueGroup(OrganizerValueKey Key,string[] Values)
{
    public override string ToString()=>Key+" — "+Values.Length+" values";
}
public sealed record OrganizerValuePreference(OrganizerValueKey Key,string[] Values)
{
    public void Validate(){
        if(Key==null||!LegacyDataOperations.Multi.Contains(Key.Field)||Key.Mode is not ("series" or "issue")||
           new[]{Key.Publisher,Key.Series,Key.Volume,Key.Number}.Any(s=>s==null||s.Length>4096)||
           Values==null||Values.Length>1000||Values.Any(v=>v==null||v.Length>4096)||Values.Distinct(StringComparer.Ordinal).Count()!=Values.Length)
            throw new InvalidDataException("Invalid Organizer value preference.");
    }
    public static Dictionary<OrganizerValueKey,string[]> InitialSelections(IEnumerable<OrganizerValueGroup> groups,IEnumerable<OrganizerValuePreference> saved)
    {
        var prior=saved.ToDictionary(p=>p.Key,p=>p.Values.ToHashSet(StringComparer.Ordinal));
        return groups.ToDictionary(g=>g.Key,g=>prior.TryGetValue(g.Key,out var chosen)?g.Values.Where(chosen.Contains).ToArray():g.Values.ToArray());
    }
    public static List<OrganizerValuePreference> Remember(IEnumerable<OrganizerValuePreference> saved,IReadOnlyDictionary<OrganizerValueKey,string[]> selections)
    {
        var result=saved.ToDictionary(p=>p.Key);
        foreach(var pair in selections){var preference=new OrganizerValuePreference(pair.Key,pair.Value.ToArray());preference.Validate();result[pair.Key]=preference;}
        if(result.Count>10000)throw new InvalidOperationException("Organizer value preference limit reached.");
        return result.Values.ToList();
    }
}
public sealed record OrganizerRelink(Guid BookId,string OriginalPath,string CopyPath,string? OriginalScanError)
{
    public string? FinalizationHash {get;init;}
}

/// <summary>Verified copying, reversible relinking and explicitly confirmed move finalization.</summary>
public static class LibraryOrganizer
{
    private static string Component(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var sb = new StringBuilder();
        foreach (char c in value)
        {
            if (char.IsControl(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
                sb.Append('_');
            else sb.Append(c);
        }
        string name = sb.ToString().Trim().Trim('.');
        if (name.Length > 60) name = name[..60];
        return string.IsNullOrWhiteSpace(name) ? fallback : name;
    }

    // Exclusions are literal absolute Linux folders, not regexes or substring matches.
    // Matching is lexical and case-sensitive, consistent with native library paths.
    public static string[] NormalizeExcludedFolders(IEnumerable<string> folders)
    {
        var result=new HashSet<string>(StringComparer.Ordinal);
        foreach(string raw in folders)
        {
            string value=raw.Trim();
            if(value.Length==0)continue;
            if(!Path.IsPathFullyQualified(value)||value.Any(char.IsControl))throw new ArgumentException("Excluded folders must be absolute local paths.");
            string full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
            result.Add(full);
            if(result.Count>256)throw new ArgumentException("At most 256 excluded folders.");
        }
        return result.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    }
    public static bool IsExcludedSource(LibraryBook book,IReadOnlyList<string> normalizedFolders)
    {
        if(normalizedFolders.Count==0||!Path.IsPathFullyQualified(book.Path))return false;
        string full=Path.GetFullPath(book.Path);
        return normalizedFolders.Any(folder=>full.Equals(folder,StringComparison.Ordinal)||
            full.StartsWith(Path.EndsInDirectorySeparator(folder)?folder:folder+Path.DirectorySeparatorChar,StringComparison.Ordinal));
    }

    public const string DefaultTemplate="{Publisher}/{Series}/Volume {Volume}/{Series} #{Number}";
    private static readonly HashSet<string> Tokens=new(MetadataFields.All.Concat(new[]{"FileName"}),StringComparer.Ordinal);
    private static readonly Regex Placeholder=new(@"\{([?!]~?)?([A-Za-z]+)(?:\(([^{}()/\\|]+)\)|:(0{1,8}))?(?:=([^{}|/\\]+))?(?:\|([^{}|/\\]*)\|([^{}|/\\]*)(?:\|([^{}|/\\]*))?)?\}",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private static readonly Regex LeadingArticle=new(@"^(?:the|a|an|de|het|een|die|der|das|des|dem|ein|eines|einer|einen|la|le|l'|les|un|une|el|las|los|una|unos|unas|o|os|um|uma|uns|umas|en|et|il|lo|uno|gli)\s+",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private static string FirstLetter(string? value){
        string text=LeadingArticle.Replace(value?.Trim()??"","").TrimStart();
        return text.Length==0?"":StringInfo.GetNextTextElement(text).ToUpperInvariant();
    }
    private static string MonthName(string? value){
        if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int month))return "";
        return month switch{
            >=1 and <=12=>CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month),
            13=>"Spring",14=>"Summer",15=>"Fall",16=>"Winter",_=>""
        };
    }
    private static (string Publisher,string Series,string Volume) SeriesKey(LibraryBook book)=>(book.Publisher,book.Series,book.Volume);
    private static OrganizerSeriesBounds Bounds(IEnumerable<LibraryBook> books){
        int DateField(string? value)=>int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&n>0?n:int.MaxValue;
        var members=books.ToArray();
        var first=members.OrderBy(b=>DateField(b.Year)).ThenBy(b=>DateField(b.Field("Month")))
            .ThenBy(b=>b.Number,LocalLibrary.IssueNumberComparer).ThenBy(b=>b.Path,StringComparer.Ordinal).First();
        var last=members.OrderBy(b=>b.Number,LocalLibrary.IssueNumberComparer).ThenBy(b=>b.Path,StringComparer.Ordinal).Last();
        return new(first,last);
    }
    private static (string Field,string Mode,string Separator) MultiArgs(string value){
        var args=value.Split(',',3,StringSplitOptions.None);
        if(args.Length!=3||!LegacyDataOperations.Multi.Contains(args[0])||args[1] is not ("issue" or "series")||args[2].Length>32)
            throw new ArgumentException("MultiValue requires a supported list field, issue/series, and separator.");
        return(args[0],args[1],args[2]);
    }
    private static (string Field,string Mode,string Separator) FolderArgs(string value)=>MultiArgs(value+",");
    private static OrganizerValueKey ValueKey(LibraryBook book,string field,string mode)=>new(field,mode,book.Publisher,book.Series,book.Volume,mode=="issue"?book.Number:"");
    private static IEnumerable<string> FieldValues(LibraryBook book,string field)=>(book.Field(field)??"").Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
    public static IReadOnlyList<OrganizerValueGroup> ValueGroups(string template,IEnumerable<LibraryBook> selected,IEnumerable<LibraryBook> wholeLibrary,CancellationToken token=default){
        var fields=Placeholder.Matches(template).Where(m=>m.Groups[2].Value is "MultiValue" or "ValueFolders").Select(m=>m.Groups[2].Value=="ValueFolders"?FolderArgs(m.Groups[3].Value):MultiArgs(m.Groups[3].Value)).Select(x=>(x.Field,x.Mode)).Distinct().ToArray();
        if(fields.Length==0)return Array.Empty<OrganizerValueGroup>();
        var books=selected.ToArray();var all=wholeLibrary.ToArray();
        var output=new List<OrganizerValueGroup>();
        foreach(var (field,mode) in fields){
            token.ThrowIfCancellationRequested();
            var wanted=books.Select(b=>ValueKey(b,field,mode)).ToHashSet();
            var groups=(mode=="series"?all:books).GroupBy(b=>ValueKey(b,field,mode));
            foreach(var group in groups){
                token.ThrowIfCancellationRequested();
                if(!wanted.Contains(group.Key))continue;
                var values=group.SelectMany(b=>FieldValues(b,field)).Distinct(StringComparer.Ordinal).ToArray();
                if(values.Length>1000)throw new ArgumentException("Too many values in an Organizer selection group.");
                if(values.Length>0)output.Add(new(group.Key,values));
            }
        }
        return output;
    }
    public static string BuildRelativePath(LibraryBook book,string template,OrganizerFormatting? formatting=null,OrganizerSeriesBounds? seriesBounds=null,int sequenceIndex=0,IReadOnlyDictionary<OrganizerValueKey,string[]>? valueSelections=null,bool validateOnly=false)
    {
        if(string.IsNullOrWhiteSpace(template)||template.Length>1024||template.Contains('\\')||template.StartsWith('/'))
            throw new ArgumentException("Enter a relative template with / between folders.");
        var parts=template.Split('/');
        if(parts.Any(p=>string.IsNullOrWhiteSpace(p)||p is "." or ".."))
            throw new ArgumentException("Template contains an empty or unsafe path component.");
        formatting?.Validate();
        string Clean(string value,string fallback){
            if(formatting!=null){
                foreach(var pair in formatting.Replacements.OrderByDescending(p=>p.Key.Length).ThenBy(p=>p.Key,StringComparer.Ordinal)){
                    value=value.Replace(pair.Key,pair.Value,StringComparison.Ordinal);
                    if(value.Length>65536)throw new ArgumentException("Organizer replacement expansion exceeds safety limit.");
                }
                if(formatting.CollapseSpaces)value=Regex.Replace(value,@"\s{2,}"," ",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
            }
            return Component(value,fallback);
        }
        string Expand(string part,bool folder)
        {
            var withoutTokens=Placeholder.Replace(part,"");
            if(withoutTokens.Contains('{')||withoutTokens.Contains('}'))
                throw new ArgumentException("Invalid template placeholder.");
            string expanded=Placeholder.Replace(part,m=>{
                string condition=m.Groups[1].Value,key=m.Groups[2].Value;
                bool optional=m.Groups[6].Success;
                if((condition.Length>0&&!optional)||(m.Groups[5].Success&&condition.Length==0)||
                    ((condition=="?"||condition.EndsWith('~'))&&!m.Groups[5].Success)||(condition.Length>0&&m.Groups[8].Success))
                    throw new ArgumentException("Invalid optional or conditional template token.");
                string? value;
                if(key=="Custom"&&m.Groups[3].Success)
                    value=CustomMetadata.Get(book.Field(CustomMetadata.Field),m.Groups[3].Value.Trim());
                else if(key=="MultiValue"&&m.Groups[3].Success){
                    var args=MultiArgs(m.Groups[3].Value);
                    var selectionKey=ValueKey(book,args.Field,args.Mode);
                    var values=valueSelections!=null&&valueSelections.TryGetValue(selectionKey,out var chosen)?chosen:FieldValues(book,args.Field).ToArray();
                    value=string.Join(args.Separator,values);
                }else if(key=="AutoPad"&&m.Groups[3].Success){
                    string field=m.Groups[3].Value;
                    if(field is not ("Number" or "AlternateNumber" or "Volume" or "Count" or "AlternateCount" or "Year" or "Month" or "Day" or "StartYear" or "EndYear" or "StartMonth" or "EndMonth" or "FirstIssueNumber" or "LastIssueNumber"))
                        throw new ArgumentException("AutoPad requires a numeric naming field.");
                    var first=seriesBounds?.First??book;var last=seriesBounds?.Last??book;
                    string? Get(LibraryBook b)=>field switch{"FirstIssueNumber"=>first.Number,"LastIssueNumber"=>last.Number,"StartYear"=>first.Year,"EndYear"=>last.Year,"StartMonth"=>first.Field("Month"),"EndMonth"=>last.Field("Month"),_=>b.Field(field)};
                    value=Get(book);
                    if(value=="-1"||string.IsNullOrWhiteSpace(value))value="";
                    else if(decimal.TryParse(value,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out _)){
                        int width=Math.Clamp((Get(last)??"").TrimStart('-').Split('.')[0].Length,1,8);
                        string sign=value.StartsWith('-')?"-":"";
                        string[] parts=value.TrimStart('-').Split('.',2);
                        value=sign+parts[0].PadLeft(width,'0')+(parts.Length==2?"."+parts[1]:"");
                    }
                }else if(key=="DateFormat"&&m.Groups[3].Success){
                    string[] args=m.Groups[3].Value.Split(',',2,StringSplitOptions.None);
                    if(args.Length!=2||args[0] is not ("AddedTime" or "ReleasedTime")||args[1].Length>64)
                        throw new ArgumentException("DateFormat requires AddedTime/ReleasedTime and a date pattern.");
                    // Validate format even for missing dates, as imports validate with an empty fixture.
                    _=DateTime.UnixEpoch.ToString(args[1],CultureInfo.InvariantCulture);
                    value=DateTime.TryParse(book.Field(args[0]),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var date)?date.ToString(args[1],CultureInfo.InvariantCulture):"";
                }else if(key=="ReadStatus"&&m.Groups[3].Success){
                    string[] args=m.Groups[3].Value.Split(',',3,StringSplitOptions.None);
                    if(args.Length!=3||args[0] is not ("eq" or "gt" or "lt")||!int.TryParse(args[1],NumberStyles.None,CultureInfo.InvariantCulture,out int percent)||percent<0||percent>100)
                        throw new ArgumentException("ReadStatus requires eq/gt/lt, percent 0–100, and text.");
                    int progress=book.Read?100:book.LastPage>0&&int.TryParse(book.Field("PageCount"),out int pages)&&pages>0?(int)Math.Min(99,100L*(book.LastPage+1)/pages):0;
                    bool match=args[0]=="eq"?progress==percent:args[0]=="gt"?progress>percent:progress<percent;
                    value=match?args[2]:"";
                }else if(key=="YesNoStatus"&&m.Groups[3].Success){
                    string[] args=m.Groups[3].Value.Split(',',3,StringSplitOptions.None);
                    if(args.Length!=3||args[0] is not ("Manga" or "BlackAndWhite" or "SeriesComplete")||args[1] is not ("yes" or "no"))
                        throw new ArgumentException("YesNoStatus requires Manga/BlackAndWhite, yes/no, and text.");
                    string? state=book.Field(args[0]);
                    bool match=args[1]=="yes"?state is "Yes" or "YesAndRightToLeft":state=="No";
                    value=match?args[2]:"";
                }else if(key=="Counter"&&m.Groups[3].Success){
                    if(condition.Length>0||m.Groups[4].Success)throw new ArgumentException("Counter does not support conditions or extra padding.");
                    string[] args=m.Groups[3].Value.Split(',',StringSplitOptions.TrimEntries);
                    if(args.Length!=3||!long.TryParse(args[0],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long start)||!long.TryParse(args[1],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long step)||!int.TryParse(args[2],NumberStyles.None,CultureInfo.InvariantCulture,out int width)||width<0||width>8||sequenceIndex<0)
                        throw new ArgumentException("Counter requires start, increment, and padding (0–8).");
                    long number=checked(start+checked(step*sequenceIndex));
                    value=number.ToString(width==0?"0":new string('0',width),CultureInfo.InvariantCulture);
                }else if(key=="FirstLetter"&&m.Groups[3].Success){
                    string field=m.Groups[3].Value.Trim();
                    if(!Tokens.Contains(field)||field==CustomMetadata.Field)throw new ArgumentException("Unknown first-letter field: "+field);
                    value=FirstLetter(field=="FileName"?Path.GetFileNameWithoutExtension(book.Path):book.Field(field));
                }else if(key is ("MonthName" or "StartMonthName" or "EndMonthName")&&!m.Groups[3].Success){
                    string? month=(key=="StartMonthName"?seriesBounds?.First??book:key=="EndMonthName"?seriesBounds?.Last??book:book).Field("Month");
                    value=formatting!=null&&int.TryParse(month,out int monthNumber)&&formatting.Months.TryGetValue(monthNumber,out string? customMonth)?customMonth:MonthName(month);
                }else if(key is ("StartYear" or "EndYear" or "StartMonth" or "EndMonth" or "FirstIssueNumber" or "LastIssueNumber")&&!m.Groups[3].Success){
                    var endpoint=key is ("StartYear" or "StartMonth" or "FirstIssueNumber")?seriesBounds?.First??book:seriesBounds?.Last??book;
                    value=key switch{"StartYear" or "EndYear"=>endpoint.Year,"StartMonth" or "EndMonth"=>endpoint.Field("Month"),_=>endpoint.Number};
                }
                else {
                    if(!Tokens.Contains(key)||key==CustomMetadata.Field||m.Groups[3].Success)
                        throw new ArgumentException("Unknown template field: "+key);
                    value=key=="FileName"?Path.GetFileNameWithoutExtension(book.Path):book.Field(key);
                }
                if(!validateOnly&&formatting!=null){
                    string requiredKey=key switch{
                        "MonthName"=>"Month",
                        "AutoPad" or "DateFormat" or "MultiValue" or "FirstLetter"=>m.Groups[3].Value.Split(',')[0],
                        _=>key
                    };
                    if(formatting.RequiredFields.Contains(requiredKey,StringComparer.Ordinal)&&(string.IsNullOrWhiteSpace(value)||value=="-1"))
                        throw new OrganizerRequiredFieldException(requiredKey);
                }
                if(m.Groups[4].Success){
                    if(key is not ("Number" or "AlternateNumber" or "Volume" or "Count" or "AlternateCount" or "Year" or "Month" or "Day" or "StartYear" or "EndYear" or "StartMonth" or "EndMonth" or "FirstIssueNumber" or "LastIssueNumber"))
                        throw new ArgumentException("Numeric padding is not supported for "+key);
                    // Preserve non-integer issue identifiers such as 1.5 or 12A.
                    if(long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out long number))
                        value=number.ToString(m.Groups[4].Value,CultureInfo.InvariantCulture);
                }
                if(optional){
                    bool missing=string.IsNullOrWhiteSpace(value)||(value=="-1"&&key is ("Volume" or "Count" or "AlternateCount" or "Year" or "Month" or "Day" or "StartYear" or "EndYear" or "StartMonth" or "EndMonth"));
                    if(condition.Length>0){
                        bool match;
                        if(condition.EndsWith('~')){
                            string pattern=m.Groups[5].Value;
                            if(pattern.Length>256)throw new ArgumentException("Organizer regular expression exceeds 256 characters.");
                            var hit=Regex.Match(missing?"":value??"",pattern,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
                            match=hit.Success&&hit.Index==0;
                        }else match=m.Groups[5].Success?string.Equals(missing?"":value,m.Groups[5].Value,StringComparison.Ordinal):missing;
                        if(condition.StartsWith('!')&&m.Groups[5].Success)match=!match;
                        return match?m.Groups[6].Value+m.Groups[7].Value:"";
                    }
                    return missing?(m.Groups[8].Success?(formatting==null?Component(m.Groups[8].Value,""):m.Groups[8].Value):""):m.Groups[6].Value+(formatting==null?Component(value,""):value)+m.Groups[7].Value;
                }
                return formatting==null?Component(value,"Unknown "+key.ToLowerInvariant()):string.IsNullOrWhiteSpace(value)?"Unknown "+key.ToLowerInvariant():value;
            });
            string fallback=folder&&formatting!=null?Component(formatting.EmptyFolder,"Unknown"):"Unknown";
            return Clean(expanded,fallback);
        }
        var expandedNames=new List<string>();
        for(int i=0;i<parts.Length;i++){
            string part=parts[i];
            var match=Placeholder.Match(part);
            if(match.Success&&match.Groups[2].Value=="ValueFolders"){
                if(i==parts.Length-1||match.Value!=part||!match.Groups[3].Success||match.Groups[1].Success||match.Groups[4].Success||match.Groups[5].Success||match.Groups[6].Success)
                    throw new ArgumentException("ValueFolders must occupy an entire folder component, not a filename or conditional token.");
                var args=FolderArgs(match.Groups[3].Value);
                var selectionKey=ValueKey(book,args.Field,args.Mode);
                var values=valueSelections!=null&&valueSelections.TryGetValue(selectionKey,out var chosen)?chosen:FieldValues(book,args.Field).ToArray();
                if(values.Length>32)throw new ArgumentException("ValueFolders supports at most 32 nested folders per selection.");
                if(!validateOnly&&formatting?.RequiredFields.Contains(args.Field,StringComparer.Ordinal)==true&&values.Length==0)
                    throw new OrganizerRequiredFieldException(args.Field);
                if(values.Length==0)expandedNames.Add(Clean(formatting?.EmptyFolder??"","Unknown"));
                else foreach(var value in values)expandedNames.Add(Clean(value,"Unknown"));
            }else expandedNames.Add(Expand(part,i<parts.Length-1));
        }
        var names=expandedNames.ToArray();
        string extension=Path.GetExtension(book.Path);
        if(extension.Length>16||extension.Any(c=>char.IsControl(c)||c is '/' or '\\' or ':'))
            throw new ArgumentException("Unsupported original extension.");
        names[^1]+=extension;
        return Path.Combine(names);
    }
    private static void RejectLinkedParents(string path)
    {
        var parent=new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(path))!);
        while(parent!=null)
        {
            if(parent.LinkTarget!=null)throw new IOException("Destination contains a symbolic link: "+parent.FullName);
            parent=parent.Parent;
        }
    }

    public static IReadOnlyList<OrganizePlan> Plan(IEnumerable<LibraryBook> books,string root,string template=DefaultTemplate,bool numberCollisions=false,IReadOnlySet<Guid>? includedIds=null,OrganizerFormatting? formatting=null,IEnumerable<LibraryBook>? wholeLibrary=null,IReadOnlyDictionary<OrganizerValueKey,string[]>? valueSelections=null,bool inPlace=false)
    {
        if(inPlace){if(template.Contains('/'))throw new ArgumentException("In-place naming requires a filename-only template.");}
        else{if(!Path.IsPathFullyQualified(root))throw new ArgumentException("Use an absolute destination folder.");root=Path.GetFullPath(root);}
        var reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var selected=books.ToArray();
        var bounds=(wholeLibrary??selected).GroupBy(SeriesKey).ToDictionary(g=>g.Key,g=>Bounds(g));
        int sequenceIndex=0;
        return selected.Select(book=>{
            if(includedIds!=null&&!includedIds.Contains(book.Id))
                return new OrganizePlan(book.Path,"","Excluded by Organizer filter");
            int index=sequenceIndex++;
            string destination;
            if(inPlace&&(!Path.IsPathFullyQualified(book.Path)||!File.Exists(book.Path)))return new OrganizePlan(book.Path,"","Source missing or unlinked");
            try{destination=Path.Combine(inPlace?Path.GetDirectoryName(book.Path)!:root,BuildRelativePath(book,template,formatting,bounds.GetValueOrDefault(SeriesKey(book)),index,valueSelections));}
            catch(OrganizerRequiredFieldException ex){return new OrganizePlan(book.Path,"",ex.Message);}
            catch(RegexMatchTimeoutException){return new OrganizePlan(book.Path,"","Naming regular expression timed out");}
            catch(OverflowException){return new OrganizePlan(book.Path,"","Naming counter overflow");}
            string? error=null;
            if(!File.Exists(book.Path))error="Source missing";
            else if(Path.GetFullPath(book.Path)==destination)error="Already organized";
            else try{
                RejectLinkedParents(destination);
                bool Occupied(string path)=>File.Exists(path)||Directory.Exists(path)||new FileInfo(path).LinkTarget!=null||reserved.Contains(path);
                if(Occupied(destination)&&numberCollisions){
                    string folder=Path.GetDirectoryName(destination)!;
                    string stem=Path.GetFileNameWithoutExtension(destination),extension=Path.GetExtension(destination);
                    string original=destination;
                    for(int suffix=2;suffix<=1000;suffix++){
                        string candidate=Path.Combine(folder,stem+" ("+suffix.ToString(CultureInfo.InvariantCulture)+")"+extension);
                        if(!Occupied(candidate)){destination=candidate;break;}
                    }
                    if(destination==original)error="No available numbered destination.";
                }
                if(error==null&&(Occupied(destination)||!reserved.Add(destination)))error="Destination collision";
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){error=ex.Message;}
            if(error!=null)return new OrganizePlan(book.Path,destination,error);
            try{
                var source=new FileInfo(book.Path);
                return new OrganizePlan(book.Path,destination,null){SourceLength=source.Length,SourceModifiedUtc=source.LastWriteTimeUtc};
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                return new OrganizePlan(book.Path,destination,ex.Message);
            }
        }).ToArray();
    }

    public static void ExportPlanCsv(string path,IEnumerable<OrganizePlan> plan,CancellationToken token=default)
    {
        static string Cell(string? value){
            string text=value??"";
            if(text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@'||text.StartsWith('\t')||text.StartsWith('\r'))text="'"+text;
            return "\""+text.Replace("\"","\"\"")+"\"";
        }
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(stream,new UTF8Encoding(true))){
                writer.WriteLine("Source,Destination,Status,Source bytes");
                foreach(var entry in plan){
                    token.ThrowIfCancellationRequested();
                    writer.WriteLine(string.Join(",",new[]{entry.Source,entry.Destination,entry.Error??"Ready",entry.SourceLength?.ToString(CultureInfo.InvariantCulture)}.Select(Cell)));
                }
            }
            token.ThrowIfCancellationRequested();File.Move(temp,path,false);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }

    // Relink only a successfully copied archive. Original files are intentionally retained.
    public static OrganizerRelink Relink(LocalLibrary library,OrganizeResult result)
    {
        if(!result.Success)throw new InvalidOperationException("Cannot relink an unsuccessful copy.");
        string source=Path.GetFullPath(result.Plan.Source),destination=Path.GetFullPath(result.Plan.Destination);
        var book=library.Books.SingleOrDefault(b=>Path.IsPathFullyQualified(b.Path)&&Path.GetFullPath(b.Path)==source)
            ??throw new InvalidOperationException("Original record is no longer in the library.");
        if(library.Books.Any(b=>Path.IsPathFullyQualified(b.Path)&&Path.GetFullPath(b.Path)==destination))
            throw new InvalidOperationException("Destination is already registered.");
        RejectLinkedParents(destination);
        if(!File.Exists(source)||!File.Exists(destination))throw new IOException("Source or destination is missing.");
        if(new FileInfo(destination).LinkTarget!=null)throw new IOException("Destination is a symbolic link.");
        using var a=File.OpenRead(source);using var b=File.OpenRead(destination);
        if(a.Length!=b.Length||!SHA256.HashData(a).AsSpan().SequenceEqual(SHA256.HashData(b)))
            throw new IOException("Destination differs from original; relink refused.");
        var entry=new OrganizerRelink(book.Id,book.Path,destination,book.ScanError);
        book.Path=destination;
        book.ScanError=null;
        return entry;
    }

    // A deterministic sibling name is recoverable from the already persisted journal, even after a crash.
    public static string RecoveryPath(OrganizerRelink entry)
    {
        if(!Path.IsPathFullyQualified(entry.OriginalPath)||entry.BookId==Guid.Empty)
            throw new IOException("Invalid original path or book identity.");
        return Path.Combine(Path.GetDirectoryName(entry.OriginalPath)!,".comicrack-"+entry.BookId.ToString("N")+".relocated");
    }
    private static bool Exists(string path)=>File.Exists(path)||Directory.Exists(path)||new FileInfo(path).LinkTarget!=null;
    public static bool HasParkedOriginals(LocalLibrary library)=>library.LastOrganizerRelinks.Any(e=>Exists(RecoveryPath(e)));
    private static void VerifyIdentical(string originalPath,string copyPath,CancellationToken token)
    {
        RejectLinkedParents(originalPath);RejectLinkedParents(copyPath);
        if(new FileInfo(originalPath).LinkTarget!=null||new FileInfo(copyPath).LinkTarget!=null)
            throw new IOException("Organizer refuses symbolic links.");
        using var original=File.OpenRead(originalPath);
        using var copy=File.OpenRead(copyPath);
        if(original.Length!=copy.Length)throw new IOException("Original and copy differ.");
        byte[] bufferA=new byte[128*1024],bufferB=new byte[128*1024];
        while(true){
            token.ThrowIfCancellationRequested();
            int a=original.ReadAtLeast(bufferA,bufferA.Length,false);
            int b=copy.ReadAtLeast(bufferB,bufferB.Length,false);
            if(a!=b||!bufferA.AsSpan(0,a).SequenceEqual(bufferB.AsSpan(0,b)))throw new IOException("Original and copy differ.");
            if(a==0)return;
        }
    }
    public static int ParkOriginals(LocalLibrary library,CancellationToken token=default)
    {
        var books=library.Books.ToDictionary(b=>b.Id);
        var occupied=library.Books.Where(b=>Path.IsPathFullyQualified(b.Path)).Select(b=>Path.GetFullPath(b.Path)).ToHashSet(StringComparer.Ordinal);
        var actions=new List<(string Source,string Backup,string Copy)>();
        foreach(var entry in library.LastOrganizerRelinks){
            token.ThrowIfCancellationRequested();
            if(!books.TryGetValue(entry.BookId,out var book)||book.Path!=entry.CopyPath||
               !Path.IsPathFullyQualified(entry.CopyPath)||occupied.Contains(entry.OriginalPath))
                throw new InvalidOperationException("Library links changed; relocation refused.");
            string backup=RecoveryPath(entry);
            if(occupied.Contains(backup))throw new IOException("Recovery path already registered.");
            if(Exists(backup)){
                if(Exists(entry.OriginalPath))throw new IOException("Both original and recovery paths exist; relocation refused.");
                VerifyIdentical(backup,entry.CopyPath,token);
                continue;
            }
            if(entry.FinalizationHash!=null&&!Exists(entry.OriginalPath)){
                VerifyHash(entry.CopyPath,entry.FinalizationHash,token);
                continue;
            }
            VerifyIdentical(entry.OriginalPath,entry.CopyPath,token);
            actions.Add((entry.OriginalPath,backup,entry.CopyPath));
        }
        int parked=0;
        foreach(var action in actions){
            token.ThrowIfCancellationRequested();
            VerifyIdentical(action.Source,action.Copy,token);
            RejectLinkedParents(action.Backup);
            if(Exists(action.Backup))throw new IOException("Recovery destination already exists.");
            File.Move(action.Source,action.Backup,false);
            parked++;
        }
        return parked;
    }

    private static string HashFile(string path,CancellationToken token)
    {
        RejectLinkedParents(path);
        if(new FileInfo(path).LinkTarget!=null)throw new IOException("Organizer refuses symbolic links.");
        using var input=File.OpenRead(path);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[128*1024];int count;
        while((count=input.Read(buffer,0,buffer.Length))!=0){token.ThrowIfCancellationRequested();hash.AppendData(buffer,0,count);}
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    private static void VerifyHash(string path,string expected,CancellationToken token){
        if(!string.Equals(HashFile(path,token),expected,StringComparison.Ordinal))
            throw new IOException("Comic differs from the verified relocation fingerprint.");
    }

    // Only after explicitly confirmed relocation: persist the verified fingerprint BEFORE removing a parked original.
    // After a crash the same journal permits retry or reconstruction of the original from the unchanged copy.
    public static int FinalizeMoves(LocalLibrary library,Action persist,CancellationToken token=default)
    {
        var journal=library.LastOrganizerRelinks;
        var books=library.Books.ToDictionary(b=>b.Id);
        var occupied=library.Books.Where(b=>Path.IsPathFullyQualified(b.Path)).Select(b=>Path.GetFullPath(b.Path)).ToHashSet(StringComparer.Ordinal);
        var prepared=new List<OrganizerRelink>();
        foreach(var entry in journal){
            token.ThrowIfCancellationRequested();
            string backup=RecoveryPath(entry);
            if(!books.TryGetValue(entry.BookId,out var book)||book.Path!=entry.CopyPath||occupied.Contains(entry.OriginalPath)||occupied.Contains(backup)||Exists(entry.OriginalPath))
                throw new InvalidOperationException("Library or original paths changed; finalize refused. Park originals first.");
            if(Exists(backup)){
                VerifyIdentical(backup,entry.CopyPath,token);
                string hash=HashFile(backup,token);
                VerifyHash(entry.CopyPath,hash,token);
                prepared.Add(entry with{FinalizationHash=hash});
            }else{
                if(entry.FinalizationHash==null)throw new IOException("Recovery file missing without a verified fingerprint.");
                VerifyHash(entry.CopyPath,entry.FinalizationHash,token);
                prepared.Add(entry);
            }
        }
        token.ThrowIfCancellationRequested();
        library.LastOrganizerRelinks=prepared;
        try{persist();}catch{library.LastOrganizerRelinks=journal;throw;}
        int removed=0;
        foreach(var entry in prepared){
            token.ThrowIfCancellationRequested();
            string backup=RecoveryPath(entry);
            if(!Exists(backup))continue;
            if(Exists(entry.OriginalPath))throw new IOException("Original path has been reoccupied.");
            VerifyIdentical(backup,entry.CopyPath,token);
            VerifyHash(backup,entry.FinalizationHash!,token);
            VerifyHash(entry.CopyPath,entry.FinalizationHash!,token);
            token.ThrowIfCancellationRequested();
            File.Delete(backup);
            removed++;
        }
        return removed;
    }

    // Restore unchanged originals, including reconstructing finalized moves from a verified copy.
    // No current comic copy is deleted or overwritten.
    public static int UndoRelinks(LocalLibrary library,Action persist,CancellationToken token=default)
    {
        var journal=library.LastOrganizerRelinks;
        if(journal.Count==0)return 0;
        var books=library.Books.ToDictionary(b=>b.Id);
        var occupied=library.Books.ToDictionary(b=>b.Path,b=>b.Id,StringComparer.Ordinal);
        var originals=new HashSet<string>(StringComparer.Ordinal);
        var changes=new List<(LibraryBook Book,OrganizerRelink Entry,string? CurrentError)>();
        foreach(var entry in journal){
            token.ThrowIfCancellationRequested();
            if(!books.TryGetValue(entry.BookId,out var book)||book.Path!=entry.CopyPath)
                throw new InvalidOperationException("A library link has changed since organization; undo refused.");
            if(!originals.Add(entry.OriginalPath)||occupied.ContainsKey(entry.OriginalPath))
                throw new InvalidOperationException("Original path is already registered; undo refused.");
            if(!Path.IsPathFullyQualified(entry.OriginalPath)||!Path.IsPathFullyQualified(entry.CopyPath))
                throw new IOException("Invalid organizer journal path.");
            string backup=RecoveryPath(entry);
            if(Exists(backup)&&Exists(entry.OriginalPath))
                throw new IOException("Both original and recovery paths exist; undo refused.");
            if(!Exists(backup)&&!Exists(entry.OriginalPath)&&entry.FinalizationHash!=null)
                VerifyHash(entry.CopyPath,entry.FinalizationHash,token);
            else VerifyIdentical(Exists(backup)?backup:entry.OriginalPath,entry.CopyPath,token);
            changes.Add((book,entry,book.ScanError));
        }
        // Restore physical paths first. On interruption the unchanged journal can be retried.
        foreach(var change in changes){
            token.ThrowIfCancellationRequested();
            string backup=RecoveryPath(change.Entry);
            if(Exists(backup)){
                VerifyIdentical(backup,change.Entry.CopyPath,token);
                RejectLinkedParents(change.Entry.OriginalPath);
                if(Exists(change.Entry.OriginalPath))throw new IOException("Original path now occupied.");
                File.Move(backup,change.Entry.OriginalPath,false);
            }else if(!Exists(change.Entry.OriginalPath)&&change.Entry.FinalizationHash!=null){
                VerifyHash(change.Entry.CopyPath,change.Entry.FinalizationHash,token);
                var restored=CopyAsync(new[]{new OrganizePlan(change.Entry.CopyPath,change.Entry.OriginalPath,null)},token:token).GetAwaiter().GetResult().Single();
                if(!restored.Success)throw new IOException(restored.Error??"Original could not be restored.");
                VerifyHash(change.Entry.OriginalPath,change.Entry.FinalizationHash,token);
            }
        }
        token.ThrowIfCancellationRequested();
        foreach(var change in changes){
            change.Book.Path=change.Entry.OriginalPath;
            change.Book.ScanError=change.Entry.OriginalScanError;
        }
        library.LastOrganizerRelinks=new();
        try{persist();}
        catch{
            foreach(var change in changes){change.Book.Path=change.Entry.CopyPath;change.Book.ScanError=change.CurrentError;}
            library.LastOrganizerRelinks=journal;throw;
        }
        return changes.Count;
    }

    public static async Task<IReadOnlyList<OrganizeResult>> CopyAsync(IEnumerable<OrganizePlan> plan,
        IProgress<OrganizeResult>? progress = null, CancellationToken token = default)
    {
        var entries = plan.ToArray();
        return await Task.Run(() =>
        {
            var results = new List<OrganizeResult>();
            foreach (var item in entries)
            {
                token.ThrowIfCancellationRequested();
                OrganizeResult result;
                if (item.Error != null) result = new(item,false,item.Error);
                else
                {
                    string temporary = item.Destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        RejectLinkedParents(item.Destination);
                        Directory.CreateDirectory(Path.GetDirectoryName(item.Destination)!);
                        RejectLinkedParents(item.Destination);
                        if(File.Exists(item.Destination)||Directory.Exists(item.Destination)||new FileInfo(item.Destination).LinkTarget!=null)
                            throw new IOException("Destination already exists.");
                        var source=new FileInfo(item.Source);
                        long length=source.Length;
                        DateTime modified=source.LastWriteTimeUtc;
                        if((item.SourceLength.HasValue&&item.SourceLength.Value!=length)||
                           (item.SourceModifiedUtc.HasValue&&item.SourceModifiedUtc.Value!=modified))
                            throw new IOException("Source changed after preview; create a new plan.");
                        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        long copied=0;
                        byte[] buffer=new byte[128*1024];
                        using (var input = File.OpenRead(item.Source))
                        using (var output = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        {
                            int count;
                            while ((count = input.Read(buffer,0,buffer.Length)) != 0)
                            {
                                token.ThrowIfCancellationRequested();
                                copied+=count;
                                if(copied>length)throw new IOException("Source grew during copy.");
                                hash.AppendData(buffer,0,count);
                                output.Write(buffer,0,count);
                            }
                            output.Flush(true);
                        }
                        byte[] expected=hash.GetHashAndReset();
                        using(var verification=File.OpenRead(temporary)){
                            int count;
                            while((count=verification.Read(buffer,0,buffer.Length))!=0){
                                token.ThrowIfCancellationRequested();
                                hash.AppendData(buffer,0,count);
                            }
                            if(verification.Length!=length||!expected.AsSpan().SequenceEqual(hash.GetHashAndReset()))
                                throw new IOException("Copied bytes failed SHA-256 verification.");
                        }
                        source.Refresh();
                        if(copied!=length||!source.Exists||source.Length!=length||source.LastWriteTimeUtc!=modified)
                            throw new IOException("Source changed during copy; create a new plan.");
                        File.SetLastWriteTimeUtc(temporary,modified);
                        token.ThrowIfCancellationRequested();
                        RejectLinkedParents(item.Destination);
                        File.Move(temporary,item.Destination,overwrite:false);
                        result = new(item,true,null);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    { result = new(item,false,ex.Message); }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
                results.Add(result); progress?.Report(result);
            }
            return (IReadOnlyList<OrganizeResult>)results;
        },token);
    }

    public static Task<List<List<LibraryBook>>> FindExactDuplicatesAsync(IEnumerable<LibraryBook> books,
        CancellationToken token = default)
    {
        var snapshot = books.DistinctBy(b=>b.Path).ToArray();
        return Task.Run(() =>
        {
            var sizes = new Dictionary<long,List<LibraryBook>>();
            foreach (var book in snapshot)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var file = new FileInfo(book.Path);
                    if (!file.Exists) continue;
                    if (!sizes.TryGetValue(file.Length,out var group)) sizes[file.Length] = group = new();
                    group.Add(book);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            var hashes = new Dictionary<string,List<LibraryBook>>();
            foreach (var group in sizes.Values.Where(g=>g.Count > 1))
                foreach (var book in group)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var stream = File.OpenRead(book.Path);
                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        byte[] buffer = new byte[128*1024]; int count;
                        while ((count=stream.Read(buffer,0,buffer.Length)) != 0)
                        { token.ThrowIfCancellationRequested(); hash.AppendData(buffer,0,count); }
                        string key = Convert.ToHexString(hash.GetHashAndReset());
                        if (!hashes.TryGetValue(key,out var same)) hashes[key] = same = new();
                        same.Add(book);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            return hashes.Values.Where(g=>g.Count>1).ToList();
        },token);
    }
}
