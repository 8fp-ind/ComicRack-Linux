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
public static class ScriptPlans
{
    public static ScriptInput Snapshot(ScriptCommand command,IEnumerable<LibraryBook> books)
    {
        if(!command.Supported)throw new NotSupportedException("Unsupported plugin hook.");
        var targets=books.DistinctBy(b=>b.Id).ToArray();
        if((targets.Length==0&&command.Hook is not ("Startup" or "Shutdown" or "ConfigScript" or "NetSearch" or "ReaderResized" or "NewBooks"))||(command.Hook is "Editor" or "BookOpened")&&targets.Length!=1)throw new ArgumentException("Invalid script scope.");
        return new(command.Path,command.Method,targets.Select(b=>new ScriptBook(b.Id,b.Path,
            MetadataFields.All.ToDictionary(k=>k,k=>b.Field(k)),b.Read,b.LastPage,b.ScannedLength??b.ImportedFileSize,command.Hook=="ParseComicPath"?ProposedFields(b.Path):null,b.FurthestPageRead,b.OpenedCount,b.Bookmarks.Count,b.HasRecordedOpen)).ToList(),command.Hook,DefinitionPath:command.DefinitionPath);
    }
    private static Dictionary<string,string?> ProposedFields(string path)
    {
        var proposed=cYo.Projects.ComicRack.Engine.ComicNameInfo.FromFilePath(path);
        return new(){{"Series",proposed.Series},{"Title",proposed.Title},{"Number",proposed.Number},{"Format",proposed.Format},
            {"Volume",proposed.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture)},{"Count",proposed.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)},{"Year",proposed.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)},{"CoverCount",proposed.CoverCount.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
    }
    public static IReadOnlyList<Guid> ValidateList(ScriptInput request,IEnumerable<Guid> ids,IEnumerable<LibraryBook> current)
    {
        if(request.Hook!="CreateBookList")throw new ArgumentException("Not a list command.");
        var original=request.Books.Select(b=>b.Id).ToHashSet();
        var available=current.Select(b=>b.Id).ToHashSet();
        var result=ids.Take(original.Count+1).ToArray();
        if(result.Length>original.Count||result.Distinct().Count()!=result.Length||result.Any(id=>!original.Contains(id)||!available.Contains(id)))
            throw new InvalidDataException("Script list returned duplicate, unknown or missing records.");
        return result;
    }
    public static IReadOnlyList<LibraryBook> PreviewNewBooks(ScriptInput input,IEnumerable<ScriptBook> result,IEnumerable<LibraryBook> current)
    {
        if(input.Hook!="NewBooks")throw new ArgumentException("Not a new-books hook.");
        var known=input.Books.Select(b=>b.Id).ToHashSet();
        var rows=result.ToArray();
        if(rows.Select(b=>b.Id).Distinct().Count()!=rows.Length||known.Any(id=>!rows.Any(b=>b.Id==id)))throw new InvalidDataException("Missing or duplicate script records.");
        var added=rows.Where(b=>!known.Contains(b.Id)).Take(102).ToArray();
        if(added.Length>101)throw new InvalidDataException("Script created too many fileless records.");
        var ids=current.Select(b=>b.Id).ToHashSet();
        var paths=current.Select(b=>b.Path).ToHashSet(StringComparer.Ordinal);
        var books=new List<LibraryBook>();
        foreach(var row in added){
            if(row.Id==Guid.Empty||!ids.Add(row.Id)||row.Path!="unlinked:"+row.Id||!paths.Add(row.Path)||row.Read||row.LastPage!=0||row.FileSize!=null||row.FurthestPageRead!=null||row.OpenedCount!=null||row.BookmarkCount!=0||row.RecordedOpen==true||row.Fields==null||!row.Fields.Keys.ToHashSet().SetEquals(MetadataFields.All))throw new InvalidDataException("Invalid new fileless record.");
            var book=new LibraryBook{Id=row.Id,Path=row.Path};
            book.ApplyFields(MetadataFields.Validate(row.Fields.Where(p=>p.Value!=null).ToDictionary(p=>p.Key,p=>p.Value)),true);
            if(string.IsNullOrWhiteSpace(book.Series))throw new InvalidDataException("New record requires a series.");
            books.Add(book);
        }
        return books;
    }
    public static (int Updated,int Skipped,int Created) CommitNewBooks(LocalLibrary library,IReadOnlyList<DataPlan> plans,IReadOnlyList<LibraryBook> created,Action persist)
    {
        if(created.Any(b=>library.Books.Any(x=>x.Id==b.Id||x.Path==b.Path)))throw new InvalidOperationException("New record identity is no longer available.");
        bool appended=false;
        void SaveWithNew(){
            library.Books.AddRange(created);appended=true;
            try{persist();}catch{foreach(var book in created)library.Books.Remove(book);appended=false;throw;}
        }
        var result=DataManager.CommitBatch(library,plans,SaveWithNew);
        if(!appended&&created.Count>0)SaveWithNew();
        return(result.Updated,result.Skipped,created.Count);
    }
    public static IReadOnlyList<DataPlan> Preview(ScriptInput input,IEnumerable<ScriptBook> result,IEnumerable<LibraryBook> books)
    {
        var original=input.Books.ToDictionary(b=>b.Id);
        var current=books.ToDictionary(b=>b.Id);
        var output=result.ToArray();
        if(output.Length!=original.Count||output.Select(b=>b.Id).Distinct().Count()!=original.Count)throw new InvalidDataException("Unexpected script result records.");
        var plans=new List<DataPlan>();
        foreach(var changed in output){
            if(!original.TryGetValue(changed.Id,out var before)||!current.TryGetValue(changed.Id,out var book)||changed.Path!=before.Path||book.Path!=before.Path)
                throw new InvalidDataException("Script changed record identity or path.");
            if(changed.Read!=before.Read||changed.LastPage!=before.LastPage||changed.FileSize!=before.FileSize||changed.FurthestPageRead!=before.FurthestPageRead||changed.OpenedCount!=before.OpenedCount||changed.BookmarkCount!=before.BookmarkCount||changed.RecordedOpen!=before.RecordedOpen||!changed.Fields.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(before.Fields.Keys))
                throw new InvalidDataException("Script altered unsupported reading state or metadata schema.");
            var updates=MetadataFields.Validate(changed.Fields.Where(x=>!before.Fields.TryGetValue(x.Key,out var old)||x.Value!=old).ToDictionary(x=>x.Key,x=>x.Value));
            var changes=new List<FieldChange>();
            foreach(var pair in updates){
                if(book.Field(pair.Key)!=before.Fields.GetValueOrDefault(pair.Key))throw new InvalidOperationException("Library changed while script ran.");
                if(book.Field(pair.Key)==pair.Value)continue;
                changes.Add(new(pair.Key,book.Field(pair.Key),pair.Value,book.LocalOverrides.ContainsKey(pair.Key),book.LocalOverrides.GetValueOrDefault(pair.Key)));
            }
            if(changes.Count>0)plans.Add(new(book.Id,book.Path,changes));
        }
        return plans;
    }
}
