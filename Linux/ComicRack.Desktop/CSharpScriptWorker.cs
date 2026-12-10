using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ComicRack.Linux.Core;
using cYo.Projects.ComicRack.Plugins;
using cYo.Projects.ComicRack.Engine;

namespace ComicRack.Linux.Desktop;

// Explicitly invoked native C# metadata scripts, not a sandbox or the original DotNetPlugin API.
internal static class CSharpScriptWorker
{
    private static string[] ReadSourcePackage(string marker)
    {
        string folder=Path.GetDirectoryName(Path.GetFullPath(marker))!;
        // Fail explicitly on unsupported references; do not silently ignore plugin dependencies.
        foreach(string line in File.ReadLines(marker)){
            var pair=line.Split('=',2);
            if(pair.Length==2&&!string.IsNullOrWhiteSpace(pair[1])){
                string key=pair[0].Trim();
                if(key.Equals("References",StringComparison.OrdinalIgnoreCase)||key.Equals("FrameworkReferences",StringComparison.OrdinalIgnoreCase))
                    throw new NotSupportedException("External or framework references in .csplugin manifests are not supported yet.");
                if(key.Equals("LangVersion",StringComparison.OrdinalIgnoreCase)&&pair[1].Trim() is not ("latest" or "13" or "13.0"))
                    throw new NotSupportedException("This adapter supports C# 13 source.");
            }
        }
        var options=new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
        var files=Directory.EnumerateFiles(folder,"*.cs",options)
            .Where(p=>!Path.GetRelativePath(folder,p).Split(Path.DirectorySeparatorChar).Any(part=>part.Equals("bin",StringComparison.OrdinalIgnoreCase)||part.Equals("obj",StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p=>p,StringComparer.Ordinal).Take(201).ToArray();
        if(files.Length==0||files.Length>200||files.Sum(p=>new FileInfo(p).Length)>16*1024*1024)
            throw new InvalidDataException("Source package is empty or exceeds compilation limits.");
        return files;
    }

    public static int Execute(string inputPath,string outputPath)
    {
        try{
            var request=JsonSerializer.Deserialize<ScriptInput>(File.ReadAllText(inputPath))??throw new InvalidDataException("Missing request.");
            bool legacy=request.ScriptPath.EndsWith(".csplugin",StringComparison.OrdinalIgnoreCase);
            if((!legacy&&!request.ScriptPath.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))||request.Method!=(legacy?"Execute":"Update")||new FileInfo(request.ScriptPath).Length>4*1024*1024)
                throw new InvalidDataException("Invalid C# script request.");
            string[] sources=legacy?ReadSourcePackage(request.ScriptPath):new[]{request.ScriptPath};
            string trusted=(string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")??throw new InvalidOperationException("Runtime reference assemblies unavailable.");
            var paths=trusted.Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries).Append(typeof(ScriptComicBook).Assembly.Location).Append(typeof(ScriptBook).Assembly.Location).Distinct(StringComparer.Ordinal);
            var references=paths.Select(p=>MetadataReference.CreateFromFile(p)).ToArray();
            var compilation=CSharpCompilation.Create("ComicRackUserScript_"+Guid.NewGuid().ToString("N"),
                sources.Select(path=>CSharpSyntaxTree.ParseText(File.ReadAllText(path),new CSharpParseOptions(LanguageVersion.CSharp13),path)),
                references,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,optimizationLevel:OptimizationLevel.Release));
            using var dll=new MemoryStream();
            var result=compilation.Emit(dll);
            if(!result.Success)throw new InvalidOperationException("Compilation failed: "+string.Join("\n",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error).Take(20)));
            dll.Position=0;
            var assembly=AssemblyLoadContext.Default.LoadFromStream(dll);
            if(legacy){
                var hookType=request.Hook switch{"Books"=>typeof(IBooks),"Library"=>typeof(ILibrary),"Editor"=>typeof(IEditor),_=>throw new NotSupportedException("Unsupported source plugin hook.")};
                var types=assembly.GetTypes().Where(t=>!t.IsAbstract&&!t.ContainsGenericParameters&&typeof(DotNetPlugin).IsAssignableFrom(t)&&hookType.IsAssignableFrom(t)).ToArray();
                if(types.Length!=1)throw new InvalidOperationException("The limited compatibility adapter requires exactly one DotNetPlugin implementing the selected hook.");
                var plugin=(DotNetPlugin)(Activator.CreateInstance(types[0])??throw new InvalidOperationException("Cannot instantiate plugin."));
                try{
                    if(string.IsNullOrWhiteSpace(plugin.Key)||!plugin.Enabled)throw new InvalidOperationException("Plugin key is empty or plugin is disabled.");
                    var books=request.Books.Select(b=>new ComicBook(b)).ToArray();
                    plugin.Initialize(Path.GetDirectoryName(request.ScriptPath)!,new LegacyEnvironment(books,request.Hook));
                    switch(request.Hook){case "Books":((IBooks)plugin).Execute(books);break;case "Library":((ILibrary)plugin).Execute(books);break;case "Editor":((IEditor)plugin).Execute(books);break;}
                }finally{if(plugin is IDisposable disposable)disposable.Dispose();}
            }else{
            var candidates=assembly.GetTypes().SelectMany(t=>t.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.DeclaredOnly))
                .Where(m=>m.Name=="Update"&&m.ReturnType==typeof(void)&&!m.ContainsGenericParameters&&m.GetParameters().Select(p=>p.ParameterType).SequenceEqual(new[]{typeof(ScriptComicBook[])})).ToArray();
            if(candidates.Length!=1)throw new InvalidOperationException("Provide exactly one public static void Update(ScriptComicBook[] books) method.");
            var books=request.Books.Select(b=>new ScriptComicBook(b)).ToArray();
            candidates[0].Invoke(null,new object[]{books});
            }
            File.WriteAllText(outputPath,JsonSerializer.Serialize(request.Books));
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
