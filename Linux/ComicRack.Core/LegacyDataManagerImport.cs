using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

/// <summary>Import the XML dataMan.dat format without running any legacy Python code.</summary>
public sealed record LegacyDataPreferences(bool SortLists=false,bool IgnoreCaseForReplace=false,bool StopAfterFirstError=false);

public static class LegacyDataManagerImport
{
    public static LegacyDataPreferences ImportPreferences(string path)
    {
        using var stream=File.OpenRead(path);
        if(stream.Length>1024*1024)throw new InvalidDataException("Data Manager settings exceed size limit.");
        using var reader=new StreamReader(stream,detectEncodingFromByteOrderMarks:true);
        var settings=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        while(reader.ReadLine() is string line){
            line=line.Trim();if(line.Length==0||line.StartsWith('#')||line.StartsWith(';')||line.StartsWith('['))continue;
            int index=line.IndexOf('=');if(index<1)continue;
            string name=line[..index].Trim();
            if(name is not ("SortLists" or "CaseSensitive" or "BreakAfterFirstError")&&!new[]{"SortLists","CaseSensitive","BreakAfterFirstError"}.Contains(name,StringComparer.OrdinalIgnoreCase))continue;
            string value=line[(index+1)..].Trim();
            bool parsed=value.Equals("true",StringComparison.OrdinalIgnoreCase)||value=="1";
            if(!parsed&&!value.Equals("false",StringComparison.OrdinalIgnoreCase)&&value!="0")throw new InvalidDataException("Invalid Data Manager boolean: "+name);
            if(!settings.TryAdd(name,parsed))throw new InvalidDataException("Duplicate Data Manager setting: "+name);
        }
        if(settings.Count==0)throw new InvalidDataException("No supported Data Manager preferences found.");
        return new(settings.GetValueOrDefault("SortLists"),settings.GetValueOrDefault("CaseSensitive"),settings.GetValueOrDefault("BreakAfterFirstError"));
    }
    private static readonly HashSet<string> Numeric=new(StringComparer.Ordinal){"AlternateCount","CommunityRating","Count","Day","Month","PageCount","Volume","Year","PreferredFrontCover"};
    private static readonly HashSet<string> Multi=new(StringComparer.Ordinal){"Characters","Colorist","CoverArtist","Editor","Genre","Inker","Letterer","Locations","Penciller","Tags","Teams","Translator","Writer"};
    private static string Attr(XElement e,string name,string fallback="")=>(string?)e.Attribute(name)??fallback;
    public static DataRuleSet Import(string path)
    {
        using var stream=File.OpenRead(path);
        if(stream.Length>16*1024*1024)throw new InvalidDataException("Legacy profile exceeds size limit.");
        using var input=new StreamReader(stream,detectEncodingFromByteOrderMarks:true);
        string source=input.ReadToEnd();
        XElement root;
        if(source.TrimStart().StartsWith("<")&&!source.TrimStart().StartsWith("<Series.",StringComparison.Ordinal)&&!source.TrimStart().StartsWith("<Publisher.",StringComparison.Ordinal)&&!Regex.IsMatch(source.TrimStart(),@"^<[A-Za-z][A-Za-z0-9]*(\([^)]*\))?\.[A-Za-z]+:")){
            using var reader=XmlReader.Create(new StringReader(source),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16*1024*1024});
            root=XDocument.Load(reader).Root??throw new InvalidDataException("Empty legacy profile.");
        }else root=ParseText(source,Path.GetFileNameWithoutExtension(path));
        if(root.Name.Namespace!=XNamespace.None||root.Attribute("version")==null||
            !root.Elements().Any(e=>e.Name.LocalName is "group" or "ruleset"))
            throw new InvalidDataException("Expected original Data Manager XML or text profile.");
        int nodes=0;
        void Check(XElement e,int depth){
            if(depth>16||++nodes>5000)throw new InvalidDataException("Legacy profile exceeds nesting or node limit.");
            if(e.Name.Namespace!=XNamespace.None)throw new InvalidDataException("Unexpected namespace.");
        }
        DataRuleSet RuleSet(XElement e,int depth,bool optional=false){
            Check(e,depth);
            var mode=Attr(e,"rulesetmode","AND").ToUpperInvariant();
            if(mode is not ("AND" or "OR"))throw new InvalidDataException("Unknown ruleset mode.");
            var rule=new DataRuleSet{Name=Attr(e,"name","Ruleset"),MatchAny=mode=="OR"};
            foreach(var item in e.Elements()){
                Check(item,depth+1);
                if(item.Name=="rule")rule.Conditions.Add(Condition(item));
                else if(item.Name=="action")rule.Actions.Add(Action(item));
                else throw new NotSupportedException("Unknown legacy ruleset child: "+item.Name);
            }
            if(!optional&&rule.Actions.Count==0)throw new NotSupportedException("Legacy ruleset has no actions.");
            return rule;
        }
        DataRuleSet Container(XElement e,int depth,bool top)
        {
            Check(e,depth);
            var result=new DataRuleSet{Name=Attr(e,"name",top?Path.GetFileNameWithoutExtension(path):"Group"),Steps=new()};
            foreach(var child in e.Elements())
                if(child.Name.LocalName is not ("group" or "ruleset" or "filtersanddefaults" or "disabled" or "Disabled"))
                    throw new NotSupportedException("Unknown legacy container child: "+child.Name);
            // Original dmContainer executes groups first, then rulesets, regardless of XML interleaving.
            foreach(var group in e.Elements("group"))result.Steps.Add(Container(group,depth+1,false));
            foreach(var ruleset in e.Elements("ruleset"))result.Steps.Add(RuleSet(ruleset,depth+1));
            var defaults=e.Elements("filtersanddefaults").ToArray();
            if(defaults.Length>1||top&&defaults.Length!=0)throw new InvalidDataException("Invalid group defaults.");
            if(defaults.Length==1){
                var filter=RuleSet(defaults[0],depth+1,true);
                result.Conditions=filter.Conditions;result.MatchAny=filter.MatchAny;result.Actions=filter.Actions;
            }
            return result;
        }
        var profile=Container(root,0,true);
        profile.LegacySource=source;
        profile.Validate();
        return profile;
    }

    private static XElement ParseText(string source,string name)
    {
        var root=new XElement("collection",new XAttribute("version","1.24"),new XAttribute("name",name));
        var stack=new Stack<XElement>();stack.Push(root);
        string? pendingName=null;bool ended=false;int lines=0;
        XElement ParseRules(string text,string kind,string label)
        {
            bool any=text.StartsWith('|');if(any)text=text[1..];
            int split=text.IndexOf("=>",StringComparison.Ordinal);
            if(split<0)throw new InvalidDataException("Expected => between legacy conditions and actions.");
            var node=new XElement(kind,new XAttribute("name",label),new XAttribute("rulesetmode",any?"OR":"AND"));
            void Add(string part,string tag){
                if(string.IsNullOrWhiteSpace(part))return;
                foreach(string raw in part.Trim().Split("> <",StringSplitOptions.None)){
                    string item=raw.Trim().TrimStart('<').TrimEnd('>');
                    int dot=item.IndexOf('.'),colon=item.IndexOf(':');
                    if(dot<=0||colon<=dot+1)throw new InvalidDataException("Invalid legacy "+tag+": "+item);
                    node.Add(new XElement(tag,new XAttribute("field",item[..dot]),new XAttribute("modifier",item[(dot+1)..colon]),new XAttribute("value",item[(colon+1)..])));
                }
            }
            Add(text[..split],"rule");Add(text[(split+2)..],"action");return node;
        }
        using var reader=new StringReader(source);
        while(reader.ReadLine() is string line){
            if(++lines>10000)throw new InvalidDataException("Legacy text profile has too many lines.");
            line=line.Trim();if(line.Length==0)continue;
            if(line.StartsWith("#@ END_RULES")){if(stack.Count!=1||pendingName!=null)throw new InvalidDataException("Unclosed legacy group or rule.");ended=true;break;}
            if(line.StartsWith("#@ Invalid Ruleset"))throw new NotSupportedException("Legacy profile includes an invalid ruleset.");
            if(line.StartsWith("#@ GROUP ")){
                if(pendingName!=null||stack.Count>=16)throw new InvalidDataException("Invalid legacy group nesting.");
                var headers=line[3..].Split("@ ",StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).ToArray();
                var group=new XElement("group",new XAttribute("name",headers[0][6..].Trim()));
                foreach(var header in headers.Skip(1)){
                    if(header.StartsWith("FILTERSANDDEFAULTS "))group.Add(ParseRules(header["FILTERSANDDEFAULTS ".Length..].Trim(),"filtersanddefaults","Group defaults"));
                    else if(!header.StartsWith("COMMENT "))throw new NotSupportedException("Unknown legacy group header: "+header);
                }
                stack.Peek().Add(group);stack.Push(group);continue;
            }
            if(line.StartsWith("#@ END_GROUP")){if(stack.Count<=1||pendingName!=null)throw new InvalidDataException("Unexpected group end.");stack.Pop();continue;}
            if(line.StartsWith("#@ NAME ")){if(pendingName!=null)throw new InvalidDataException("Missing ruleset body.");pendingName=line[8..].Split("@ ",2,StringSplitOptions.None)[0].Trim();continue;}
            if(line.StartsWith("#"))continue;
            stack.Peek().Add(ParseRules(line,"ruleset",pendingName??"Imported rule "+lines));pendingName=null;
        }
        if(stack.Count!=1||pendingName!=null)throw new InvalidDataException("Unclosed legacy group or rule.");
        if(!ended&&root.Elements().Count()==0)throw new InvalidDataException("No legacy rules found.");
        return root;
    }

    private static (string Field,string Modifier,string Value,string? CustomName) Parameter(XElement e)
    {
        string field=Attr(e,"field"),modifier=Attr(e,"modifier"),value=Attr(e,"value");
        string? custom=LegacyDataOperations.CustomName(field);
        if(custom!=null)field=CustomMetadata.Field;
        if(!LegacyDataOperations.IsConditionField(field)||e.Attribute("value")==null||string.IsNullOrEmpty(modifier))
            throw new NotSupportedException("Unsupported legacy field or parameter: "+field);
        return(field,modifier,value,custom);
    }
    private static ComicRule Condition(XElement e)
    {
        var (field,modifier,value,custom)=Parameter(e);
        var rule=new ComicRule{Field=field,Value=value,LegacyModifier=modifier,CustomValueName=custom};
        rule.Validate();return rule;
    }
    private static MetadataAction Action(XElement e)
    {
        var (field,modifier,value,custom)=Parameter(e);
        var action=new MetadataAction{Field=field,Value=value,LegacyModifier=modifier,CustomValueName=custom};
        action.Validate();return action;
    }
}
