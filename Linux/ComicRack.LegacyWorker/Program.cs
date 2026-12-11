using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using IronPython.Hosting;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.LegacyWorker;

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
    public static int Main(string[] args)=>args.Length==2?Execute(args[0],args[1]):2;
    public static int Execute(string inputPath,string outputPath)
    {
        try{
            var request=JsonSerializer.Deserialize<ScriptInput>(File.ReadAllText(inputPath))??throw new InvalidDataException("Missing request.");
            var command=PluginCatalog.Discover(request.DefinitionPath??request.ScriptPath).SingleOrDefault(c=>c.Path==request.ScriptPath&&c.Method==request.Method&&c.Hook==request.Hook&&c.Supported)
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

            // Python-native objects avoid the DLR's Windows COM binder for CLR members.
            var numbers=new HashSet<string>(StringComparer.Ordinal){"Count","Volume","AlternateCount","Year","Month","Day","PageCount","PreferredFrontCover"};
            string Quote(string? s)=>"u"+JsonSerializer.Serialize(s??"");
            string Literal(string field,string? value)
            {
                if(numbers.Contains(field))return int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)?n.ToString(CultureInfo.InvariantCulture):"-1";
                if(field is "CommunityRating" or "Rating" or "BookPrice")return decimal.TryParse(value,NumberStyles.Number,CultureInfo.InvariantCulture,out var rating)?rating.ToString(CultureInfo.InvariantCulture):"0.0";
                return Quote(value);
            }
            var source=new System.Text.StringBuilder("""
                class _CRBook:
                    def __setattr__(self, name, value):
                        if self.__dict__.get('_cr_ready', False) and name not in _cr_fields:
                            raise NotImplementedError('Unsupported or read-only comic property: ' + name)
                        self.__dict__[name] = value
                    def _custom(self):
                        values={}
                        for entry in self.CustomValuesStore.split(','):
                            if not entry:
                                continue
                            key,value=entry.split('=')
                            key=key.replace('&#61;','=').replace('&#44;',',')
                            value=value.replace('&#61;','=').replace('&#44;',',')
                            values[key.lower()]=(key,value)
                        return values
                    def GetCustomValue(self,key):
                        value=self._custom().get(key.lower())
                        return value[1] if value is not None else None
                    def SetCustomValue(self,key,value):
                        if not key:
                            return
                        values=self._custom()
                        if not value:
                            values.pop(key.lower(),None)
                        else:
                            key,value=unicode(key),unicode(value)
                            if any(token in key or token in value for token in ('&#61;','&#44;')):
                                raise ValueError('Literal legacy escape tokens cannot roundtrip')
                            values[key.lower()]=(key,value)
                        def encode(x):
                            return x.replace('=','&#61;').replace(',','&#44;')
                        self.CustomValuesStore=u''.join(u','+encode(k)+u'='+encode(v) for k,v in sorted(values.values()))
                    def DeleteCustomValue(self,key):
                        self.SetCustomValue(key,None)
                    def __getattr__(self, name):
                        if name.startswith('Shadow') and name[6:] in self.__dict__:
                            return getattr(self, name[6:])
                        if name == 'Caption' or name == 'CaptionWithoutTitle':
                            return self.Series + ' #' + self.Number + ((' - ' + self.Title) if name == 'Caption' and self.Title else '')
                        if name == 'ReadPercentage':
                            return 100 if self.HasBeenRead else min(99, 100 * (self.LastPageRead + 1) // self.PageCount) if self.HasBeenOpened and self.PageCount > 0 else 0
                        raise AttributeError(name)
                class _CRApplication:
                    def GetLibraryBooks(self):
                        if _cr_hook not in ('Library','CreateBookList','NewBooks'):
                            raise NotImplementedError('Full library snapshot available only in Library hook')
                        return list(_cr_books) + list(_cr_new_books)
                    def AddNewBook(self, showDialog=False):
                        if _cr_hook != 'NewBooks' or showDialog:
                            raise NotImplementedError('Fileless creation is only available in NewBooks')
                        if len(_cr_new_books) >= 101:
                            raise ValueError('NewBooks record limit reached')
                        book = _CRBook()
                        book.Id = _cr_available_ids[len(_cr_new_books)]
                        book.FilePath = book.FileName = book.FileDirectory = ''
                        book.HasBeenRead = book.HasBeenOpened = False
                        book.LastPageRead = book.CurrentPage = book.BookmarkCount = book.OpenedCount = book.FrontCoverPageIndex = 0
                        book.FileNameWithExtension = book.FileFormat = ''
                        book.IsLinked = book.FileIsMissing = False
                        book.FileSize = -1
                        for field in _cr_fields:
                            setattr(book, field, -1 if field in _cr_numeric_fields else 0.0 if field in ('CommunityRating','Rating','BookPrice') else u'')
                        book._cr_ready = True
                        _cr_new_books.append(book)
                        return book
                    def GetBook(self, path):
                        for book in _cr_books:
                            if book.FilePath == path:
                                return book
                        return None
                    def GetComicFields(self):
                        return dict((field, field) for field in _cr_fields)
                    def ReadInternet(self, url):
                        import urllib2, urlparse
                        if urlparse.urlparse(url).scheme not in ("http","https"):
                            raise ValueError("Only HTTP(S) is supported")
                        response = urllib2.urlopen(url, timeout=30)
                        try:
                            data = response.read(8*1024*1024+1)
                            if len(data)>8*1024*1024:
                                raise ValueError("Plugin response exceeds 8 MiB")
                            return data.decode("utf-8","replace")
                        finally:
                            response.close()
                    ProductVersion = 'unknown'
                class _CRDisplay:
                    def __setattr__(self,name,value):
                        if name != "TwoPageDisplay":
                            raise NotImplementedError("Unsupported native reader property: "+name)
                        self.__dict__[name]=bool(value)
                class UIControl:
                    def __init__(self):
                        self.rows = []
                    def Clear(self):
                        self.rows = []
                    def _add(self, kind, label, value):
                        if len(self.rows) >= 200:
                            raise ValueError('Panel row limit reached')
                        self.rows.append((kind, unicode(label), unicode(value)))
                    def AddHeading(self, text):
                        self._add('Heading', '', text)
                    def AddText(self, text):
                        self._add('Text', '', text)
                    def AddField(self, label, value):
                        self._add('Field', label, value)
                    def AddLink(self, label, url):
                        self._add('Link', label, url)
                class _CROverlay:
                    def __init__(self):
                        self.marks = []
                    def _add(self, mark):
                        if len(self.marks) >= 100:
                            raise ValueError('Overlay command limit reached')
                        self.marks.append(mark)
                    def FillRectangle(self, color, x, y, w, h):
                        self._add(('FillRectangle', x,y,w,h,color,'',12))
                    def DrawRectangle(self, color, x, y, w, h):
                        self._add(('DrawRectangle', x,y,w,h,color,'',12))
                    def DrawText(self, color, text, x, y, fontSize=12):
                        self._add(('DrawText', x,y,0,0,color,text,fontSize))
                class _CRBounds:
                    def __init__(self,w,h):
                        self.X = self.Y = 0
                        self.Width, self.Height = w,h
                class _CRHost:
                    App = _CRApplication()
                    ComicDisplay = _CRDisplay()
                    def Localize(self, resourceKey, elementKey, text):
                        return text
                ComicRack = _CRHost()
                _cr_books = []
                _cr_new_books = []
                """);
            source.AppendLine();
            source.AppendLine("_cr_hook = "+Quote(request.Hook));
            string version=typeof(ScriptWorker).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute),false).OfType<System.Reflection.AssemblyInformationalVersionAttribute>().Single().InformationalVersion.Split('+')[0];
            source.AppendLine("ComicRack.App.ProductVersion = "+Quote(version));
            source.AppendLine("ComicRack.CommandPath = "+Quote(request.ScriptPath));
            source.AppendLine("ComicRack.LibraryPaths = ["+string.Join(",",(request.LibraryPaths??Array.Empty<string>()).Select(Quote))+"]");
            source.AppendLine("ComicRack.ComicDisplay.TwoPageDisplay = "+(request.TwoPageDisplay?"True":"False"));
            source.AppendLine("_cr_fields = ["+string.Join(",",MetadataFields.All.Select(Quote))+"]");
            source.AppendLine("_cr_numeric_fields = ["+string.Join(",",numbers.Select(Quote))+"]");
            var allocatedIds=request.Hook=="NewBooks"?Enumerable.Range(0,101).Select(_=>Guid.NewGuid()).ToHashSet():new HashSet<Guid>();
            source.AppendLine("_cr_available_ids = ["+string.Join(",",allocatedIds.Select(id=>Quote(id.ToString())))+"]");
            foreach(var book in request.Books)
            {
                source.AppendLine("_cr_book = _CRBook()");
                source.AppendLine("_cr_book.Id = "+Quote(book.Id.ToString()));
                string filePath=book.Path.StartsWith("unlinked:",StringComparison.Ordinal)?"":book.Path;
                source.AppendLine("_cr_book.FilePath = "+Quote(filePath));
                source.AppendLine("_cr_book.FileName = "+Quote(Path.GetFileName(filePath)));
                source.AppendLine("_cr_book.FileDirectory = "+Quote(Path.GetDirectoryName(filePath)));
                source.AppendLine("_cr_book.HasBeenRead = "+(book.Read?"True":"False"));
                bool opened=book.RecordedOpen??(book.Read||book.LastPage>0||book.FurthestPageRead>0||book.OpenedCount>0);
                source.AppendLine("_cr_book.HasBeenOpened = "+(opened?"True":"False"));
                source.AppendLine("_cr_book.LastPageRead = "+(book.FurthestPageRead??book.LastPage).ToString(CultureInfo.InvariantCulture));
                source.AppendLine("_cr_book.CurrentPage = "+book.LastPage.ToString(CultureInfo.InvariantCulture));
                source.AppendLine("_cr_book.BookmarkCount = "+book.BookmarkCount.ToString(CultureInfo.InvariantCulture));
                source.AppendLine("_cr_book.OpenedCount = "+(book.OpenedCount??(opened?1:0)).ToString(CultureInfo.InvariantCulture));
                source.AppendLine("_cr_book.FileNameWithExtension = "+Quote(Path.GetFileName(filePath)));
                source.AppendLine("_cr_book.FileFormat = "+Quote(Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant()));
                source.AppendLine("_cr_book.IsLinked = "+(filePath.Length>0?"True":"False"));
                source.AppendLine("_cr_book.FileIsMissing = "+(filePath.Length>0&&!File.Exists(filePath)?"True":"False"));
                source.AppendLine("_cr_book.FrontCoverPageIndex = "+(int.TryParse(book.Fields.GetValueOrDefault("PreferredFrontCover"),out var coverIndex)&&coverIndex>=0?coverIndex:0).ToString(CultureInfo.InvariantCulture));
                source.AppendLine("_cr_book.FileSize = "+(book.FileSize??-1).ToString(CultureInfo.InvariantCulture));
                foreach(string field in MetadataFields.All)
                    source.AppendLine("_cr_book."+field+" = "+Literal(field,book.Fields.GetValueOrDefault(field)));
                source.AppendLine("_cr_book._cr_ready = True");
                source.AppendLine("_cr_books.append(_cr_book)");
            }
            engine.Execute(source.ToString(),scope);
            engine.ExecuteFile(command.Path,scope);
            source.Clear();
            if(request.Hook is "ComicInfoUI" or "QuickOpenUI"){
                engine.Execute("_cr_panel = "+command.Method+"()\n_cr_panel.ShowInfo(_cr_books)\n_cr_rows = _cr_panel.rows",scope);
                var rows=((System.Collections.IEnumerable)scope.GetVariable("_cr_rows")).Cast<object>().Take(201).Select(row=>{
                    var f=((System.Collections.IEnumerable)row).Cast<object>().ToArray();
                    if(f.Length!=3)throw new InvalidDataException("Invalid native panel row.");
                    return new PluginPanelRow(Convert.ToString(f[0])??"",Convert.ToString(f[1])??"",Convert.ToString(f[2])??"");
                }).ToArray();
                File.WriteAllText(outputPath,JsonSerializer.Serialize(PluginVisuals.ValidatePanel(rows)));return 0;
            }
            if(request.Hook=="DrawThumbnailOverlay"){
                engine.Execute("_cr_overlays = []\nfor _cr_book in _cr_books:\n    _cr_canvas = _CROverlay()\n    "+command.Method+"(_cr_book,_cr_canvas,_CRBounds("+request.OverlayWidth+","+request.OverlayHeight+"),"+request.OverlayFlags+")\n    _cr_overlays.append((_cr_book.Id,_cr_canvas.marks))",scope);
                var rows=((System.Collections.IEnumerable)scope.GetVariable("_cr_overlays")).Cast<object>().Take(request.Books.Count+1).Select(row=>{
                    var f=((System.Collections.IEnumerable)row).Cast<object>().ToArray();
                    var marks=((System.Collections.IEnumerable)f[1]).Cast<object>().Take(101).Select(mark=>{
                        var m=((System.Collections.IEnumerable)mark).Cast<object>().ToArray();
                        if(m.Length!=8)throw new InvalidDataException("Invalid native overlay mark.");
                        return new PluginOverlayMark(Convert.ToString(m[0])??"",Convert.ToInt32(m[1]),Convert.ToInt32(m[2]),Convert.ToInt32(m[3]),Convert.ToInt32(m[4]),Convert.ToString(m[5])??"",Convert.ToString(m[6])??"",Convert.ToInt32(m[7]));
                    }).ToList();
                    return new PluginOverlayResult(Guid.Parse(Convert.ToString(f[0])!),marks);
                }).ToArray();
                File.WriteAllText(outputPath,JsonSerializer.Serialize(PluginVisuals.ValidateOverlay(request,rows)));return 0;
            }
            if(request.Hook=="ReaderResized"){
                engine.Execute(command.Method+"("+request.ReaderWidth.ToString(CultureInfo.InvariantCulture)+","+request.ReaderHeight.ToString(CultureInfo.InvariantCulture)+")",scope);
                engine.Execute("_cr_two_pages = ComicRack.ComicDisplay.TwoPageDisplay",scope);
                File.WriteAllText(outputPath,JsonSerializer.Serialize(new[]{Convert.ToBoolean(scope.GetVariable("_cr_two_pages"))}));return 0;
            }
            if(request.Hook=="ParseComicPath"){
                foreach(var book in request.Books){
                    var proposed=book.Proposed??throw new InvalidDataException("Missing filename proposal.");
                    var parser=new System.Text.StringBuilder("class _CRProposal:\n    pass\n_cr_proposed = _CRProposal()\n");
                    foreach(var field in proposed)
                        parser.AppendLine("_cr_proposed."+field.Key+" = "+(field.Key=="CoverCount"?field.Value:Literal(field.Key,field.Value)));
                    parser.AppendLine(command.Method+"("+Quote(book.Path)+", _cr_proposed)");
                    parser.AppendLine("_cr_values = [getattr(_cr_proposed, f) for f in ["+string.Join(",",proposed.Keys.Select(Quote))+"]]");
                    engine.Execute(parser.ToString(),scope);
                    var values=((System.Collections.IEnumerable)scope.GetVariable("_cr_values")).Cast<object?>().Select(x=>Convert.ToString(x,CultureInfo.InvariantCulture)).ToArray();
                    int i=0;
                    foreach(var field in proposed){
                        string? value=values[i++];
                        if(field.Key=="CoverCount"){if(value!=field.Value)throw new NotSupportedException("CoverCount is not editable through the metadata adapter.");}
                        else if(value!=field.Value)book.Fields[field.Key]=value;
                    }
                }
                File.WriteAllText(outputPath,JsonSerializer.Serialize(request.Books));return 0;
            }
            if(request.Hook=="NetSearch"){
                engine.Execute("_cr_links = "+command.Method+"("+Quote(request.ParameterA)+","+Quote(request.ParameterB)+","+request.ResultLimit.ToString(CultureInfo.InvariantCulture)+")",scope);
                engine.Execute("_cr_link_pairs = list(_cr_links.items())[:100]",scope);
                var links=((System.Collections.IEnumerable)scope.GetVariable("_cr_link_pairs")).Cast<object>().Select(pair=>{
                    var fields=((System.Collections.IEnumerable)pair).Cast<object>().ToArray();
                    return new ScriptSearchLink(Convert.ToString(fields[0],CultureInfo.InvariantCulture)??"",Convert.ToString(fields[1],CultureInfo.InvariantCulture)??"");
                }).ToArray();
                File.WriteAllText(outputPath,JsonSerializer.Serialize(links));return 0;
            }
            if(request.Hook is "ComicInfoHtml" or "QuickOpenHtml"){
                engine.Execute("_cr_html = "+command.Method+"(_cr_books)",scope);
                var html=Convert.ToString(scope.GetVariable("_cr_html"),CultureInfo.InvariantCulture)??"";
                if(html.Length>1024*1024)throw new InvalidDataException("HTML result too large.");
                File.WriteAllText(outputPath,JsonSerializer.Serialize(new[]{html}));return 0;
            }
            if(request.Hook=="CreateBookList"){
                engine.Execute("_cr_ids = [b.Id for b in "+command.Method+"(_cr_books,"+Quote(request.ParameterA)+","+Quote(request.ParameterB)+")]",scope);
                var ids=((System.Collections.IEnumerable)scope.GetVariable("_cr_ids")).Cast<object>().Select(x=>Guid.Parse(Convert.ToString(x,CultureInfo.InvariantCulture)!)).Take(request.Books.Count+1).ToArray();
                File.WriteAllText(outputPath,JsonSerializer.Serialize(ids));return 0;
            }
            if(request.Hook is "Startup" or "ConfigScript" or "Shutdown"){
                string call=command.Method+(request.Hook=="Shutdown"?"("+(request.UserClosing?"True":"False")+")":"()");
                engine.Execute("_cr_event_result = "+call,scope);
                bool allow=request.Hook!="Shutdown"||Convert.ToBoolean(scope.GetVariable("_cr_event_result"),CultureInfo.InvariantCulture);
                File.WriteAllText(outputPath,JsonSerializer.Serialize(new[]{allow}));return 0;
            }
            source.AppendLine(command.Method+(request.Hook=="BookOpened"?"(_cr_books[0])":"(_cr_books)"));
            // Read fields in Python, then return ordinary Python tuples to the host.
            source.AppendLine("_cr_result = [(b.Id, b.FilePath, [getattr(b, f) for f in ["+
                string.Join(",",MetadataFields.All.Select(Quote))+"]]) for b in _cr_books + _cr_new_books]");
            engine.Execute(source.ToString(),scope);
            var outputRows=(System.Collections.IEnumerable)scope.GetVariable("_cr_result");
            int index=0;
            foreach(var value in outputRows)
            {
                var row=((System.Collections.IEnumerable)value!).Cast<object?>().ToArray();
                if(row.Length!=3)throw new InvalidDataException("Unexpected script records.");
                if(index>=request.Books.Count){
                    if(request.Hook!="NewBooks"||!Guid.TryParse(Convert.ToString(row[0]),out var newId)||!allocatedIds.Remove(newId)||Convert.ToString(row[1])!="")
                        throw new InvalidDataException("Unexpected new script record.");
                    request.Books.Add(new ScriptBook(newId,"unlinked:"+newId,MetadataFields.All.ToDictionary(f=>f,f=>(string?)null)));
                }
                var book=request.Books[index++];
                if(Convert.ToString(row[0],CultureInfo.InvariantCulture)!=book.Id.ToString()||Convert.ToString(row[1],CultureInfo.InvariantCulture)!=(book.Path.StartsWith("unlinked:",StringComparison.Ordinal)?"":book.Path))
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
                    }else if(field is "CommunityRating" or "Rating" or "BookPrice"){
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

}

// IronPython 2 requests Windows' ANSI code page by number 0. Linux uses UTF-8.
internal sealed class LegacyDefaultEncoding : System.Text.EncodingProvider
{
    public override System.Text.Encoding? GetEncoding(int codepage)=>codepage==0?System.Text.Encoding.UTF8:null;
    public override System.Text.Encoding? GetEncoding(string name)=>name=="0"?System.Text.Encoding.UTF8:null;
}
