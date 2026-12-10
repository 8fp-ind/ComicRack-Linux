using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record ScriptCommand(string Path,string Method,string Name,string Hook,string Description)
{
    public bool Supported=>Hook is "Books" or "Library" or "Editor" or "CreateBookList" or "NewBooks" or "Startup" or "Shutdown" or "ConfigScript" or "BookOpened" or "NetSearch" or "ComicInfoHtml" or "QuickOpenHtml" or "ParseComicPath" or "ReaderResized";
    public bool IsEvent=>Hook is "Startup" or "Shutdown" or "BookOpened" or "ReaderResized";
    public bool DefaultEnabled {get;init;}=true;
    public override string ToString()=>Name+" — "+Hook+(Supported?"":" [unsupported]");
}
public static class PluginCatalog
{
    private static readonly Regex Annotation=new(@"^\s*#\s*@([A-Za-z][\w_]*)\s+(.+)$",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private static readonly Regex Function=new(@"^def\s+([A-Za-z_][\w_]*)\s*\(",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    public static IReadOnlyList<ScriptCommand> Discover(string path)
    {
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
                        output.Add(new(path,method,fields.GetValueOrDefault("Name",method),h,fields.GetValueOrDefault("Description","")){DefaultEnabled=!fields.GetValueOrDefault("Enabled","true").Equals("false",StringComparison.OrdinalIgnoreCase)});
                }
                fields.Clear();
            }else if(line.Trim().Length>0&&!line.TrimStart().StartsWith('#'))fields.Clear();
        }
        return output;
    }
}
public sealed record ScriptBook(Guid Id,string Path,Dictionary<string,string?> Fields,bool Read=false,int LastPage=0,long? FileSize=null,Dictionary<string,string?>? Proposed=null);
public sealed record ScriptInput(string ScriptPath,string Method,List<ScriptBook> Books,string Hook="Books",string ParameterA="",string ParameterB="",bool UserClosing=true,int ResultLimit=25,int ReaderWidth=0,int ReaderHeight=0,bool TwoPageDisplay=false);
public sealed record ScriptSearchLink(string Name,string Url);
public static class ScriptPlans
{
    public static ScriptInput Snapshot(ScriptCommand command,IEnumerable<LibraryBook> books)
    {
        if(!command.Supported)throw new NotSupportedException("Unsupported plugin hook.");
        var targets=books.DistinctBy(b=>b.Id).ToArray();
        if((targets.Length==0&&command.Hook is not ("Startup" or "Shutdown" or "ConfigScript" or "NetSearch" or "ReaderResized"))||(command.Hook is "Editor" or "BookOpened")&&targets.Length!=1)throw new ArgumentException("Invalid script scope.");
        return new(command.Path,command.Method,targets.Select(b=>new ScriptBook(b.Id,b.Path,
            MetadataFields.All.ToDictionary(k=>k,k=>b.Field(k)),b.Read,b.LastPage,b.ScannedLength??b.ImportedFileSize,command.Hook=="ParseComicPath"?ProposedFields(b.Path):null)).ToList(),command.Hook);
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
            if(changed.Read!=before.Read||changed.LastPage!=before.LastPage||changed.FileSize!=before.FileSize||!changed.Fields.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(before.Fields.Keys))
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
