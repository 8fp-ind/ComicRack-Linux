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
    private sealed record SourcePackage(string[] Sources,string[] Dependencies,LanguageVersion Language);
    private static SourcePackage ReadSourcePackage(string marker,IReadOnlyDictionary<string,string> runtime)
    {
        string folder=Path.GetDirectoryName(Path.GetFullPath(marker))!;
        var dependencies=new List<string>();
        LanguageVersion language=LanguageVersion.CSharp13;
        foreach(string line in File.ReadLines(marker)){
            var pair=line.Split('=',2);
            if(pair.Length!=2||string.IsNullOrWhiteSpace(pair[1]))continue;
            string key=pair[0].Trim(),value=pair[1].Trim();
            if(key.Equals("References",StringComparison.OrdinalIgnoreCase)){
                foreach(string relative in value.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
                    string normalized=relative.Replace('\\','/');
                    if(Path.IsPathRooted(normalized)||normalized.Contains(':')||normalized.Split('/').Any(x=>x is "." or ".." or ""))
                        throw new InvalidDataException("Plugin reference must be within its source folder.");
                    string file=Path.Combine(folder,normalized);
                    var info=new FileInfo(file);
                    for(DirectoryInfo? parent=info.Directory;parent!=null&&parent.FullName!=folder;parent=parent.Parent)
                        if(parent.LinkTarget!=null)throw new InvalidDataException("Symlinked reference folder.");
                    if(!info.Exists||info.LinkTarget!=null||!file.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||info.Length>64L*1024*1024)
                        throw new FileNotFoundException("Missing or invalid plugin dependency: "+relative,file);
                    var identity=AssemblyName.GetAssemblyName(file).Name??throw new InvalidDataException("Invalid dependency assembly name.");
                    if(runtime.ContainsKey(identity))throw new InvalidDataException("Plugin reference would shadow runtime assembly: "+identity);
                    dependencies.Add(file);
                }
            }else if(key.Equals("FrameworkReferences",StringComparison.OrdinalIgnoreCase)){
                foreach(var reference in value.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
                    if(!runtime.ContainsKey(reference))throw new NotSupportedException("Framework assembly unavailable on native Linux: "+reference);
                }
            }else if(key.Equals("LangVersion",StringComparison.OrdinalIgnoreCase)){
                if(value.Equals("latest",StringComparison.OrdinalIgnoreCase))language=LanguageVersion.CSharp13;
                else if(!LanguageVersionFacts.TryParse(value,out language)||language==LanguageVersion.Preview||language>LanguageVersion.CSharp13)
                    throw new NotSupportedException("Unsupported C# language version: "+value);
            }
        }
        if(dependencies.Count>32||dependencies.Sum(p=>new FileInfo(p).Length)>256L*1024*1024||
            dependencies.Select(p=>AssemblyName.GetAssemblyName(p).Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=dependencies.Count)
            throw new InvalidDataException("Too many, oversized or duplicate plugin dependencies.");
        var options=new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
        var files=Directory.EnumerateFiles(folder,"*.cs",options)
            .Where(p=>!Path.GetRelativePath(folder,p).Split(Path.DirectorySeparatorChar).Any(part=>part.Equals("bin",StringComparison.OrdinalIgnoreCase)||part.Equals("obj",StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p=>p,StringComparer.Ordinal).Take(201).ToArray();
        if(files.Length==0||files.Length>200||files.Sum(p=>new FileInfo(p).Length)>16*1024*1024)
            throw new InvalidDataException("Source package is empty or exceeds compilation limits.");
        return new(files,dependencies.ToArray(),language);
    }

    public static int Execute(string inputPath,string outputPath)
    {
        try{
            var request=JsonSerializer.Deserialize<ScriptInput>(File.ReadAllText(inputPath))??throw new InvalidDataException("Missing request.");
            bool compiled=request.ScriptPath.EndsWith(".dll",StringComparison.OrdinalIgnoreCase);
            bool legacy=compiled||request.ScriptPath.EndsWith(".csplugin",StringComparison.OrdinalIgnoreCase);
            if((!legacy&&!request.ScriptPath.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))||request.Method!=(legacy?"Execute":"Update")||new FileInfo(request.ScriptPath).Length>(compiled?64L:4L)*1024*1024)
                throw new InvalidDataException("Invalid C# script request.");
            string trusted=(string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")??throw new InvalidOperationException("Runtime reference assemblies unavailable.");
            var paths=trusted.Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries).Append(typeof(ScriptComicBook).Assembly.Location).Append(typeof(ScriptBook).Assembly.Location).Distinct(StringComparer.Ordinal);
            var runtime=paths.GroupBy(p=>Path.GetFileNameWithoutExtension(p),StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
            Assembly assembly;
            if(compiled)assembly=CompiledPluginBridge.Load(request.ScriptPath,runtime);
            else{
            var package=legacy?ReadSourcePackage(request.ScriptPath,runtime):new SourcePackage(new[]{request.ScriptPath},[],LanguageVersion.CSharp13);
            var references=paths.Concat(package.Dependencies).Select(p=>MetadataReference.CreateFromFile(p)).ToArray();
            var local=package.Dependencies.ToDictionary(p=>AssemblyName.GetAssemblyName(p).Name!,StringComparer.OrdinalIgnoreCase);
            AssemblyLoadContext.Default.Resolving+=(context,name)=>name.Name!=null&&local.TryGetValue(name.Name,out var file)?context.LoadFromAssemblyPath(file):null;
            var compilation=CSharpCompilation.Create("ComicRackUserScript_"+Guid.NewGuid().ToString("N"),
                package.Sources.Select(path=>CSharpSyntaxTree.ParseText(File.ReadAllText(path),new CSharpParseOptions(package.Language),path)),
                references,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,optimizationLevel:OptimizationLevel.Release));
            using var dll=new MemoryStream();
            var result=compilation.Emit(dll);
            if(!result.Success)throw new InvalidOperationException("Compilation failed: "+string.Join("\n",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error).Take(20)));
            dll.Position=0;
            assembly=AssemblyLoadContext.Default.LoadFromStream(dll);
            }
            if(legacy){
                var hookType=request.Hook switch{"Books"=>typeof(IBooks),"Library"=>typeof(ILibrary),"Editor"=>typeof(IEditor),"CreateBookList"=>typeof(ICreateBookList),"NewBooks"=>typeof(INewBooks),"Startup"=>typeof(IStartup),"Shutdown"=>typeof(IShutdown),"ConfigScript"=>typeof(IConfig),"BookOpened"=>typeof(IBookOpened),"NetSearch"=>typeof(ISearch),"ComicInfoHtml"=>typeof(IComicInfoHtml),"QuickOpenHtml"=>typeof(IQuickOpenHtml),"ParseComicPath"=>typeof(IParseComicPath),"ReaderResized"=>typeof(IReaderResized),"ComicInfoUI"=>typeof(IComicInfoUI),"QuickOpenUI"=>typeof(IQuickOpenUI),"DrawThumbnailOverlay"=>typeof(IDrawThumbnailOverlay),_=>throw new NotSupportedException("Unsupported source plugin hook.")};
                var types=assembly.GetTypes().Where(t=>!t.IsAbstract&&!t.ContainsGenericParameters&&typeof(DotNetPlugin).IsAssignableFrom(t)&&hookType.IsAssignableFrom(t)).ToArray();
                if(types.Length!=1)throw new InvalidOperationException("The limited compatibility adapter requires exactly one DotNetPlugin implementing the selected hook.");
                var plugin=(DotNetPlugin)(Activator.CreateInstance(types[0])??throw new InvalidOperationException("Cannot instantiate plugin."));
                try{
                    if(string.IsNullOrWhiteSpace(plugin.Key)||!plugin.Enabled)throw new InvalidOperationException("Plugin key is empty or plugin is disabled.");
                    var books=request.Books.Select(b=>new ComicBook(b)).ToArray();
                    var environment=new LegacyEnvironment(books,request.Hook,request.Books,request.ScriptPath,request.LibraryPaths);
                    environment.ComicDisplay.TwoPageDisplay=request.TwoPageDisplay;
                    plugin.Initialize(Path.GetDirectoryName(request.ScriptPath)!,environment);
                    if(request.Hook is "ComicInfoUI" or "QuickOpenUI"){
                        var panel=(request.Hook=="ComicInfoUI"?((IComicInfoUI)plugin).Execute():((IQuickOpenUI)plugin).Execute())??throw new InvalidDataException("Plugin returned no information panel.");
                        try{
                            panel.ShowInfo(books);
                            File.WriteAllText(outputPath,JsonSerializer.Serialize(panel.Snapshot()));return 0;
                        }finally{if(panel is IDisposable owned)owned.Dispose();}
                    }
                    if(request.Hook=="DrawThumbnailOverlay"){
                        var results=new List<PluginOverlayResult>();
                        var bounds=new PluginOverlayRect(0,0,request.OverlayWidth,request.OverlayHeight);
                        foreach(var book in books){
                            var canvas=new OverlayCanvas();
                            ((IDrawThumbnailOverlay)plugin).Execute(book,canvas,bounds,request.OverlayFlags);
                            results.Add(new(book.Id,canvas.Snapshot()));
                        }
                        File.WriteAllText(outputPath,JsonSerializer.Serialize(PluginVisuals.ValidateOverlay(request,results)));return 0;
                    }
                    if(request.Hook=="ReaderResized"){
                        ((IReaderResized)plugin).Execute(request.ReaderWidth,request.ReaderHeight);
                        File.WriteAllText(outputPath,JsonSerializer.Serialize(new[]{environment.ComicDisplay.TwoPageDisplay}));return 0;
                    }
                    if(request.Hook=="ParseComicPath"){
                        foreach(var record in request.Books){
                            var proposed=ComicNameInfo.FromFilePath(record.Path);
                            var before=record.Proposed??throw new InvalidDataException("Missing filename proposal.");
                            ((IParseComicPath)plugin).Execute(record.Path,proposed);
                            var after=new Dictionary<string,string?>{{"Series",proposed.Series},{"Title",proposed.Title},{"Number",proposed.Number},{"Format",proposed.Format},{"Volume",proposed.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture)},{"Count",proposed.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)},{"Year",proposed.Year.ToString(System.Globalization.CultureInfo.InvariantCulture)},{"CoverCount",proposed.CoverCount.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
                            foreach(var field in after.Where(p=>p.Value!=before.GetValueOrDefault(p.Key))){
                                if(field.Key=="CoverCount")throw new NotSupportedException("CoverCount is not editable through the metadata adapter.");
                                record.Fields[field.Key]=field.Value;
                            }
                        }
                        File.WriteAllText(outputPath,JsonSerializer.Serialize(request.Books));return 0;
                    }
                    if(request.Hook=="NetSearch"){
                        var links=((ISearch)plugin).Execute(request.ParameterA,request.ParameterB,request.ResultLimit).Take(100).Select(p=>new ScriptSearchLink(p.Key,p.Value)).ToArray();
                        File.WriteAllText(outputPath,JsonSerializer.Serialize(links));return 0;
                    }
                    if(request.Hook is "ComicInfoHtml" or "QuickOpenHtml"){
                        string html=(request.Hook=="ComicInfoHtml"?((IComicInfoHtml)plugin).Execute(books):((IQuickOpenHtml)plugin).Execute(books))??"";
                        if(html.Length>1024*1024)throw new InvalidDataException("HTML result too large.");
                        File.WriteAllText(outputPath,JsonSerializer.Serialize(new[]{html}));return 0;
                    }
                    if(request.Hook=="CreateBookList"){
                        var ids=((ICreateBookList)plugin).Execute(books,request.ParameterA,request.ParameterB).Take(books.Length+1).Select(b=>b.Id).ToArray();
                        File.WriteAllText(outputPath,JsonSerializer.Serialize(ids));return 0;
                    }
                    if(request.Hook is "Startup" or "Shutdown" or "ConfigScript"){
                        bool allow=true;
                        switch(request.Hook){case "Startup":((IStartup)plugin).Execute();break;case "Shutdown":allow=((IShutdown)plugin).Execute(request.UserClosing);break;case "ConfigScript":((IConfig)plugin).Execute();break;}
                        File.WriteAllText(outputPath,JsonSerializer.Serialize(new[]{allow}));return 0;
                    }
                    switch(request.Hook){case "NewBooks":((INewBooks)plugin).Execute(books);break;case "BookOpened":((IBookOpened)plugin).Execute(books.Single());break;case "Books":((IBooks)plugin).Execute(books);break;case "Library":((ILibrary)plugin).Execute(books);break;case "Editor":((IEditor)plugin).Execute(books);break;}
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
