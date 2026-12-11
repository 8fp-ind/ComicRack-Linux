using System.Xml;
using System.Globalization;
using System.Numerics;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record LegacyOrganizerTemplate(string Name,string? Template,string? Error)
{
    public LegacyOrganizerFilter? Filter {get;init;}
    public OrganizerFormatting? Formatting {get;init;}
    public bool InPlace {get;init;}
    public override string ToString()=>Name+(Error==null?(InPlace?" (in-place naming)":""):" (unsupported)");
}

public sealed record LegacyOrganizerRule(string Field,string Operator,string Value)
{
    internal void Validate(){
        if(!MetadataFields.IsArchiveField(Field)||Operator is not ("is" or "is not" or "contains" or "does not contain" or "greater than" or "less than")||Value==null||Value.Length>4096)
            throw new InvalidDataException("Unsupported Organizer exclusion rule.");
        if(Field is ("Manga" or "BlackAndWhite")&&Operator is not ("is" or "is not"))
            throw new InvalidDataException("Yes/no exclusion requires equality.");
    }
    public bool Matches(LibraryBook book){
        string actual=book.Field(Field)??"";
        if(actual.Length==0&&Field is ("Year" or "Volume" or "Month" or "Day" or "Count" or "AlternateCount"))actual="-1";
        if(actual.Length==0&&Field is ("Manga" or "BlackAndWhite"))actual="Unknown";
        int order;
        if(BigInteger.TryParse(actual,NumberStyles.Integer,CultureInfo.InvariantCulture,out var a)&&BigInteger.TryParse(Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out var b))order=a.CompareTo(b);
        else order=string.CompareOrdinal(actual,Value);
        return Operator switch{
            "is"=>actual==Value,"is not"=>actual!=Value,"contains"=>actual.Contains(Value,StringComparison.Ordinal),
            "does not contain"=>!actual.Contains(Value,StringComparison.Ordinal),"greater than"=>order>0,"less than"=>order<0,
            _=>throw new InvalidDataException("Unsupported exclusion operator.")
        };
    }
}
public sealed record LegacyOrganizerFilter(string Mode,string Operator,LegacyOrganizerRule[] Rules)
{
    public void Validate(){
        if(Mode is not ("Only" or "Do not")||Operator is not ("Any" or "All")||Rules==null||Rules.Length>256)
            throw new InvalidDataException("Invalid Organizer exclusion filter.");
        foreach(var rule in Rules){if(rule==null)throw new InvalidDataException("Invalid exclusion rule.");rule.Validate();}
    }
    public bool Includes(LibraryBook book){
        if(Rules.Length==0)return true;
        bool matched=Operator=="Any"?Rules.Any(r=>r.Matches(book)):Rules.All(r=>r.Matches(book));
        return Mode=="Only"?matched:!matched;
    }
    public override string ToString()=>Mode+" organize comics matching "+Operator.ToLowerInvariant()+" of "+Rules.Length+" metadata rules";
}

