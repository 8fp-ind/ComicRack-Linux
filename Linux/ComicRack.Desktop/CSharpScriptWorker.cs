using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

// Explicitly invoked native C# metadata scripts, not a sandbox or the original DotNetPlugin API.
internal static class CSharpScriptWorker
{
    public static int Execute(string inputPath,string outputPath)
    {
        try{
            var request=JsonSerializer.Deserialize<ScriptInput>(File.ReadAllText(inputPath))??throw new InvalidDataException("Missing request.");
            if(!request.ScriptPath.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)||request.Method!="Update"||new FileInfo(request.ScriptPath).Length>4*1024*1024)
                throw new InvalidDataException("Invalid native C# script request.");
            var source=File.ReadAllText(request.ScriptPath);
            string trusted=(string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")??throw new InvalidOperationException("Runtime reference assemblies unavailable.");
            var paths=trusted.Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries).Append(typeof(ScriptComicBook).Assembly.Location).Append(typeof(ScriptBook).Assembly.Location).Distinct(StringComparer.Ordinal);
            var references=paths.Select(p=>MetadataReference.CreateFromFile(p)).ToArray();
            var compilation=CSharpCompilation.Create("ComicRackUserScript_"+Guid.NewGuid().ToString("N"),
                new[]{CSharpSyntaxTree.ParseText(source,new CSharpParseOptions(LanguageVersion.CSharp13))},
                references,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,optimizationLevel:OptimizationLevel.Release));
            using var dll=new MemoryStream();
            var result=compilation.Emit(dll);
            if(!result.Success)throw new InvalidOperationException("Compilation failed: "+string.Join("\n",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error).Take(20)));
            dll.Position=0;
            var assembly=AssemblyLoadContext.Default.LoadFromStream(dll);
            var candidates=assembly.GetTypes().SelectMany(t=>t.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.DeclaredOnly))
                .Where(m=>m.Name=="Update"&&m.ReturnType==typeof(void)&&!m.ContainsGenericParameters&&m.GetParameters().Select(p=>p.ParameterType).SequenceEqual(new[]{typeof(ScriptComicBook[])})).ToArray();
            if(candidates.Length!=1)throw new InvalidOperationException("Provide exactly one public static void Update(ScriptComicBook[] books) method.");
            var books=request.Books.Select(b=>new ScriptComicBook(b)).ToArray();
            candidates[0].Invoke(null,new object[]{books});
            File.WriteAllText(outputPath,JsonSerializer.Serialize(request.Books));
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
