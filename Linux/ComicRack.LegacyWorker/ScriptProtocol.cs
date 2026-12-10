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
