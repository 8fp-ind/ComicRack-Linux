using System.Text.RegularExpressions;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml;
using System.Xml.Linq;

namespace ComicRack.Linux.Core;

public sealed record ScriptCommand(string Path,string Method,string Name,string Hook,string Description)
{
    public bool Supported=>Hook is "Books" or "Library" or "Editor" or "CreateBookList" or "NewBooks" or "Startup" or "Shutdown" or "ConfigScript" or "BookOpened" or "NetSearch" or "ComicInfoHtml" or "QuickOpenHtml" or "ParseComicPath" or "ReaderResized" or "ComicInfoUI" or "QuickOpenUI" or "DrawThumbnailOverlay";
    public bool IsEvent=>Hook is "Startup" or "Shutdown" or "BookOpened" or "ReaderResized";
    public bool DefaultEnabled {get;init;}=true;
    public string? DefinitionPath {get;init;}
    public int ParameterCount {get;init;}=2;
    public override string ToString()=>Name+" — "+Hook+(Supported?"":" [unsupported]");
}
public static class PluginCatalog
{
    public static readonly string[] SourceHooks=["Books","Library","Editor","CreateBookList","NewBooks","Startup","Shutdown","ConfigScript","BookOpened","NetSearch","ComicInfoHtml","QuickOpenHtml","ParseComicPath","ReaderResized","ComicInfoUI","QuickOpenUI","DrawThumbnailOverlay"];
    public static bool IsCompiledCandidate(string path)
    {
        try{
            var info=new FileInfo(path);
            if(!info.Exists||info.LinkTarget!=null||info.Length>64L*1024*1024)return false;
            using var input=File.OpenRead(path);using var pe=new PEReader(input);
            if(!pe.HasMetadata)return false;
            var metadata=pe.GetMetadataReader();
            return metadata.IsAssembly&&metadata.AssemblyReferences.Any(handle=>{
                var name=metadata.GetString(metadata.GetAssemblyReference(handle).Name);
                return name is "ComicRack.Plugins" or "ComicRack.Linux";
            })&&metadata.TypeReferences.Any(handle=>{
                var type=metadata.GetTypeReference(handle);
                return metadata.GetString(type.Name)=="DotNetPlugin"&&metadata.GetString(type.Namespace)=="cYo.Projects.ComicRack.Plugins";
            });
        }catch(BadImageFormatException){return false;}catch(IOException){return false;}
    }
    private static readonly Regex Annotation=new(@"^\s*#\s*@([A-Za-z][\w_]*)\s+(.+)$",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private static readonly Regex Function=new(@"^def\s+([A-Za-z_][\w_]*)\s*\(",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    public static IReadOnlyList<ScriptCommand> Discover(string path)
    {
        if(path.EndsWith(".xml",StringComparison.OrdinalIgnoreCase))return DiscoverXml(path);
        path=Path.GetFullPath(path);
        if(!path.EndsWith(".py",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Select a Python script.");
        if(new FileInfo(path).Length>4*1024*1024)throw new InvalidDataException("Script exceeds discovery limit.");
        var output=new List<ScriptCommand>();var fields=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var line in File.ReadLines(path)){
            var match=Annotation.Match(line);
            if(match.Success){fields[match.Groups[1].Value]=match.Groups[2].Value.Trim();continue;}
            var function=Function.Match(line);
            if(function.Success){
                if(fields.TryGetValue("Hook",out var hook)){
                    string method=function.Groups[1].Value;
                    foreach(string h in hook.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Distinct())
                        output.Add(new(path,method,fields.GetValueOrDefault("Name",method),h,fields.GetValueOrDefault("Description","")){DefaultEnabled=!fields.GetValueOrDefault("Enabled","true").Equals("false",StringComparison.OrdinalIgnoreCase),ParameterCount=int.TryParse(fields.GetValueOrDefault("PCount"),out int count)?Math.Clamp(count,0,2):2});
                }
                fields.Clear();
            }else if(line.Trim().Length>0&&!line.TrimStart().StartsWith('#'))fields.Clear();
        }
        return output;
    }
    public static IReadOnlyList<ScriptCommand> DiscoverXml(string path)
    {
        path=Path.GetFullPath(path);
        if(new FileInfo(path).Length>4*1024*1024)throw new InvalidDataException("XML command definition exceeds limit.");
        using var reader=XmlReader.Create(path,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4*1024*1024});
        var root=XDocument.Load(reader).Root;
        if(root?.Name!="ArrayOfCommand")return [];
        var xsi=XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance");
        var commands=new List<ScriptCommand>();
        var folder=Path.GetDirectoryName(path)!;
        foreach(var node in root.Elements("Command")){
            if(commands.Count>=1000)throw new InvalidDataException("Too many XML commands.");
            if((string?)node.Attribute(xsi+"type")!="PythonCommand")continue;
            string relative=((string?)node.Element("ScriptFile")??"").Replace('\\','/');
            string method=(string?)node.Element("Method")??"";
            if(relative.Length==0||Path.IsPathRooted(relative)||relative.Contains(':')||relative.Split('/').Any(p=>p is "" or "." or "..")||
                !Regex.IsMatch(method,@"^[A-Za-z_][A-Za-z0-9_]*$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)))
                throw new InvalidDataException("Invalid or escaping XML command path or method.");
            string script=Path.Combine(folder,relative);
            var info=new FileInfo(script);
            for(DirectoryInfo? parent=info.Directory;parent!=null&&parent.FullName!=folder;parent=parent.Parent)
                if(parent.LinkTarget!=null)throw new InvalidDataException("Symlinked XML command path.");
            if(!info.Exists||info.LinkTarget!=null||!script.EndsWith(".py",StringComparison.OrdinalIgnoreCase)||info.Length>4*1024*1024)
                throw new InvalidDataException("XML command script unavailable.");
            if(!File.ReadLines(script).Any(line=>Function.Match(line) is {Success:true} m&&m.Groups[1].Value==method))
                throw new InvalidDataException("XML command method not found: "+method);
            foreach(string hook in ((string?)node.Attribute("Hook")??"").Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Distinct())
                commands.Add(new(script,method,(string?)node.Element("Name")??method,hook,(string?)node.Element("Description")??""){
                    DefinitionPath=path,DefaultEnabled=!string.Equals((string?)node.Attribute("Enabled"),"false",StringComparison.OrdinalIgnoreCase),
                    ParameterCount=int.TryParse((string?)node.Attribute("PCount")??(string?)node.Element("PCount"),out int n)?Math.Clamp(n,0,2):2});
        }
        return commands;
    }
}
public sealed record ScriptBook(Guid Id,string Path,Dictionary<string,string?> Fields,bool Read=false,int LastPage=0,long? FileSize=null,Dictionary<string,string?>? Proposed=null,int? FurthestPageRead=null,int? OpenedCount=null,int BookmarkCount=0,bool? RecordedOpen=null);
public sealed record ScriptInput(string ScriptPath,string Method,List<ScriptBook> Books,string Hook="Books",string ParameterA="",string ParameterB="",bool UserClosing=true,int ResultLimit=25,int ReaderWidth=0,int ReaderHeight=0,bool TwoPageDisplay=false,int OverlayWidth=160,int OverlayHeight=240,int OverlayFlags=0,string? DefinitionPath=null,string[]? LibraryPaths=null);
public sealed record ScriptSearchLink(string Name,string Url);
public sealed record PluginPanelRow(string Kind,string Label,string Value);
public sealed record PluginOverlayRect(int X,int Y,int Width,int Height);
public sealed record PluginOverlayMark(string Kind,int X,int Y,int Width,int Height,string Color,string Text="",int FontSize=12);
public sealed record PluginOverlayResult(Guid BookId,List<PluginOverlayMark> Marks);
public static class PluginVisuals
{
    public static IReadOnlyList<PluginPanelRow> ValidatePanel(IEnumerable<PluginPanelRow> rows)
    {
        var result=rows.Take(201).ToArray();
        if(result.Length>200||result.Any(r=>r==null||r.Kind is not ("Heading" or "Text" or "Field" or "Link")||r.Label==null||r.Value==null||r.Label.Length>512||r.Value.Length>8192||
            r.Kind=="Link"&&(!Uri.TryCreate(r.Value,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https"))))
            throw new InvalidDataException("Invalid native plugin panel.");
        return result;
    }
    public static IReadOnlyList<PluginOverlayResult> ValidateOverlay(ScriptInput request,IEnumerable<PluginOverlayResult> rows)
    {
        if(request.OverlayWidth is <1 or >1024||request.OverlayHeight is <1 or >1024)throw new InvalidDataException("Invalid overlay dimensions.");
        var ids=request.Books.Select(b=>b.Id).ToHashSet();
        var result=rows.Take(ids.Count+1).ToArray();
        if(result.Length!=ids.Count||result.Select(r=>r.BookId).Distinct().Count()!=ids.Count||result.Any(r=>!ids.Contains(r.BookId)||r.Marks==null||r.Marks.Count>100))
            throw new InvalidDataException("Invalid overlay record set.");
        foreach(var mark in result.SelectMany(r=>r.Marks))
            if(mark==null||mark.Kind is not ("FillRectangle" or "DrawRectangle" or "DrawText")||
                mark.X<0||mark.Y<0||mark.X>=request.OverlayWidth||mark.Y>=request.OverlayHeight||
                mark.Width<0||mark.Height<0||(long)mark.X+mark.Width>request.OverlayWidth||(long)mark.Y+mark.Height>request.OverlayHeight||
                mark.Color==null||!Regex.IsMatch(mark.Color,@"^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100))||
                mark.Text==null||mark.Text.Length>256||mark.FontSize is <6 or >64)
                throw new InvalidDataException("Invalid native overlay drawing command.");
        return result;
    }
}
