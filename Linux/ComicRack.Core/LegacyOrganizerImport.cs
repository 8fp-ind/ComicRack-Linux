using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record LegacyOrganizerTemplate(string Name,string? Template,string? Error)
{
    public override string ToString()=>Name+(Error==null?"":" (unsupported)");
}

/// <summary>Read original Library Organizer XML naming patterns only. Never execute source profiles or file operations.</summary>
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
        ["maincharacter"]="MainCharacterOrTeam",["Day"]="Day",["month#"]="Month",["CommunityRating"]="CommunityRating"
    };
    private static readonly Regex Token=new(@"\{([^{}<>]*)<([?!]?[A-Za-z#]+)([0-9]*|\([^{}<>/\\()]+\))>([^{}<>]*)\}",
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
            if(name=="Custom"&&args.StartsWith('(')&&args.EndsWith(')')){
                field="Custom"+args;args="";
            }else if(!Fields.TryGetValue(name,out field!))
                throw new NotSupportedException("Unsupported legacy naming token: "+name);
            if(condition.Length>0){
                if(name=="Custom")throw new NotSupportedException("Custom conditional fields are unsupported.");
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
            string defaultKey=ShadowFields.Contains(field)?"Shadow"+field:field;
            string fallback="";
            if(emptyDefaults.TryGetValue(defaultKey,out var defaultValue)||emptyDefaults.TryGetValue(field,out defaultValue)){
                if(defaultValue.IndexOfAny(new[]{'{','}','|','/','\\'})>=0)
                    throw new NotSupportedException("Unsupported characters in empty-field default: "+defaultKey);
                if(defaultValue.Length>0)fallback="|"+defaultValue;
            }
            if(args.Length>0){
                if(!int.TryParse(args,out int pad)||pad<1||pad>8||
                    field is not ("Number" or "AlternateNumber" or "Volume" or "Count" or "AlternateCount" or "Year" or "Month" or "Day"))
                    throw new NotSupportedException("Unsupported naming token arguments: "+name+args);
                field+=":"+new string('0',pad);
            }
            return "{"+field+"|"+prefix+"|"+suffix+fallback+"}";
        });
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
                if(!Flag("UseFolder",true))throw new NotSupportedException("Original in-place folder behavior is not supported.");
                string folder=(node.Element("FolderTemplate")?.Value??"").Trim().Trim('\\').Replace('\\','/');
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
                // Validate using the native path engine; no destination is chosen and no files are touched.
                _=LibraryOrganizer.BuildRelativePath(new LibraryBook{Path="/fixture/import.cbz"},template);
                result.Add(new(name,template,null));
            }catch(Exception ex) when(ex is ArgumentException or NotSupportedException or InvalidDataException or RegexMatchTimeoutException){
                result.Add(new(name,null,ex.Message));
            }
        }
        return result;
    }
}