/// <summary>Read original Library Organizer XML naming patterns and supported metadata filters. Never execute source profiles or file operations.</summary>
public static class LegacyOrganizerImport
{
    private static readonly Dictionary<string,string> Fields=new(StringComparer.Ordinal){
        ["series"]="Series",["number"]="Number",["count"]="Count",["year"]="Year",["volume"]="Volume",
        ["title"]="Title",["publisher"]="Publisher",["imprint"]="Imprint",["format"]="Format",
        ["altSeries"]="AlternateSeries",["altNumber"]="AlternateNumber",["altCount"]="AlternateCount",
        ["ageRating"]="AgeRating",["writer"]="Writer",["tags"]="Tags",["genre"]="Genre",["characters"]="Characters",
        ["teams"]="Teams",["scaninfo"]="ScanInformation",["colorist"]="Colorist",["coverartist"]="CoverArtist",
        ["editor"]="Editor",["inker"]="Inker",["letterer"]="Letterer",["locations"]="Locations",
        ["penciller"]="Penciller",["storyarc"]="StoryArc",["seriesgroup"]="SeriesGroup",
        ["maincharacter"]="MainCharacterOrTeam",["Day"]="Day",["month#"]="Month",["month"]="MonthName",["startyear"]="StartYear",["EndYear"]="EndYear",["startmonth"]="StartMonthName",["startmonth#"]="StartMonth",["EndMonth"]="EndMonthName",["EndMonth#"]="EndMonth",["firstissuenumber"]="FirstIssueNumber",["lastissuenumber"]="LastIssueNumber",["CommunityRating"]="CommunityRating",["Rating"]="Rating",["seriesComplete"]="SeriesComplete"
    };
    private static readonly Regex Token=new(@"\{([^{}<>]*)<([?!]?[A-Za-z#]+)([0-9]*|(?:\([^{}/\\()]*\))+)>([^{}<>]*)\}",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private static readonly HashSet<string> ShadowFields=new(StringComparer.Ordinal){"Series","Number","Count","Year","Volume","Title","Format"};
    private static string Translate(string text,IReadOnlyDictionary<string,string> emptyDefaults)
    {
        string remaining=Token.Replace(text,"");
        if(remaining.IndexOfAny(new[]{'{','}','<','>'})>=0)
            throw new NotSupportedException("Conditional, nested or malformed legacy naming token.");
        return Token.Replace(text,m=>{
            string prefix=m.Groups[1].Value,name=m.Groups[2].Value,args=m.Groups[3].Value,suffix=m.Groups[4].Value;
            string condition="";
            if(name.StartsWith('?')||name.StartsWith('!')){condition=name[..1];name=name[1..];}
            if(prefix.Contains('|')||suffix.Contains('|'))throw new NotSupportedException("Literal pipes in legacy affixes are unsupported.");
            string field;
            if(name=="counter"){
                if(condition.Length>0)throw new NotSupportedException("Conditional counters are unsupported.");
                var parameters=Regex.Matches(args,@"\(([^()]*)\)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)).Select(x=>x.Groups[1].Value).ToArray();
                if(parameters.Length!=3)throw new NotSupportedException("Counter requires three arguments.");
                if(parameters[2].Length==0)parameters[2]="0";
                field="Counter("+string.Join(",",parameters)+")";args="";
            }else if(name is "AddedDate" or "ReleasedDate"){
                if(condition.Length>0)throw new NotSupportedException("Conditional date formats are unsupported.");
                var parameters=Regex.Matches(args,@"\(([^()]*)\)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)).Select(x=>x.Groups[1].Value).ToArray();
                if(parameters.Length>1||parameters.Any(p=>p.Contains('|')||p.Contains(',')))throw new NotSupportedException("Invalid date format.");
                field="DateFormat("+(name=="AddedDate"?"AddedTime":"ReleasedTime")+","+(parameters.FirstOrDefault()??"yyyy-MM-dd")+")";args="";
            }else if(name=="read"||name is "manga" or "blackandwhite" or "BlackAndWhite" or "seriesComplete"){
                if(condition.Length>0)throw new NotSupportedException("Nested status conditions are unsupported.");
                var parameters=Regex.Matches(args,@"\(([^()]*)\)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)).Select(x=>x.Groups[1].Value).ToArray();
                if(name=="read"){
                    if(parameters.Length!=3||parameters[1] is not ("=" or "<" or ">"))throw new NotSupportedException("Invalid read status comparison.");
                    if(parameters[0].IndexOfAny(new[]{',','|','{','}'})>=0)throw new NotSupportedException("Unsupported read status text.");
                    field="ReadStatus("+(parameters[1]=="="?"eq":parameters[1]==">"?"gt":"lt")+","+parameters[2]+","+parameters[0]+")";
                }else if(parameters.Length>0){
                    if(parameters.Length>2||parameters[0].IndexOfAny(new[]{',','|','{','}'})>=0)throw new NotSupportedException("Unsupported yes/no arguments.");
                    field="YesNoStatus("+(name=="manga"?"Manga":name=="seriesComplete"?"SeriesComplete":"BlackAndWhite")+","+(parameters.Length==2&&parameters[1]=="!"?"no":"yes")+","+parameters[0]+")";
                }else field=name=="manga"?"Manga":name=="seriesComplete"?"SeriesComplete":"BlackAndWhite";
                args="";
            }else if(name=="first"&&args.StartsWith('(')&&args.EndsWith(')')){
                string requested=args[1..^1].Replace(" ","");
                if(requested.StartsWith("Shadow",StringComparison.Ordinal))requested=requested[6..];
                string? canonical=MetadataFields.All.FirstOrDefault(x=>MetadataFields.IsArchiveField(x)&&x.Equals(requested,StringComparison.OrdinalIgnoreCase));
                if(canonical==null&&requested=="FileName")canonical="FileName";
                if(canonical==null)throw new NotSupportedException("Unsupported first-letter field: "+requested);
                field="FirstLetter("+canonical+")";args="";
            }else if(name=="Custom"&&args.StartsWith('(')&&args.EndsWith(')')){
                field="Custom"+args;args="";
            }else if(!Fields.TryGetValue(name,out field!))
                throw new NotSupportedException("Unsupported legacy naming token: "+name);
            if(condition.Length==0&&LegacyDataOperations.Multi.Contains(field)&&args.StartsWith('(')){
                var parameters=Regex.Matches(args,@"\(([^()]*)\)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)).Select(x=>x.Groups[1].Value).ToArray();
                if(parameters.Length!=2||parameters[1] is not ("issue" or "series")||parameters[0].Contains('|'))throw new NotSupportedException("Unsupported multiple-value arguments.");
                field="MultiValue("+field+","+parameters[1]+","+parameters[0]+")";args="";
            }
            if(condition.Length>0){
                if(name is "Custom" or "first")throw new NotSupportedException("Conditional custom/first-letter fields are unsupported.");
                string comparison="";
                if(args.Length>0){
                    if(!args.StartsWith('(')||!args.EndsWith(')')||args.Contains('|'))
                        throw new NotSupportedException("Unsupported naming condition.");
                    string operand=args[1..^1];
                    if(operand.StartsWith('!')){
                        operand=operand[1..];
                        if(operand.Length==0||operand.Length>256)throw new NotSupportedException("Invalid legacy regex condition.");
                        _=new Regex(operand,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
                        condition+="~";
                    }
                    comparison="="+operand;
                }else if(condition=="?")throw new NotSupportedException("Equality condition needs a value.");
                return "{"+condition+field+comparison+"|"+prefix+"|"+suffix+"}";
            }
            string defaultKey=field=="MonthName"?"Month":field.StartsWith("FirstLetter(",StringComparison.Ordinal)?"FirstLetter":ShadowFields.Contains(field)?"Shadow"+field:field;
            string fallback="";
            if(emptyDefaults.TryGetValue(defaultKey,out var defaultValue)||emptyDefaults.TryGetValue(field,out defaultValue)){
                if(defaultValue.IndexOfAny(new[]{'{','}','|','/','\\'})>=0)
                    throw new NotSupportedException("Unsupported characters in empty-field default: "+defaultKey);
                if(defaultValue.Length>0)fallback="|"+defaultValue;
            }
            if(args.Length>0){
                if(!int.TryParse(args,out int pad)||pad<0||pad>8||
                    field is not ("Number" or "AlternateNumber" or "Volume" or "Count" or "AlternateCount" or "Year" or "Month" or "Day" or "StartYear" or "EndYear" or "StartMonth" or "EndMonth" or "FirstIssueNumber" or "LastIssueNumber"))
                    throw new NotSupportedException("Unsupported naming token arguments: "+name+args);
                // Preserve the legacy decimal-padding syntax separately from native integer-only padding.
                // Fixed positive padding is retained in existing templates for compatibility with prior imports.
                if(pad==0)field="AutoPad("+field+")";
                else field+=":"+new string('0',pad);
            }
            return "{"+field+"|"+prefix+"|"+suffix+fallback+"}";
        });
    }
    private static LegacyOrganizerFilter? ReadFilter(XElement node)
    {
        var exclusions=node.Element("ExcludeRules");
        if(exclusions==null||!exclusions.HasElements)return null;
        var rules=new List<LegacyOrganizerRule>();
        foreach(var child in exclusions.Elements()){
            if(child.Name!="ExcludeRule")throw new NotSupportedException("Unknown Organizer exclusion XML element.");
            string field=(string?)child.Attribute("Field")??"";
            field=field switch{"Language"=>"LanguageISO",_=>field.Replace(" ","")};
            // Only fields represented by native archive metadata are supported; Windows paths and derived values are not portable.
            string? canonical=MetadataFields.All.FirstOrDefault(f=>string.Equals(f,field,StringComparison.OrdinalIgnoreCase));
            if(canonical==null||!MetadataFields.IsArchiveField(canonical))throw new NotSupportedException("Unsupported exclusion field: "+field);
            string op=(string?)child.Attribute("Operator")??"";
            string value=(string?)child.Attribute("Value")??throw new InvalidDataException("Missing exclusion value.");
            if(canonical=="Manga"&&value=="Yes (Right to Left)")value="YesAndRightToLeft";
            rules.Add(new(canonical,op,value));
        }
        var filter=new LegacyOrganizerFilter((string?)exclusions.Attribute("ExcludeMode")??"Do not",(string?)exclusions.Attribute("Operator")??"Any",rules.ToArray());
        filter.Validate();return filter;
    }
    public static IReadOnlyList<LegacyOrganizerTemplate> Import(string path)
    {
        using var file=File.OpenRead(path);
        if(file.Length>4*1024*1024)throw new InvalidDataException("Organizer profile file exceeds size limit.");
        using var reader=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4*1024*1024});
        var root=XDocument.Load(reader).Root??throw new InvalidDataException("Empty Organizer profile.");
        if(root.Name.Namespace!=XNamespace.None)throw new InvalidDataException("Unexpected Organizer XML namespace.");
        XElement[] nodes=root.Name.LocalName switch{
            "Profile" or "Setting"=>new[]{root},
            "Profiles"=>root.Elements("Profile").ToArray(),
            "Settings"=>root.Elements("Setting").ToArray(),
            _=>throw new InvalidDataException("Expected original Library Organizer Profile or Profiles XML.")
        };
        if(nodes.Length==0||nodes.Length>256)throw new InvalidDataException("Invalid Organizer profile count.");
        var result=new List<LegacyOrganizerTemplate>();
        foreach(var node in nodes){
            string name=(string?)node.Attribute("Name")??"Unnamed profile";
            try{
                bool Flag(string key,bool fallback){
                    var item=node.Element(key);
                    if(item==null)return fallback;
                    if(!bool.TryParse(item.Value,out bool value))throw new InvalidDataException("Invalid "+key);
                    return value;
                }
                bool inPlace=!Flag("UseFolder",true);
                string folder=inPlace?"":(node.Element("FolderTemplate")?.Value??"").Trim().Trim('\\').Replace('\\','/');
                string fileName=Flag("UseFileName",true)?(node.Element("FileTemplate")?.Value??"").Trim():"{FileName}";
                if(fileName.Length==0||fileName.Contains('/')||fileName.Contains('\\'))
                    throw new NotSupportedException("Missing or invalid filename template.");
                var defaults=new Dictionary<string,string>(StringComparer.Ordinal);
                foreach(var item in node.Element("EmptyData")?.Elements("Item")??Enumerable.Empty<XElement>()){
                    string key=(string?)item.Attribute("Name")??throw new InvalidDataException("Missing default field name.");
                    string value=(string?)item.Attribute("Value")??throw new InvalidDataException("Missing default value.");
                    if(!defaults.TryAdd(key,value))throw new InvalidDataException("Duplicate default field: "+key);
                }
                string translatedFile=fileName=="{FileName}"&&!Flag("UseFileName",true)?fileName:Translate(fileName,defaults);
                string template=(folder.Length==0?"":Translate(folder,defaults)+"/")+translatedFile;
                OrganizerFormatting? formatting=null;
                if(node.Element("IllegalCharacters")!=null||node.Element("Months")!=null||node.Element("EmptyFolder")!=null||node.Element("ReplaceMultipleSpaces")!=null||Flag("FailEmptyValues",false)){
                    var replacements=new Dictionary<string,string>(StringComparer.Ordinal);
                    foreach(var item in node.Element("IllegalCharacters")?.Elements("Item")??Enumerable.Empty<XElement>()){
                        string key=(string?)item.Attribute("Name")??throw new InvalidDataException("Missing replacement key.");
                        if(!replacements.TryAdd(key,(string?)item.Attribute("Value")??""))throw new InvalidDataException("Duplicate replacement.");
                    }
                    var months=new Dictionary<int,string>();
                    foreach(var item in node.Element("Months")?.Elements("Item")??Enumerable.Empty<XElement>()){
                        if(!int.TryParse((string?)item.Attribute("Name"),out int month)||!months.TryAdd(month,(string?)item.Attribute("Value")??""))
                            throw new InvalidDataException("Invalid or duplicate month.");
                    }
                    var required=new List<string>();
                    if(Flag("FailEmptyValues",false))foreach(var item in node.Element("FailedFields")?.Elements("Item")??Enumerable.Empty<XElement>()){
                        string field=item.Value.Trim();
                        if(field.StartsWith("Shadow",StringComparison.Ordinal))field=field[6..];
                        if(!MetadataFields.All.Contains(field)||field==CustomMetadata.Field)
                            throw new NotSupportedException("Unsupported required field: "+field);
                        if(!required.Contains(field))required.Add(field);
                    }
                    formatting=new OrganizerFormatting(node.Element("EmptyFolder")?.Value??"",Flag("ReplaceMultipleSpaces",true),replacements,months){RequiredFields=required.ToArray()};
                    formatting.Validate();
                }
                // Validate using the native path engine; no destination is chosen and no files are touched.
                _=LibraryOrganizer.BuildRelativePath(new LibraryBook{Path="/fixture/import.cbz"},template,formatting,validateOnly:true);
                result.Add(new LegacyOrganizerTemplate(name,template,null){Filter=ReadFilter(node),Formatting=formatting,InPlace=inPlace});
            }catch(Exception ex) when(ex is ArgumentException or NotSupportedException or InvalidDataException or RegexMatchTimeoutException or FormatException or OverflowException){
                result.Add(new(name,null,ex.Message));
            }
        }
        return result;
    }
}
