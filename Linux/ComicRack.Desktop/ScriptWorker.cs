using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using IronPython.Hosting;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

// Partial ComicBook adapter for explicitly invoked trusted metadata scripts.
// This is not a security sandbox or a complete ComicRack host.
public sealed class ScriptComicBook
{
    private readonly ScriptBook data;
    public ScriptComicBook(ScriptBook data)=>this.data=data;
    public Guid Id=>data.Id;
    public string FilePath=>data.Path;
    public string FileName=>Path.GetFileName(data.Path);
    public string FileDirectory=>Path.GetDirectoryName(data.Path)??"";
    private string Get(string field)=>data.Fields.GetValueOrDefault(field)??"";
    private int GetInt(string field)=>int.TryParse(Get(field),NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)?n:-1;
    private void Set(string field,string? value)=>data.Fields[field]=value;
    public string Series {get=>Get("Series");set=>Set("Series",value);}
    public string Number {get=>Get("Number");set=>Set("Number",value);}
    public string Title {get=>Get("Title");set=>Set("Title",value);}
    public string AlternateSeries {get=>Get("AlternateSeries");set=>Set("AlternateSeries",value);}
    public string AlternateNumber {get=>Get("AlternateNumber");set=>Set("AlternateNumber",value);}
    public string StoryArc {get=>Get("StoryArc");set=>Set("StoryArc",value);}
    public string SeriesGroup {get=>Get("SeriesGroup");set=>Set("SeriesGroup",value);}
    public string Summary {get=>Get("Summary");set=>Set("Summary",value);}
    public string Notes {get=>Get("Notes");set=>Set("Notes",value);}
    public string Review {get=>Get("Review");set=>Set("Review",value);}
    public string Writer {get=>Get("Writer");set=>Set("Writer",value);}
    public string Penciller {get=>Get("Penciller");set=>Set("Penciller",value);}
    public string Inker {get=>Get("Inker");set=>Set("Inker",value);}
    public string Colorist {get=>Get("Colorist");set=>Set("Colorist",value);}
    public string Letterer {get=>Get("Letterer");set=>Set("Letterer",value);}
    public string CoverArtist {get=>Get("CoverArtist");set=>Set("CoverArtist",value);}
    public string Editor {get=>Get("Editor");set=>Set("Editor",value);}
    public string Translator {get=>Get("Translator");set=>Set("Translator",value);}
    public string Publisher {get=>Get("Publisher");set=>Set("Publisher",value);}
    public string Imprint {get=>Get("Imprint");set=>Set("Imprint",value);}
    public string Genre {get=>Get("Genre");set=>Set("Genre",value);}
    public string Web {get=>Get("Web");set=>Set("Web",value);}
    public string LanguageISO {get=>Get("LanguageISO");set=>Set("LanguageISO",value);}
    public string Format {get=>Get("Format");set=>Set("Format",value);}
    public string AgeRating {get=>Get("AgeRating");set=>Set("AgeRating",value);}
    public string Characters {get=>Get("Characters");set=>Set("Characters",value);}
    public string Teams {get=>Get("Teams");set=>Set("Teams",value);}
    public string MainCharacterOrTeam {get=>Get("MainCharacterOrTeam");set=>Set("MainCharacterOrTeam",value);}
    public string Locations {get=>Get("Locations");set=>Set("Locations",value);}
    public string ScanInformation {get=>Get("ScanInformation");set=>Set("ScanInformation",value);}
    public string Tags {get=>Get("Tags");set=>Set("Tags",value);}
    public string BlackAndWhite {get=>Get("BlackAndWhite");set=>Set("BlackAndWhite",value);}
    public string Manga {get=>Get("Manga");set=>Set("Manga",value);}
    public int Count {get=>GetInt("Count");set=>Set("Count",value.ToString(CultureInfo.InvariantCulture));}
    public int Volume {get=>GetInt("Volume");set=>Set("Volume",value.ToString(CultureInfo.InvariantCulture));}
    public int AlternateCount {get=>GetInt("AlternateCount");set=>Set("AlternateCount",value.ToString(CultureInfo.InvariantCulture));}
    public int Year {get=>GetInt("Year");set=>Set("Year",value.ToString(CultureInfo.InvariantCulture));}
    public int Month {get=>GetInt("Month");set=>Set("Month",value.ToString(CultureInfo.InvariantCulture));}
    public int Day {get=>GetInt("Day");set=>Set("Day",value.ToString(CultureInfo.InvariantCulture));}
    public int PageCount {get=>GetInt("PageCount");set=>Set("PageCount",value.ToString(CultureInfo.InvariantCulture));}
    public int PreferredFrontCover {get=>GetInt("PreferredFrontCover");set=>Set("PreferredFrontCover",value.ToString(CultureInfo.InvariantCulture));}
    public float CommunityRating {get=>float.TryParse(Get("CommunityRating"),NumberStyles.Float,CultureInfo.InvariantCulture,out float f)?f:0;set=>Set("CommunityRating",value.ToString(CultureInfo.InvariantCulture));}
}

