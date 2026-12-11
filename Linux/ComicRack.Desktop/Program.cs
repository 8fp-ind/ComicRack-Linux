using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using ComicRack.Linux.Core;
using System.IO.Compression;

namespace ComicRack.Linux.Desktop;

internal static class Program
{
    internal static string Version=>typeof(Program).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute),false).OfType<System.Reflection.AssemblyInformationalVersionAttribute>().Single().InformationalVersion.Split('+')[0];
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length==1&&args[0]=="--version"){Console.WriteLine(Version);return 0;}
        if(args.Length>0&&args[0]=="--verify-library")
        {
            if(args.Length!=2){Console.Error.WriteLine("Usage: comicrack-linux --verify-library /path/to/library.json");return 2;}
            return VerifyLibrary(args[1]);
        }
        if(args.Length==3&&args[0]=="--csharp-worker")return CSharpScriptWorker.Execute(args[1],args[2]);
        if(args.Contains("--smoke-community-plugins"))return SmokeCommunityPlugins().GetAwaiter().GetResult();
        if(args.Contains("--smoke-csharp"))return SmokeCSharp().GetAwaiter().GetResult();
        if(args.Contains("--smoke-cache"))return SmokeCache();
        if(args.Contains("--smoke-pixels"))return SmokePixels();
        if(args.Contains("--smoke-scripts"))return SmokeScripts().GetAwaiter().GetResult();
        return AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
    }
    // Read-only preflight: no window, plugin hooks, network, or library save.
    private static int VerifyLibrary(string path)
    {
        try
        {
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var library=LibraryRecovery.ReadValidated(path);
            var ids=library.Books.Select(b=>b.Id).ToHashSet();
            var listIds=library.Lists.Select(l=>l.Id).ToHashSet();
            int missing=0, inaccessible=0, unlinked=0;
            foreach(var book in library.Books)
            {
                if(book.Path.StartsWith("unlinked:",StringComparison.Ordinal)){unlinked++;continue;}
                try
                {
                    if(!Path.IsPathFullyQualified(book.Path)){inaccessible++;continue;}
                    var attributes=File.GetAttributes(book.Path);
                    if((attributes&FileAttributes.Directory)!=0)inaccessible++;
                }
                catch(FileNotFoundException){missing++;}
                catch(DirectoryNotFoundException){missing++;}
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){inaccessible++;}
            }
            int unresolvedBooks=library.Lists.Sum(l=>l.BookIds.Count(id=>!ids.Contains(id)));
            int unresolvedChildren=library.Lists.Sum(l=>l.ChildListIds.Count(id=>!listIds.Contains(id)));
            var summary=new {
                schemaValid=true, books=library.Books.Count, readBooks=library.Books.Count(b=>b.Read),
                booksWithOverrides=library.Books.Count(b=>b.LocalOverrides.Count>0),
                booksWithBookmarks=library.Books.Count(b=>b.Bookmarks.Count>0),
                missingFiles=missing,inaccessiblePaths=inaccessible,unlinkedBooks=unlinked,
                savedLists=library.Lists.Count,unresolvedListBookReferences=unresolvedBooks,
                unresolvedChildListReferences=unresolvedChildren,dataManagerPresets=library.DataRules.Count,
                organizerProfiles=library.OrganizerProfiles.Count,workspaces=library.BrowserWorkspaces.Count,
                elapsedMilliseconds=timer.ElapsedMilliseconds
            };
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(summary));
            return missing+inaccessible+unresolvedBooks+unresolvedChildren>0?3:0;
        }
        catch(Exception ex)
        {
            // Do not emit exception messages: they can contain private paths and metadata.
            Console.Error.WriteLine("Library verification failed ("+ex.GetType().Name+"). No changes made.");
            return 2;
        }
    }
    private static async Task<int> SmokeCommunityPlugins()
    {
        string directory=Directory.CreateTempSubdirectory("comicrack-community-plugin-").FullName;
        try{
            string fixtures=Environment.GetEnvironmentVariable("COMICRACK_COMMUNITY_FIXTURES")??throw new InvalidOperationException("Pinned community plugin fixtures unavailable.");
            string existing=Path.Combine(directory,"exists.cbz");File.WriteAllBytes(existing,new byte[]{1});
            var present=new LibraryBook{Path=existing,Series="Fixture",Volume="1",Number="1",Read=true};
            var missing=new LibraryBook{Path=Path.Combine(directory,"missing.cbz"),Series="Fixture",Volume="1",Number="2"};
            var fileless=new LibraryBook{Series="Other",Volume="1",Number="1"};fileless.Path="unlinked:"+fileless.Id;
            var books=new[]{present,missing,fileless};
            var commands=PluginCatalog.Discover(Path.Combine(fixtures,"FilesNotFound","FilesNotFound.py"));
            foreach(var method in new[]{"FilesFound","FilesNotFound"}){
                var command=commands.Single(c=>c.Method==method);
                var request=ScriptPlans.Snapshot(command,books);
                var ids=ScriptPlans.ValidateList(request,await ScriptWorker.RunListAsync(request),books);
                if(ids.Single()!=(method=="FilesFound"?present.Id:missing.Id))throw new InvalidOperationException("Unmodified FilesNotFound plugin failed: "+method);
            }
            var next=PluginCatalog.Discover(Path.Combine(fixtures,"NextIssuesToRead","NextIssuesToRead.py")).Single(c=>c.Method=="NextIssuesToRead");
            var nextRequest=ScriptPlans.Snapshot(next,books);
            var nextIds=ScriptPlans.ValidateList(nextRequest,await ScriptWorker.RunListAsync(nextRequest),books);
            if(nextIds.Single()!=missing.Id)throw new InvalidOperationException("Unmodified NextIssuesToRead plugin failed.");
            Console.WriteLine("Unmodified Ricardo Pescuma Domenecci community plugins FilesNotFound and NextIssuesToRead passed.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{Directory.Delete(directory,true);}
    }
    private static async Task<int> SmokeCSharp()
    {
        string directory=Directory.CreateTempSubdirectory("comicrack-csharp-test-").FullName;
        try{
            string portableArchive=Path.Combine(directory,"portable.cbz");
            using(var archive=ZipFile.Open(portableArchive,ZipArchiveMode.Create))
            using(var stream=archive.CreateEntry("page.png").Open())stream.Write(new byte[]{1,2,3,4});
            var snapshot=new ScriptBook(Guid.NewGuid(),portableArchive,new Dictionary<string,string?>{{"Series","Portable"}});
            var portableBook=new cYo.Projects.ComicRack.Engine.ComicBook(snapshot);
            var portableHost=new cYo.Projects.ComicRack.Plugins.LegacyApplication(new[]{portableBook},"Library",new(){snapshot});
            var historySnapshot=new ScriptBook(Guid.NewGuid(),portableArchive,new Dictionary<string,string?>{{"PageCount","20"}},LastPage:1,FurthestPageRead:9,OpenedCount:4,BookmarkCount:2,RecordedOpen:true);
            var historyAdapter=new ScriptComicBook(historySnapshot);
            if(historyAdapter.CurrentPage!=1||historyAdapter.LastPageRead!=9||historyAdapter.OpenedCount!=4||historyAdapter.BookmarkCount!=2||historyAdapter.ReadPercentage!=50||!historyAdapter.HasBeenOpened)throw new InvalidOperationException("C# reading history adapter failed.");

            if(portableBook.FileIsMissing||portableBook.FileFormat!="CBZ"||!portableHost.GetComicPageBytes(portableBook,0).SequenceEqual(new byte[]{1,2,3,4}))
                throw new InvalidOperationException("Portable page API failed.");
            string portableDatabase=Path.Combine(directory,"portable-db.xml");
            File.WriteAllText(portableDatabase,"<ComicDatabase><Books><Book><Series>Detached</Series><Number>2</Number></Book></Books></ComicDatabase>");
            var detached=portableHost.ReadDatabaseBooks(portableDatabase).Single();detached.Series="Changed";
            if(portableHost.GetLibraryBooks().Single().Series!="Portable")throw new InvalidOperationException("Detached database reader modified host snapshot.");
            string script=Path.Combine(directory,"fixture.cs");
            File.WriteAllText(script,"using ComicRack.Linux.Desktop; public static class Fixture { public static void Update(ScriptComicBook[] books) { foreach(var book in books) { book.Publisher = \"CSharp Publisher\"; book.Year = 2024; } } }");
            var book=new LibraryBook{Series="Fixture",Publisher="Original",Year="2000"};
            var library=new LocalLibrary{Books=new(){book}};
            var request=ScriptPlans.Snapshot(new ScriptCommand(script,"Update","Fixture","Books",""),new[]{book});
            var output=await ScriptWorker.RunAsync(request);
            var plans=ScriptPlans.Preview(request,output,new[]{book});
            if(book.Publisher!="Original"||plans.Single().Changes.Count!=2)throw new InvalidOperationException("C# preview failed.");
            if(DataManager.CommitBatch(library,plans,()=>{}).Updated!=1||book.Publisher!="CSharp Publisher"||book.Year!="2024")throw new InvalidOperationException("C# apply failed.");
            if(DataManager.UndoBatch(library,()=>{}).Updated!=1||book.Publisher!="Original"||book.Year!="2000")throw new InvalidOperationException("C# undo failed.");
            File.WriteAllText(script,"invalid C# source");
            bool blocked=false;
            try{await ScriptWorker.RunAsync(request);}catch(InvalidOperationException){blocked=true;}
            if(!blocked)throw new InvalidOperationException("Invalid C# source was accepted.");
            string legacy=Path.Combine(directory,"legacy");Directory.CreateDirectory(legacy);
            string marker=Path.Combine(legacy,"Fixture.csplugin");
            File.WriteAllText(marker,"[Plugin]\nLangVersion=13\n");
            File.WriteAllText(Path.Combine(legacy,"Fixture.cs"),"""
                using cYo.Projects.ComicRack.Engine;
                using cYo.Projects.ComicRack.Plugins;
                public sealed class Fixture : DotNetPlugin, IBooks, ILibrary, IEditor, ICreateBookList, IStartup, IShutdown, IConfig, IBookOpened, INewBooks, ISearch, IComicInfoHtml, IQuickOpenHtml, IParseComicPath, IReaderResized, IComicInfoUI, IQuickOpenUI, IDrawThumbnailOverlay {
                    public override string Key { get; set; } = "fixture";
                    protected override void OnLoad() { Log("Loaded"); if(ComicRack.App.GetComicFields().Count==0)throw new System.Exception("Host fields unavailable"); }
                    void ILibrary.Execute(ComicBook[] books) { foreach(var b in ComicRack.App.GetLibraryBooks()) { b.Title=ComicRack.Localize("Fixture","Title","Library hook"); b.BlackAndWhite=YesNo.Yes; } }
                    void IEditor.Execute(ComicBook[] books) { books[0].Title="Editor hook"; }
                    void IStartup.Execute() { System.IO.File.WriteAllText(System.IO.Path.Combine(ScriptPath,"started.txt"),"started"); }
                    bool IShutdown.Execute(bool user_is_closing) => !user_is_closing;
                    void IConfig.Execute() { System.IO.File.WriteAllText(System.IO.Path.Combine(ScriptPath,"configured.txt"),"configured"); }
                    void IBookOpened.Execute(ComicBook book) { book.Title="Opened"; }
                    void INewBooks.Execute(ComicBook[] books) { foreach(var b in books) b.Title="NewBooks"; if(books.Length==0){var b=ComicRack.App.AddNewBook(false); b.Series="New fixture"; b.Number="1";} }
                    System.Collections.Generic.Dictionary<string,string> ISearch.Execute(string hint,string text,int limit) => new() {{hint, "https://example.com/"+text}};
                    string IComicInfoHtml.Execute(ComicBook[] books) => "<p>"+books[0].Series+"</p>";
                    string IQuickOpenHtml.Execute(ComicBook[] books) => "<b>"+books[0].Number+"</b>";
                    void IParseComicPath.Execute(string path,ComicNameInfo proposed) { proposed.Series="Parsed fixture"; proposed.Number="8"; }
                    void IReaderResized.Execute(int width,int height) { ComicRack.ComicDisplay.TwoPageDisplay=width>height; }
                    private sealed class Panel : UIControl {
                        public override void ShowInfo(ComicBook[] books) { AddHeading("Fixture information"); AddField("Series",books[0].Series); AddLink("Details","https://example.com/"); }
                    }
                    UIControl IComicInfoUI.Execute() => new Panel();
                    UIControl IQuickOpenUI.Execute() => new Panel();
                    void IDrawThumbnailOverlay.Execute(ComicBook book, OverlayCanvas graphics, ComicRack.Linux.Core.PluginOverlayRect bounds, int flags) {
                        graphics.FillRectangle("#FF0000",0,0,10,10);
                        graphics.DrawRectangle("#FFFFFF",0,0,bounds.Width,bounds.Height);
                        graphics.DrawText("#FFFFFF",book.Number,2,12,12);
                    }
                    public int PCount {get;set;}=2;
                    System.Collections.Generic.IEnumerable<ComicBook> ICreateBookList.Execute(ComicBook[] books,string a,string b) { for(int i=books.Length-1;i>=0;i--) if(books[i].Series.StartsWith(a)&&books[i].Number!=b)yield return books[i]; }
                    void IBooks.Execute(ComicBook[] books) {
                        foreach(var book in books) { book.Publisher = Helper.Name; book.Number = book.ShadowNumber + "A"; }
                    }
                }
                """);
            File.WriteAllText(Path.Combine(legacy,"Helper.cs"),"public static class Helper { public const string Name = \"Legacy Publisher\"; }");
            book.Number="1";
            var legacyRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture","Books",""),new[]{book});
            var legacyOutput=await ScriptWorker.RunAsync(legacyRequest);
            var legacyPlans=ScriptPlans.Preview(legacyRequest,legacyOutput,new[]{book});
            if(DataManager.CommitBatch(library,legacyPlans,()=>{}).Updated!=1||book.Publisher!="Legacy Publisher"||book.Number!="1A")
                throw new InvalidOperationException("Original-style IBooks source plugin failed.");
            DataManager.UndoBatch(library,()=>{});
            foreach(string hook in new[]{"Library","Editor"}){
                var scoped=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture",hook,""),new[]{book});
                var scopedOutput=await ScriptWorker.RunAsync(scoped);
                var scopedPlans=ScriptPlans.Preview(scoped,scopedOutput,new[]{book});
                DataManager.CommitBatch(library,scopedPlans,()=>{});
                if(book.Title!=hook+" hook"||(hook=="Library"&&book.Field("BlackAndWhite")!="Yes"))throw new InvalidOperationException("C# explicit hook dispatch failed: "+hook);
                DataManager.UndoBatch(library,()=>{});
            }
            var listBook=new LibraryBook{Series="Fixture second",Number="2",Path="/fixture/second.cbz"};
            var omitted=new LibraryBook{Series="Other",Number="3",Path="/fixture/third.cbz"};
            var listTargets=new[]{book,listBook,omitted};
            var listRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture","CreateBookList",""),listTargets) with {ParameterA="Fixture",ParameterB="3"};
            var listIds=ScriptPlans.ValidateList(listRequest,await ScriptWorker.RunListAsync(listRequest),listTargets);
            if(!listIds.SequenceEqual(new[]{listBook.Id,book.Id}))throw new InvalidOperationException("Original C# list hook order or parameters failed.");
            foreach(string hook in new[]{"Startup","ConfigScript","Shutdown"}){
                var eventRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture",hook,""),Array.Empty<LibraryBook>());
                bool allow=await ScriptWorker.RunEventAsync(eventRequest);
                if(allow!=(hook!="Shutdown"))throw new InvalidOperationException("C# event result: "+hook);
            }
            if(!File.Exists(Path.Combine(legacy,"started.txt"))||!File.Exists(Path.Combine(legacy,"configured.txt")))throw new InvalidOperationException("C# startup or configuration did not execute.");
            foreach(string hook in new[]{"BookOpened","NewBooks"}){
                var eventRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture",hook,""),new[]{book});
                var eventPlans=ScriptPlans.Preview(eventRequest,await ScriptWorker.RunAsync(eventRequest),new[]{book});
                if(eventPlans.Single().Changes.Single().After!=(hook=="BookOpened"?"Opened":"NewBooks"))throw new InvalidOperationException("C# metadata event failed: "+hook);
            }
            var searchRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture","NetSearch",""),Array.Empty<LibraryBook>()) with {ParameterA="Series",ParameterB="Batman"};
            var links=await ScriptWorker.RunSearchAsync(searchRequest);
            if(links.Single()!=new ScriptSearchLink("Series","https://example.com/Batman"))throw new InvalidOperationException("C# search provider failed.");
            foreach(string hook in new[]{"ComicInfoHtml","QuickOpenHtml"}){
                var htmlRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture",hook,""),new[]{book});
                string html=await ScriptWorker.RunHtmlAsync(htmlRequest);
                if(html!=(hook=="ComicInfoHtml"?"<p>Fixture</p>":"<b>1</b>"))throw new InvalidOperationException("C# HTML hook failed: "+hook);
            }
            var parsedBook=new LibraryBook{Path="/fixture/Original 2.cbz",Series="Original",Number="2"};
            var parseRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture","ParseComicPath",""),new[]{parsedBook});
            var parsePlan=ScriptPlans.Preview(parseRequest,await ScriptWorker.RunAsync(parseRequest),new[]{parsedBook});
            DataManager.ApplyLocal(parsedBook,parsePlan.Single());
            if(parsedBook.Series!="Parsed fixture"||parsedBook.Number!="8")throw new InvalidOperationException("C# original filename parser failed.");
            var resizeRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture","ReaderResized",""),Array.Empty<LibraryBook>()) with{ReaderWidth=1200,ReaderHeight=800};
            if(!await ScriptWorker.RunEventAsync(resizeRequest)||await ScriptWorker.RunEventAsync(resizeRequest with{ReaderWidth=800,ReaderHeight=1200,TwoPageDisplay=true}))
                throw new InvalidOperationException("C# reader resize hook failed.");
            foreach(string hook in new[]{"ComicInfoUI","QuickOpenUI"}){
                var panelRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture",hook,""),new[]{book});
                var rows=await ScriptWorker.RunPanelAsync(panelRequest);
                if(rows.Count!=3||rows[1]!=new PluginPanelRow("Field","Series","Fixture"))throw new InvalidOperationException("C# native information panel failed: "+hook);
            }
            var overlayRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture","DrawThumbnailOverlay",""),new[]{book});
            var overlayRows=await ScriptWorker.RunOverlayAsync(overlayRequest);
            var overlayBytes=PluginVisualRenderer.Overlay(null,overlayRows.Single().Marks,160,240);
            using(var bitmap=SkiaSharp.SKBitmap.Decode(overlayBytes))
                if(bitmap.GetPixel(5,5)!=SkiaSharp.SKColors.Red||bitmap.Width!=160||bitmap.Height!=240)throw new InvalidOperationException("C# overlay pixel rendering failed.");
            var newRequest=ScriptPlans.Snapshot(new ScriptCommand(marker,"Execute","Fixture","NewBooks",""),Array.Empty<LibraryBook>());
            var newResults=await ScriptWorker.RunAsync(newRequest);
            var newRecords=ScriptPlans.PreviewNewBooks(newRequest,newResults,Array.Empty<LibraryBook>());
            if(newRecords.Single().Series!="New fixture"||newRecords.Single().Number!="1")throw new InvalidOperationException("C# AddNewBook failed.");
            // Compile a real separate managed dependency and require the plugin to call it.
            string dependency=Path.Combine(legacy,"FixtureDependency.dll");
            var platform=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
            var depCompilation=Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("FixtureDependency",
                new[]{Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("public static class ExternalHelper { public static string Value() => \"Dependency publisher\"; }")},
                platform.Select(p=>Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(p)),
                new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
            using(var stream=File.Create(dependency)){
                var emitted=depCompilation.Emit(stream);
                if(!emitted.Success)throw new InvalidOperationException("Fixture dependency build failed.");
            }
            File.WriteAllText(Path.Combine(legacy,"Helper.cs"),"public static class Helper { public static string Name => ExternalHelper.Value(); }");
            File.WriteAllText(marker,"[Plugin]\nReferences=FixtureDependency.dll\nFrameworkReferences=System.Runtime\nLangVersion=13\n");
            var depOutput=await ScriptWorker.RunAsync(legacyRequest);
            var depPlans=ScriptPlans.Preview(legacyRequest,depOutput,new[]{book});
            DataManager.CommitBatch(library,depPlans,()=>{});
            if(book.Publisher!="Dependency publisher")throw new InvalidOperationException("External managed reference execution failed.");
            DataManager.UndoBatch(library,()=>{});
            File.WriteAllText(marker,"[Plugin]\nReferences=missing.dll\n");
            bool dependencyBlocked=false;
            try{await ScriptWorker.RunAsync(legacyRequest);}catch(InvalidOperationException){dependencyBlocked=true;}
            if(!dependencyBlocked)throw new InvalidOperationException("Unsupported dependency was silently ignored.");
            // Build a separate binary against original-named contract assemblies, not the native host.
            string contracts=Path.Combine(directory,"original-contracts"),compiledFolder=Path.Combine(directory,"compiled");
            Directory.CreateDirectory(contracts);Directory.CreateDirectory(compiledFolder);
            var systemReferences=platform.Where(p=>!Path.GetFileName(p).StartsWith("ComicRack",StringComparison.OrdinalIgnoreCase)).Select(p=>(Microsoft.CodeAnalysis.MetadataReference)Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(p)).ToArray();
            void BuildBinary(string output,string assemblyName,string source,params string[] additional){
                var compile=Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(assemblyName,
                    new[]{Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source)},
                    systemReferences.Concat(additional.Select(p=>Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(p))),
                    new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
                using var stream=File.Create(output);
                var emitted=compile.Emit(stream);
                if(!emitted.Success)throw new InvalidOperationException("Binary fixture compilation failed: "+string.Join("\n",emitted.Diagnostics));
            }
            string originalEngine=Path.Combine(contracts,"ComicRack.Engine.dll"),originalPlugins=Path.Combine(contracts,"ComicRack.Plugins.dll");
            BuildBinary(originalEngine,"ComicRack.Engine","""
                [assembly:System.Reflection.AssemblyVersion("1.0.8000.12345")]
                namespace cYo.Projects.ComicRack.Engine { public class ComicBook { public string Publisher {get;set;} public string Series {get;set;} public string ShadowSeries => Series; } }
                """);
            BuildBinary(originalPlugins,"ComicRack.Plugins","""
                [assembly:System.Reflection.AssemblyVersion("1.0.8000.12345")]
                namespace cYo.Projects.ComicRack.Plugins {
                    public interface IDotNetCommand {}
                    public interface IBooks : IDotNetCommand { void Execute(cYo.Projects.ComicRack.Engine.ComicBook[] books); }
                    public interface IPluginConfig { System.Collections.Generic.IEnumerable<string> LibraryPaths {get;} }
                    public interface IPluginEnvironment : IPluginConfig, System.ICloneable { Automation.IApplication App {get;} string CommandPath {get;set;} }
                    public abstract class DotNetPlugin { protected IPluginEnvironment ComicRack {get;} public abstract string Key {get;set;} public virtual string Name {get;set;} protected virtual void OnLoad() {} }
                }
                namespace cYo.Projects.ComicRack.Plugins.Automation { public interface IApplication { System.Collections.Generic.IDictionary<string,string> GetComicFields(); string ProductVersion {get;} } }
                """,originalEngine);
            string binary=Path.Combine(compiledFolder,"PortableFixture.dll");
            BuildBinary(binary,"PortableFixture","""
                using cYo.Projects.ComicRack.Engine;
                using cYo.Projects.ComicRack.Plugins;
                public sealed class PortableFixture:DotNetPlugin,IBooks {
                    public override string Key {get;set;}="portable";
                    public PortableFixture(){Name="Portable binary fixture";}
                    public void Execute(ComicBook[] books) { if(!ComicRack.App.GetComicFields().ContainsKey("Series"))throw new System.Exception("Host fields missing"); if(!System.Linq.Enumerable.Contains(ComicRack.LibraryPaths,"/fixture/library"))throw new System.Exception("Host library roots missing"); foreach(var comic in books)comic.Publisher="Binary "+comic.ShadowSeries; }
                }
                """,originalEngine,originalPlugins);
            if(!PluginCatalog.IsCompiledCandidate(binary)||PluginCatalog.IsCompiledCandidate(originalEngine))throw new InvalidOperationException("Compiled plugin metadata discovery failed.");
            var binaryRequest=ScriptPlans.Snapshot(new ScriptCommand(binary,"Execute","Portable","Books",""),new[]{book}) with {LibraryPaths=new[]{"/fixture/library"}};
            var binaryPlans=ScriptPlans.Preview(binaryRequest,await ScriptWorker.RunAsync(binaryRequest),new[]{book});
            DataManager.CommitBatch(library,binaryPlans,()=>{});
            if(book.Publisher!="Binary Fixture")throw new InvalidOperationException("Original assembly-name binary bridge failed.");
            DataManager.UndoBatch(library,()=>{});
            string customScript=Path.Combine(directory,"custom.cs");
            File.WriteAllText(customScript,"using ComicRack.Linux.Desktop; public static class Custom { public static void Update(ScriptComicBook[] books) { var b=books[0]; b.SetCustomValue(\"Status\",\"Read, reviewed=yes\"); if(b.GetCustomValue(\"status\")!=\"Read, reviewed=yes\")throw new System.Exception(\"Custom case lookup\"); b.SetCustomValue(\"Temporary\",\"remove\");b.DeleteCustomValue(\"temporary\"); } }");
            var customRequest=ScriptPlans.Snapshot(new ScriptCommand(customScript,"Update","Custom","Books",""),new[]{book});
            var customPlans=ScriptPlans.Preview(customRequest,await ScriptWorker.RunAsync(customRequest),new[]{book});
            DataManager.ApplyLocal(book,customPlans.Single());
            if(CustomMetadata.Get(book.Field(CustomMetadata.Field),"STATUS")!="Read, reviewed=yes"||CustomMetadata.Get(book.Field(CustomMetadata.Field),"Temporary")!=null)throw new InvalidOperationException("C# original custom value methods failed.");
            DataManager.UndoLocal(book,customPlans.Single());
            Console.WriteLine("Native C#, original-style source, portable compiled binary and custom value tests passed.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{Directory.Delete(directory,true);}
    }
    private static int SmokeCache()
    {
        string directory=Directory.CreateTempSubdirectory("comicrack-cache-test-").FullName;
        try{
            string source=Path.Combine(directory,"fixture.cbz"),cacheDir=Path.Combine(directory,"cache");
            using(var archive=ZipFile.Open(source,ZipArchiveMode.Create))
            using(var stream=archive.CreateEntry("p1.png").Open())
                stream.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABgAAAAgCAIAAACHPC9vAAAAJ0lEQVR4nGOUjNrCQA3ARBVTRg0aNWjUoFGDRg0aNWjUoFGDBtwgAK68AWcr1CRtAAAAAElFTkSuQmCC"));
            var cache=new CoverCache(cacheDir);
            var first=cache.Load(source,160)??throw new InvalidOperationException("No thumbnail.");
            string firstFile=Directory.GetFiles(cacheDir,"*.png").Single();
            var again=new CoverCache(cacheDir).Load(source,160);
            if(again==null||!again.SequenceEqual(first)||Directory.GetFiles(cacheDir,"*.png").Length!=1)
                throw new InvalidOperationException("Persistent cache hit failed.");
            File.WriteAllBytes(firstFile,new byte[]{1,2,3});
            if(!(cache.Load(source,160)??[]).SequenceEqual(first))throw new InvalidOperationException("Corrupt cache did not recover.");
            File.SetLastWriteTimeUtc(source,DateTime.UtcNow.AddMinutes(-10));
            if(cache.Load(source,160)==null||Directory.GetFiles(cacheDir,"*.png").Length!=2)
                throw new InvalidOperationException("Changed source did not invalidate cache key.");
            var tiny=new CoverCache(cacheDir,0);tiny.Prune();
            if(Directory.GetFiles(cacheDir,"*.png").Length!=0)throw new InvalidOperationException("Cache pruning failed.");
            Console.WriteLine("Persistent cover cache, corruption recovery, source invalidation and pruning passed.");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{Directory.Delete(directory,true);}
    }
    private static int SmokePixels()
    {
        string directory=Directory.CreateTempSubdirectory("comicrack-pixel-test-").FullName;
        try{
            byte[] originalBytes;
            using(var image=new SkiaSharp.SKBitmap(4,3)){
                image.Erase(SkiaSharp.SKColors.Blue);
                image.SetPixel(1,0,SkiaSharp.SKColors.Red);
                image.SetPixel(2,2,SkiaSharp.SKColors.Green);
                using var encoded=image.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
                originalBytes=encoded.ToArray();
            }
            var edit=new PixelEdit(90,1,0,1,0);
            var transformed=PagePixels.Transform(originalBytes,edit);
            using(var decoded=SkiaSharp.SKBitmap.Decode(transformed.Bytes)){
                if(decoded.Width!=3||decoded.Height!=2||decoded.GetPixel(2,0)!=SkiaSharp.SKColors.Red||decoded.GetPixel(0,1)!=SkiaSharp.SKColors.Green)
                    throw new InvalidOperationException("Unexpected cropped and rotated pixels.");
            }
            string source=Path.Combine(directory,"original.cbz"),target=Path.Combine(directory,"edited.cbz");
            using(var archive=ZipFile.Open(source,ZipArchiveMode.Create)){
                using(var stream=archive.CreateEntry("p1.png").Open())stream.Write(originalBytes);
                using(var stream=archive.CreateEntry("p2.png").Open())stream.Write(originalBytes);
                using(var writer=new StreamWriter(archive.CreateEntry("ComicInfo.xml").Open()))
                    writer.Write("<ComicInfo><Pages><Page Image=\"0\" Type=\"FrontCover\" Rotation=\"Rotate90\" Key=\"old\"/><Page Image=\"1\" Type=\"Story\"/></Pages></ComicInfo>");
            }
            byte[] sourceBefore=File.ReadAllBytes(source);
            PageExport.CreateComic(source,target,new[]{0,1},transform:(index,bytes)=>index==0?PagePixels.Transform(bytes,edit):null);
            var pages=ComicArchive.ListPages(target);
            if(pages.Count!=2||!ComicArchive.ReadPage(target,pages[1]).SequenceEqual(originalBytes)||!File.ReadAllBytes(source).SequenceEqual(sourceBefore))
                throw new InvalidOperationException("Export altered original or unedited page.");
            using(var zip=ZipFile.OpenRead(target))
            using(var reader=new StreamReader(zip.GetEntry("ComicInfo.xml")!.Open())){
                var xml=System.Xml.Linq.XDocument.Parse(reader.ReadToEnd());
                var page=xml.Root!.Element("Pages")!.Elements("Page").First();
                if((int?)page.Attribute("ImageWidth")!=3||(int?)page.Attribute("ImageHeight")!=2||page.Attribute("Rotation")!=null||page.Attribute("Key")!=null)
                    throw new InvalidOperationException("Transformed geometry metadata is stale.");
            }
            bool rejected=false;
            try{PagePixels.Transform(originalBytes,new PixelEdit(0,4,0,0,0));}catch(ArgumentException){rejected=true;}
            if(!rejected)throw new InvalidOperationException("Invalid crop accepted.");
            Console.WriteLine("Pixel crop, rotation, exact color placement, untouched pages and metadata passed.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{Directory.Delete(directory,true);}
    }
    private static async Task<int> SmokeScripts()
    {
        string directory=Directory.CreateTempSubdirectory("comicrack-script-test-").FullName;
        try{
            string script=Path.Combine(directory,"fixture.py");
            File.WriteAllText(Path.Combine(directory,"helper.py"),"def publisher():\n    return \"Test Publisher\"\n");
            File.WriteAllText(script,"import re\nimport json\nimport helper\n#@Name Legacy metadata script\n#@Hook Books\ndef update(books):\n    for book in books:\n        print book.Series\n        book.Publisher = re.sub(' +', ' ', helper.publisher())\n        book.Year = json.loads('2020')\n#@Name Unsupported\n#@Hook UnknownHook\ndef other():\n    pass\n");
            var commands=PluginCatalog.Discover(script);
            if(commands.Count!=2||!commands[0].Supported||commands[1].Supported)throw new InvalidOperationException("Script discovery failed.");
            var book=new LibraryBook{Series="Fixture",Publisher="Original",Year="2000"};
            var request=ScriptPlans.Snapshot(commands[0],new[]{book});
            var output=await ScriptWorker.RunAsync(request);
            var plans=ScriptPlans.Preview(request,output,new[]{book});
            if(book.Publisher!="Original"||plans.Single().Changes.Count!=2)throw new InvalidOperationException("Script preview failed.");
            DataManager.ApplyLocal(book,plans.Single());
            if(book.Publisher!="Test Publisher"||book.Year!="2020")throw new InvalidOperationException("Script apply failed.");
            DataManager.UndoLocal(book,plans.Single());
            if(book.Publisher!="Original"||book.Year!="2000")throw new InvalidOperationException("Script undo failed.");
            var historyBook=new LibraryBook{Series="History",Path=Path.Combine(directory,"history.cbz"),LastPage=1,FurthestPageRead=9,OpenedCount=4,Bookmarks=new(){2,5}};
            historyBook.ApplyFields(new Dictionary<string,string?>{{"PageCount","20"},{"Rating","4.5"},{"BookPrice","12.5"}},false);
            string historyScript=Path.Combine(directory,"history.py");
            File.WriteAllText(historyScript,"""
                #@Hook Books
                def inspect(books):
                    b=books[0]
                    assert b.CurrentPage == 1 and b.LastPageRead == 9 and b.OpenedCount == 4
                    assert b.BookmarkCount == 2 and b.ReadPercentage == 50 and b.HasBeenOpened
                    assert b.IsLinked and b.FileIsMissing and b.FileFormat == 'CBZ'
                    assert b.Rating == 4.5 and b.BookPrice == 12.5
                    b.BookCollectionStatus = 'Owned'
                """);
            var historyRequest=ScriptPlans.Snapshot(PluginCatalog.Discover(historyScript).Single(),new[]{historyBook});
            var historyPlans=ScriptPlans.Preview(historyRequest,await ScriptWorker.RunAsync(historyRequest),new[]{historyBook});
            if(historyPlans.Single().Changes.Single().Field!="BookCollectionStatus")throw new InvalidOperationException("Python reading and collection fields failed.");
            string scopes=Path.Combine(directory,"scopes.py");
            File.WriteAllText(scopes,"#@Name Scoped command\n#@Hook Books, Library, Editor\ndef run(books):\n    assert ComicRack.Localize('x','y','Label') == 'Label'\n    for book in ComicRack.App.GetLibraryBooks():\n        assert ComicRack.App.GetBook(book.FilePath) is book\n        book.Title = book.ShadowSeries + ' #' + book.ShadowNumber\n        if book.HasBeenRead:\n            book.Publisher = 'Read publisher'\n");
            var scoped=PluginCatalog.Discover(scopes);
            if(scoped.Count!=3||scoped.Any(c=>!c.Supported))throw new InvalidOperationException("Multiple original hook annotations were not split.");
            book.Path=Path.Combine(directory,"book.cbz");book.Number="1";book.Read=true;
            var libraryRequest=ScriptPlans.Snapshot(scoped.Single(c=>c.Hook=="Library"),new[]{book});
            var libraryOutput=await ScriptWorker.RunAsync(libraryRequest);
            var scopePlans=ScriptPlans.Preview(libraryRequest,libraryOutput,new[]{book});
            if(scopePlans.Single().Changes.Count!=2)throw new InvalidOperationException("Python scoped host metadata query failed.");
            DataManager.ApplyLocal(book,scopePlans.Single());
            if(book.Title!="Fixture #1"||book.Publisher!="Read publisher")throw new InvalidOperationException("Python original property aliases failed.");
            DataManager.UndoLocal(book,scopePlans.Single());
            bool rejected=false;
            try{await ScriptWorker.RunAsync(ScriptPlans.Snapshot(scoped.Single(c=>c.Hook=="Books"),new[]{book}));}catch(InvalidOperationException){rejected=true;}
            if(!rejected)throw new InvalidOperationException("Selected-books command was incorrectly offered an entire-library host snapshot.");
            File.WriteAllText(scopes,"#@Name Unsupported write\n#@Hook Books\ndef run(books):\n    books[0].HasBeenRead = False\n");
            bool unsupportedWrite=false;
            try{await ScriptWorker.RunAsync(ScriptPlans.Snapshot(PluginCatalog.Discover(scopes).Single(),new[]{book}));}catch(InvalidOperationException){unsupportedWrite=true;}
            if(!unsupportedWrite)throw new InvalidOperationException("Unsupported reading-state write was silently ignored.");
            File.WriteAllText(scopes,"#@Name Generated list\n#@Hook CreateBookList\n#@PCount 2\ndef run(books,a,b):\n    return [x for x in reversed(books) if x.ShadowSeries.startswith(a) and x.Number != b]\n");
            var second=new LibraryBook{Series="Fixture Two",Number="2",Path="/fixture/two.cbz"};
            var unrelated=new LibraryBook{Series="Other",Number="3",Path="/fixture/three.cbz"};
            var listTargets=new[]{book,second,unrelated};
            var listRequest=ScriptPlans.Snapshot(PluginCatalog.Discover(scopes).Single(),listTargets) with {ParameterA="Fixture",ParameterB="3"};
            var listIds=ScriptPlans.ValidateList(listRequest,await ScriptWorker.RunListAsync(listRequest),listTargets);
            if(!listIds.SequenceEqual(new[]{second.Id,book.Id}))throw new InvalidOperationException("Python list hook order or parameters failed.");
            File.WriteAllText(scopes,"#@Hook Startup\ndef start():\n    assert ComicRack.Localize('x','y','ok') == 'ok'\n#@Hook Shutdown\ndef stop(closing):\n    return not closing\n#@Hook ConfigScript\ndef configure():\n    pass\n#@Hook BookOpened\ndef opened(book):\n    book.Title='Opened'\n#@Hook NewBooks\ndef newbooks(books):\n    for book in books:\n        book.Title='NewBooks'\n");
            var events=PluginCatalog.Discover(scopes);
            foreach(var command in events.Where(c=>c.Hook is "Startup" or "Shutdown" or "ConfigScript")){
                bool allow=await ScriptWorker.RunEventAsync(ScriptPlans.Snapshot(command,Array.Empty<LibraryBook>()));
                if(allow!=(command.Hook!="Shutdown"))throw new InvalidOperationException("Python lifecycle result: "+command.Hook);
            }
            foreach(var command in events.Where(c=>c.Hook is "BookOpened" or "NewBooks")){
                var eventRequest=ScriptPlans.Snapshot(command,new[]{book});
                var eventPlans=ScriptPlans.Preview(eventRequest,await ScriptWorker.RunAsync(eventRequest),new[]{book});
                if(eventPlans.Single().Changes.Single().After!=(command.Hook=="BookOpened"?"Opened":"NewBooks"))throw new InvalidOperationException("Python metadata event failed: "+command.Hook);
            }
            File.WriteAllText(scopes,"#@Hook NetSearch\ndef search(hint,text,limit):\n    return {hint:'https://example.com/'+text}\n#@Hook ComicInfoHtml\ndef info(books):\n    return '<p>'+books[0].Series+'</p>'\n#@Hook QuickOpenHtml\ndef quick(books):\n    return '<b>'+books[0].Number+'</b>'\n");
            var providers=PluginCatalog.Discover(scopes);
            var searchRequest=ScriptPlans.Snapshot(providers.Single(c=>c.Hook=="NetSearch"),Array.Empty<LibraryBook>()) with {ParameterA="Series",ParameterB="Batman"};
            if((await ScriptWorker.RunSearchAsync(searchRequest)).Single()!=new ScriptSearchLink("Series","https://example.com/Batman"))throw new InvalidOperationException("Python search provider failed.");
            foreach(string hook in new[]{"ComicInfoHtml","QuickOpenHtml"}){
                var htmlRequest=ScriptPlans.Snapshot(providers.Single(c=>c.Hook==hook),new[]{book});
                if(await ScriptWorker.RunHtmlAsync(htmlRequest)!=(hook=="ComicInfoHtml"?"<p>Fixture</p>":"<b>1</b>"))throw new InvalidOperationException("Python HTML provider failed: "+hook);
            }
            File.WriteAllText(scopes,"#@Hook ParseComicPath\ndef parse(path,proposed):\n    assert path.endswith('.cbz')\n    proposed.Series='Parsed fixture'\n    proposed.Number='8'\n");
            var parsedBook=new LibraryBook{Path="/fixture/Original 2.cbz",Series="Original",Number="2"};
            var parseRequest=ScriptPlans.Snapshot(PluginCatalog.Discover(scopes).Single(),new[]{parsedBook});
            var parsePlans=ScriptPlans.Preview(parseRequest,await ScriptWorker.RunAsync(parseRequest),new[]{parsedBook});
            DataManager.ApplyLocal(parsedBook,parsePlans.Single());
            if(parsedBook.Series!="Parsed fixture"||parsedBook.Number!="8")throw new InvalidOperationException("Python original filename parser failed.");
            File.WriteAllText(scopes,"#@Hook ReaderResized\ndef resize(width,height):\n    ComicRack.ComicDisplay.TwoPageDisplay = width > height\n");
            var resizeRequest=ScriptPlans.Snapshot(PluginCatalog.Discover(scopes).Single(),Array.Empty<LibraryBook>()) with{ReaderWidth=1200,ReaderHeight=800};
            if(!await ScriptWorker.RunEventAsync(resizeRequest)||await ScriptWorker.RunEventAsync(resizeRequest with{ReaderWidth=800,ReaderHeight=1200,TwoPageDisplay=true}))
                throw new InvalidOperationException("Python reader resize hook failed.");
            File.WriteAllText(scopes,"class Panel(UIControl):\n    def ShowInfo(self, books):\n        self.AddHeading('Fixture information')\n        self.AddField('Series', books[0].Series)\n        self.AddLink('Details','https://example.com/')\n#@Hook ComicInfoUI, QuickOpenUI\ndef panel():\n    return Panel()\n#@Hook DrawThumbnailOverlay\ndef draw(book, graphics, bounds, flags):\n    graphics.FillRectangle('#FF0000',0,0,10,10)\n    graphics.DrawRectangle('#FFFFFF',0,0,bounds.Width,bounds.Height)\n    graphics.DrawText('#FFFFFF',book.Number,2,12,12)\n");
            var visuals=PluginCatalog.Discover(scopes);
            foreach(var command in visuals.Where(c=>c.Hook is "ComicInfoUI" or "QuickOpenUI")){
                var rows=await ScriptWorker.RunPanelAsync(ScriptPlans.Snapshot(command,new[]{book}));
                if(rows.Count!=3||rows[1]!=new PluginPanelRow("Field","Series","Fixture"))throw new InvalidOperationException("Python native information panel failed: "+command.Hook);
            }
            var overlayRequest=ScriptPlans.Snapshot(visuals.Single(c=>c.Hook=="DrawThumbnailOverlay"),new[]{book});
            var overlays=await ScriptWorker.RunOverlayAsync(overlayRequest);
            using(var bitmap=SkiaSharp.SKBitmap.Decode(PluginVisualRenderer.Overlay(null,overlays.Single().Marks,160,240)))
                if(bitmap.GetPixel(5,5)!=SkiaSharp.SKColors.Red)throw new InvalidOperationException("Python overlay pixel rendering failed.");
            string xmlDefinition=Path.Combine(directory,"legacy-commands.xml");
            File.WriteAllText(scopes,"def update(books):\n    books[0].Title='XML command'\n");
            File.WriteAllText(xmlDefinition,"""<ArrayOfCommand xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><Command xsi:type="PythonCommand" Hook="Books"><Method>update</Method><ScriptFile>scopes.py</ScriptFile></Command></ArrayOfCommand>""");
            var xmlCommand=PluginCatalog.DiscoverXml(xmlDefinition).Single();
            var xmlRequest=ScriptPlans.Snapshot(xmlCommand,new[]{book});
            var xmlPlans=ScriptPlans.Preview(xmlRequest,await ScriptWorker.RunAsync(xmlRequest),new[]{book});
            if(xmlPlans.Single().Changes.Single().After!="XML command")throw new InvalidOperationException("Original XML-defined Python command failed.");
            File.WriteAllText(scopes,"#@Hook NewBooks\ndef create(books):\n    b = ComicRack.App.AddNewBook(False)\n    b.Series='New fixture'\n    b.Number='1'\n");
            var newRequest=ScriptPlans.Snapshot(PluginCatalog.Discover(scopes).Single(),Array.Empty<LibraryBook>());
            var newResults=await ScriptWorker.RunAsync(newRequest);
            var newRecords=ScriptPlans.PreviewNewBooks(newRequest,newResults,Array.Empty<LibraryBook>());
            if(newRecords.Single().Series!="New fixture"||newRecords.Single().Number!="1")throw new InvalidOperationException("Python AddNewBook failed.");
            File.WriteAllText(scopes,"#@Hook Books\ndef update(books):\n    b=books[0]\n    b.SetCustomValue('Status','Read, reviewed=yes')\n    assert b.GetCustomValue('status')=='Read, reviewed=yes'\n    b.SetCustomValue('Temporary','remove')\n    b.DeleteCustomValue('temporary')\n");
            var customRequest=ScriptPlans.Snapshot(PluginCatalog.Discover(scopes).Single(),new[]{book});
            var customPlans=ScriptPlans.Preview(customRequest,await ScriptWorker.RunAsync(customRequest),new[]{book});
            DataManager.ApplyLocal(book,customPlans.Single());
            if(CustomMetadata.Get(book.Field(CustomMetadata.Field),"STATUS")!="Read, reviewed=yes"||CustomMetadata.Get(book.Field(CustomMetadata.Field),"Temporary")!=null)throw new InvalidOperationException("Python original custom value methods failed.");
            DataManager.UndoLocal(book,customPlans.Single());
            Console.WriteLine("Python metadata, lists, events, providers, native panels, overlay, XML, new books and custom value hooks passed.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{Directory.Delete(directory,true);}
    }
}
public sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if(desktop.Args?.Contains("--smoke-data-manager")==true)
            {
                var library=new LocalLibrary{Books=new(){new LibraryBook{Series="Fixture",Publisher="Original"}}};
                var manager=new DataManagerWindow(library,library.Books,()=>{});
                desktop.MainWindow=manager;
                manager.Opened+=(_,_)=>Dispatcher.UIThread.Post(async()=>{
                    int exit=0;
                    try{await manager.SmokeCheck();}
                    catch(Exception ex){Console.Error.WriteLine(ex);exit=1;}
                    finally{desktop.Shutdown(exit);}
                });
                base.OnFrameworkInitializationCompleted();return;
            }
            if(desktop.Args?.Contains("--smoke-page-editor")==true)
            {
                string temporary=Directory.CreateTempSubdirectory("comicrack-page-smoke-").FullName;
                string path=Path.Combine(temporary,"fixture.cbz");
                using(var archive=ZipFile.Open(path,ZipArchiveMode.Create))
                for(int i=0;i<2;i++)
                using(var output=archive.CreateEntry($"page{i+1}.png").Open())
                    output.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABgAAAAgCAIAAACHPC9vAAAAJ0lEQVR4nGOUjNrCQA3ARBVTRg0aNWjUoFGDRg0aNWjUoFGDBtwgAK68AWcr1CRtAAAAAElFTkSuQmCC"));
                var editor=new PageExportWindow(path,ComicArchive.ListPages(path));
                desktop.MainWindow=editor;
                editor.Opened+=(_,_)=>Dispatcher.UIThread.Post(async()=>{
                    int exit=0;
                    try{await editor.SmokeCheck();}
                    catch(Exception ex){Console.Error.WriteLine(ex);exit=1;}
                    finally{Directory.Delete(temporary,true);desktop.Shutdown(exit);}
                });
                base.OnFrameworkInitializationCompleted();return;
            }
            if(desktop.Args?.Contains("--smoke-reader")==true)
            {
                string temporary=Directory.CreateTempSubdirectory("comicrack-reader-smoke-").FullName;
                string path=Path.Combine(temporary,"fixture.cbz");
                using(var archive=ZipFile.Open(path,ZipArchiveMode.Create))
                for(int i=0;i<4;i++)
                using(var output=archive.CreateEntry($"page{i+1}.png").Open())
                    output.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABgAAAAgCAIAAACHPC9vAAAAJ0lEQVR4nGOUjNrCQA3ARBVTRg0aNWjUoFGDRg0aNWjUoFGDBtwgAK68AWcr1CRtAAAAAElFTkSuQmCC"));
                var reader=new ReaderWindow(new LibraryBook{Path=path,Series="Reader fixture"},ComicArchive.ListPages(path),new[]{new PageMetadata(0,"FrontCover","",false)});
                desktop.MainWindow=reader;
                reader.Opened+=(_,_)=>Dispatcher.UIThread.Post(async()=>{
                    int exit=0;
                    try{await reader.SmokeCheck();}
                    catch(Exception ex){Console.Error.WriteLine(ex);exit=1;}
                    finally{Directory.Delete(temporary,true);desktop.Shutdown(exit);}
                });
                base.OnFrameworkInitializationCompleted();return;
            }
            if(desktop.Args?.Contains("--smoke-covers")==true||desktop.Args?.Contains("--smoke-plugin-visuals")==true)
            {
                string temporary=Directory.CreateTempSubdirectory("comicrack-cover-smoke-").FullName;
                string path=Path.Combine(temporary,"fixture.cbz");
                using(var archive=ZipFile.Open(path,ZipArchiveMode.Create))
                using(var output=archive.CreateEntry("page1.png").Open())
                    output.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABgAAAAgCAIAAACHPC9vAAAAJ0lEQVR4nGOUjNrCQA3ARBVTRg0aNWjUoFGDRg0aNWjUoFGDBtwgAK68AWcr1CRtAAAAAElFTkSuQmCC"));
                bool visualSmoke=desktop.Args?.Contains("--smoke-plugin-visuals")==true;
                string overlayPath=Path.Combine(temporary,"overlay.py");
                if(visualSmoke)File.WriteAllText(overlayPath,"#@Hook DrawThumbnailOverlay\ndef overlay(book,graphics,bounds,flags):\n    graphics.FillRectangle('#FF0000',0,0,20,20)\n");
                var covers=new CoverBrowserWindow(new[]{
                    new LibraryBook{Path=path,Series="Fixture",Publisher="Test",Volume="1",Number="1"},
                    new LibraryBook{Path=path,Series="Fixture",Publisher="Test",Volume="1",Number="2"}},visualSmoke?PluginCatalog.Discover(overlayPath).Single():null);
                desktop.MainWindow=covers;
                covers.Opened+=(_,_)=>Dispatcher.UIThread.Post(async()=>{
                    int exit=0;
                    try{await covers.SmokeCheck();if(visualSmoke){var panel=PluginVisualRenderer.Panel(new[]{new PluginPanelRow("Heading","","Native information"),new PluginPanelRow("Field","Series","Fixture"),new PluginPanelRow("Link","Details","https://example.com/")});if(panel is not ScrollViewer{Content:StackPanel stack}||stack.Children.Count!=3)throw new InvalidOperationException("Native graphical panel not constructed.");Console.WriteLine("Native graphical information panel and cover-browser overlay GUI passed.");}}
                    catch(Exception ex){Console.Error.WriteLine(ex);exit=1;}
                    finally{Directory.Delete(temporary,true);desktop.Shutdown(exit);}
                });
                base.OnFrameworkInitializationCompleted();return;
            }
            if(desktop.Args?.Contains("--smoke-loaded-library")==true)
            {
                // This test mode is only for explicitly prepared disposable fixtures.
                string? root=Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                if(string.IsNullOrWhiteSpace(root)||!Path.IsPathFullyQualified(root)||
                    !File.Exists(Path.Combine(root,".comicrack-package-test"))||
                    File.Exists(Path.Combine(root,"comicrack-linux","plugin-event-approvals.json")))
                    throw new InvalidOperationException("Package acceptance requires a dedicated fixture data directory.");
                var fixtureWindow=new MainWindow();
                desktop.MainWindow=fixtureWindow;
                fixtureWindow.Opened+=(_,_)=>Dispatcher.UIThread.Post(()=>{
                    int exit=0;
                    try{fixtureWindow.SmokeLoadedLibrary();}
                    catch(Exception ex){Console.Error.WriteLine(ex);exit=1;}
                    finally{desktop.Shutdown(exit);}
                });
                base.OnFrameworkInitializationCompleted();return;
            }
            bool smoke = desktop.Args?.Contains("--smoke-ui") == true;
            var window = new MainWindow(smoke,desktop.Args?.Where(a=>!a.StartsWith("--",StringComparison.Ordinal)));
            desktop.MainWindow = window;
            if (smoke) window.Opened += (_, _) =>
                Dispatcher.UIThread.Post(() => { Console.WriteLine("Desktop window opened."); desktop.Shutdown(); });
        }
        base.OnFrameworkInitializationCompleted();
    }
}
