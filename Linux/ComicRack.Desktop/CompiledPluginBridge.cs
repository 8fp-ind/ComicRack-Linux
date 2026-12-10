using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using cYo.Projects.ComicRack.Engine;
using cYo.Projects.ComicRack.Plugins;

namespace ComicRack.Linux.Desktop;

/// <summary>Limited unsigned original-assembly-name binding for portable metadata-only binaries.
/// Windows UI and original engine internals are intentionally not emulated.</summary>
internal static class CompiledPluginBridge
{
    private static Assembly Forward(string name,IEnumerable<Type> types,IEnumerable<MetadataReference> references)
    {
        string source="[assembly:System.Reflection.AssemblyVersion(\"1.0.65534.65534\")]\n"+
            string.Join("\n",types.Select(t=>"[assembly:System.Runtime.CompilerServices.TypeForwardedTo(typeof(global::"+t.FullName+"))]"));
        var compile=CSharpCompilation.Create(name,new[]{CSharpSyntaxTree.ParseText(source)},references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output=new MemoryStream();var result=compile.Emit(output);
        if(!result.Success)throw new InvalidOperationException("Cannot build legacy binding facade: "+string.Join("; ",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)));
        output.Position=0;return AssemblyLoadContext.Default.LoadFromStream(output);
    }

    public static Assembly Load(string path,IReadOnlyDictionary<string,string> runtime)
    {
        path=Path.GetFullPath(path);
        if(!ComicRack.Linux.Core.PluginCatalog.IsCompiledCandidate(path))throw new InvalidDataException("Not a recognized managed ComicRack plugin candidate.");
        var references=runtime.Values.Select(p=>MetadataReference.CreateFromFile(p)).ToArray();
        var engine=Forward("ComicRack.Engine",new[]{typeof(ComicBook),typeof(ComicNameInfo),typeof(YesNo),typeof(MangaYesNo),typeof(cYo.Projects.ComicRack.Engine.Display.IComicDisplay)},references);
        var plugins=Forward("ComicRack.Plugins",new[]{typeof(DotNetPlugin),typeof(IDotNetCommand),typeof(IBooks),typeof(ILibrary),typeof(IEditor),typeof(INewBooks),typeof(IBookOpened),typeof(ICreateBookList),typeof(IParseComicPath),typeof(IStartup),typeof(IShutdown),typeof(IConfig),typeof(ISearch),typeof(IComicInfoHtml),typeof(IQuickOpenHtml),typeof(IReaderResized),typeof(IPluginEnvironment),typeof(IPluginConfig),typeof(cYo.Projects.ComicRack.Plugins.Automation.IApplication)},references);
        string folder=Path.GetDirectoryName(path)!;
        var files=Directory.EnumerateFiles(folder,"*.dll").Where(f=>!string.Equals(Path.GetFullPath(f),path,StringComparison.Ordinal)).Take(33).ToArray();
        if(files.Length>32||files.Sum(f=>new FileInfo(f).Length)>256L*1024*1024)throw new InvalidDataException("Too many or oversized managed dependencies.");
        var local=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var file in files){
            var info=new FileInfo(file);
            if(info.LinkTarget!=null||info.Length>64L*1024*1024)throw new InvalidDataException("Invalid plugin dependency: "+file);
            AssemblyName name;
            try{name=AssemblyName.GetAssemblyName(file);}catch(BadImageFormatException){continue;}
            if(name.Name==null||runtime.ContainsKey(name.Name)||name.Name is "ComicRack.Plugins" or "ComicRack.Engine")continue;
            if(!local.TryAdd(name.Name,file))throw new InvalidDataException("Duplicate dependency: "+name.Name);
        }
        AssemblyLoadContext.Default.Resolving+=(context,name)=>{
            if(name.Name=="ComicRack.Engine"||name.Name=="ComicRack.Plugins"){
                if(name.GetPublicKeyToken()?.Length>0)throw new NotSupportedException("Strong-named original plugin references are not supported.");
                return name.Name=="ComicRack.Engine"?engine:plugins;
            }
            return name.Name!=null&&local.TryGetValue(name.Name,out var file)?context.LoadFromAssemblyPath(file):null;
        };
        return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    }
}