internal static class ScriptWorker
{
    public static int Execute(string inputPath,string outputPath)
    {
        try{
            var request=JsonSerializer.Deserialize<ScriptInput>(File.ReadAllText(inputPath))??throw new InvalidDataException("Missing request.");
            var command=PluginCatalog.Discover(request.ScriptPath).SingleOrDefault(c=>c.Method==request.Method&&c.Supported)
                ??throw new InvalidDataException("Supported script hook not found.");
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            System.Text.Encoding.RegisterProvider(new LegacyDefaultEncoding());
            Console.InputEncoding=new System.Text.UTF8Encoding(false);
            Console.OutputEncoding=new System.Text.UTF8Encoding(false);
            var runtime=Python.CreateRuntime();
            runtime.IO.SetInput(Console.OpenStandardInput(),System.Text.Encoding.UTF8);
            runtime.IO.SetOutput(Console.OpenStandardOutput(),System.Text.Encoding.UTF8);
            runtime.IO.SetErrorOutput(Console.OpenStandardError(),System.Text.Encoding.UTF8);
            var engine=Python.GetEngine(runtime);
            var dir=Path.GetDirectoryName(command.Path)!;
            var stdlib=Path.Combine(AppContext.BaseDirectory,"Lib");
            engine.SetSearchPaths(new[]{dir,stdlib}.Concat(engine.GetSearchPaths()).Where(Directory.Exists).Distinct().ToArray());
            engine.Runtime.LoadAssembly(typeof(ScriptComicBook).Assembly);
            var scope=engine.CreateScope();
            scope.SetVariable("ScriptPath",dir);
            scope.SetVariable("__file__",command.Path);
            engine.ExecuteFile(command.Path,scope);
            // Python-native objects avoid the DLR's Windows COM binder for CLR members.
            var numbers=new HashSet<string>(StringComparer.Ordinal){"Count","Volume","AlternateCount","Year","Month","Day","PageCount","PreferredFrontCover"};
            string Quote(string? s)=>"u"+JsonSerializer.Serialize(s??"");
            string Literal(string field,string? value)
            {
                if(numbers.Contains(field))return int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)?n.ToString(CultureInfo.InvariantCulture):"-1";
                if(field=="CommunityRating")return decimal.TryParse(value,NumberStyles.Number,CultureInfo.InvariantCulture,out var rating)?rating.ToString(CultureInfo.InvariantCulture):"0.0";
                return Quote(value);
            }
            var source=new System.Text.StringBuilder("class _CRBook:\n    pass\n_cr_books = []\n");
            foreach(var book in request.Books)
            {
                source.AppendLine("_cr_book = _CRBook()");
                source.AppendLine("_cr_book.Id = "+Quote(book.Id.ToString()));
                source.AppendLine("_cr_book.FilePath = "+Quote(book.Path));
                source.AppendLine("_cr_book.FileName = "+Quote(Path.GetFileName(book.Path)));
                source.AppendLine("_cr_book.FileDirectory = "+Quote(Path.GetDirectoryName(book.Path)));
                foreach(string field in MetadataFields.All)
                    source.AppendLine("_cr_book."+field+" = "+Literal(field,book.Fields.GetValueOrDefault(field)));
                source.AppendLine("_cr_books.append(_cr_book)");
            }
            source.AppendLine(command.Method+"(_cr_books)");
            // Read fields in Python, then return ordinary Python tuples to the host.
            source.AppendLine("_cr_result = [(b.Id, b.FilePath, [getattr(b, f) for f in ["+
                string.Join(",",MetadataFields.All.Select(Quote))+"]]) for b in _cr_books]");
            engine.Execute(source.ToString(),scope);
            var outputRows=(System.Collections.IEnumerable)scope.GetVariable("_cr_result");
            int index=0;
            foreach(var value in outputRows)
            {
                var row=((System.Collections.IEnumerable)value!).Cast<object?>().ToArray();
                if(index>=request.Books.Count||row.Length!=3)throw new InvalidDataException("Unexpected script records.");
                var book=request.Books[index++];
                if(Convert.ToString(row[0],CultureInfo.InvariantCulture)!=book.Id.ToString()||Convert.ToString(row[1],CultureInfo.InvariantCulture)!=book.Path)
                    throw new InvalidDataException("Script changed identity or path.");
                var fields=((System.Collections.IEnumerable)row[2]!).Cast<object?>().ToArray();
                if(fields.Length!=MetadataFields.All.Length)throw new InvalidDataException("Unexpected script metadata fields.");
                for(int i=0;i<fields.Length;i++){
                    string field=MetadataFields.All[i];
                    string? before=book.Fields.GetValueOrDefault(field);
                    string? after=fields[i]==null?null:Convert.ToString(fields[i],CultureInfo.InvariantCulture);
                    if(numbers.Contains(field)){
                        int baseline=int.TryParse(before,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)?n:-1;
                        if(after==baseline.ToString(CultureInfo.InvariantCulture))continue;
                    }else if(field=="CommunityRating"){
                        decimal baseline=decimal.TryParse(before,NumberStyles.Number,CultureInfo.InvariantCulture,out var rating)?rating:0;
                        if(decimal.TryParse(after,NumberStyles.Number,CultureInfo.InvariantCulture,out var actual)&&actual==baseline)continue;
                    }else if(after==(before??""))continue;
                    book.Fields[field]=after;
                }
            }
            if(index!=request.Books.Count)throw new InvalidDataException("Script removed book records.");
            File.WriteAllText(outputPath,JsonSerializer.Serialize(request.Books));
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }

