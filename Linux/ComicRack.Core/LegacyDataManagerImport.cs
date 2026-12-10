using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

/// <summary>Import the XML dataMan.dat format without running any legacy Python code.</summary>
public static class LegacyDataManagerImport
{
    private static readonly HashSet<string> Numeric=new(StringComparer.Ordinal){"AlternateCount","CommunityRating","Count","Day","Month","PageCount","Volume","Year","PreferredFrontCover"};
    private static readonly HashSet<string> Multi=new(StringComparer.Ordinal){"Characters","Colorist","CoverArtist","Editor","Genre","Inker","Letterer","Locations","Penciller","Tags","Teams","Translator","Writer"};
    private static string Attr(XElement e,string name,string fallback="")=>(string?)e.Attribute(name)??fallback;
    public static DataRuleSet Import(string path)
    {
        using var stream=File.OpenRead(path);
        if(stream.Length>16*1024*1024)throw new InvalidDataException("Legacy profile exceeds size limit.");
        using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16*1024*1024});
        var root=XDocument.Load(reader).Root??throw new InvalidDataException("Empty legacy profile.");
        if(root.Name.Namespace!=XNamespace.None||root.Attribute("version")==null||
            !root.Elements().Any(e=>e.Name.LocalName is "group" or "ruleset"))
            throw new InvalidDataException("Expected original Data Manager 2 XML profile. Legacy text files are not supported yet.");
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
        profile.LegacySource=root.ToString(SaveOptions.DisableFormatting);
        profile.Validate();
        return profile;
    }

    private static (string Field,string Modifier,string Value) Parameter(XElement e)
    {
        string field=Attr(e,"field"),modifier=Attr(e,"modifier"),value=Attr(e,"value");
        if(!MetadataFields.All.Contains(field)||e.Attribute("value")==null||string.IsNullOrEmpty(modifier))
            throw new NotSupportedException("Unsupported legacy field or parameter: "+field);
        return(field,modifier,value);
    }
    private static ComicRule Condition(XElement e)
    {
        var (field,modifier,value)=Parameter(e);
        var rule=new ComicRule{Field=field,Value=value,LegacyModifier=modifier};
        rule.Validate();return rule;
    }
    private static MetadataAction Action(XElement e)
    {
        var (field,modifier,value)=Parameter(e);
        var action=new MetadataAction{Field=field,Value=value,LegacyModifier=modifier};
        action.Validate();return action;
    }
}