    private static async Task<string> Drain(StreamReader reader)
    {
        char[] buffer=new char[4096];int read;var text=new System.Text.StringBuilder();
        while((read=await reader.ReadAsync(buffer))>0)
            if(text.Length<8192)text.Append(buffer,0,Math.Min(read,8192-text.Length));
        return text.ToString();
    }
    public static async Task<IReadOnlyList<ScriptBook>> RunAsync(ScriptInput request,CancellationToken token=default)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        string dir=Directory.CreateTempSubdirectory("comicrack-script-").FullName;
        try{
            string input=Path.Combine(dir,"input.json"),output=Path.Combine(dir,"output.json");
            await File.WriteAllTextAsync(input,JsonSerializer.Serialize(request),token);
            string executable=Environment.ProcessPath??throw new InvalidOperationException("Cannot locate application executable.");
            var info=new ProcessStartInfo(executable){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=dir};
            if(Path.GetFileNameWithoutExtension(executable)=="dotnet")info.ArgumentList.Add(typeof(ScriptWorker).Assembly.Location);
            foreach(string arg in new[]{"--script-worker",input,output})info.ArgumentList.Add(arg);
            using var process=Process.Start(info)??throw new IOException("Cannot start script worker.");
            var stdout=Drain(process.StandardOutput);var stderr=Drain(process.StandardError);
            try{
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(stdout,stderr).WaitAsync(timeout.Token);
            }
            catch(OperationCanceledException){
                if(!process.HasExited)process.Kill(entireProcessTree:true);
                if(token.IsCancellationRequested)throw;
                throw new TimeoutException("Script exceeded two minutes.");
            }
            if(process.ExitCode!=0)throw new InvalidOperationException("Script failed: "+await stderr);
            var file=new FileInfo(output);
            if(!file.Exists||file.Length>128L*1024*1024)throw new InvalidDataException("Script result missing or too large.");
            return JsonSerializer.Deserialize<List<ScriptBook>>(await File.ReadAllTextAsync(output,token))??throw new InvalidDataException("Empty result.");
        }finally{Directory.Delete(dir,true);}
    }
}

// IronPython 2 requests Windows' ANSI code page by number 0. Linux uses UTF-8.
internal sealed class LegacyDefaultEncoding : System.Text.EncodingProvider
{
    public override System.Text.Encoding? GetEncoding(int codepage)=>codepage==0?System.Text.Encoding.UTF8:null;
    public override System.Text.Encoding? GetEncoding(string name)=>name=="0"?System.Text.Encoding.UTF8:null;
}
