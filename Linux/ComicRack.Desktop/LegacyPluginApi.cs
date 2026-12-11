using ComicRack.Linux.Core;
using ComicRack.Linux.Desktop;

namespace cYo.Projects.ComicRack.Engine
{
    // Source compatibility only. This is not the original engine's ComicBook implementation.
    public sealed class ComicBook : ScriptComicBook
    {
        public ComicBook(ScriptBook data):base(data){}
        public new YesNo BlackAndWhite {get=>Enum.TryParse<YesNo>(base.BlackAndWhite,out var v)?v:YesNo.Unknown;set=>base.BlackAndWhite=value.ToString();}
        public new MangaYesNo Manga {get=>Enum.TryParse<MangaYesNo>(base.Manga,out var v)?v:MangaYesNo.Unknown;set=>base.Manga=value.ToString();}
    }
}
namespace cYo.Projects.ComicRack.Plugins.Automation
{
    using cYo.Projects.ComicRack.Engine;
    public interface IApplication
    {
        string ProductVersion {get;}
        IEnumerable<ComicBook> GetLibraryBooks();
        IEnumerable<ComicBook> ReadDatabaseBooks(string file);
        // Native portable extension: encoded page data instead of System.Drawing.Bitmap.
        byte[] GetComicPageBytes(ComicBook cb,int page);
        ComicBook AddNewBook(bool showDialog);
        ComicBook? GetBook(string file);
        IDictionary<string,string> GetComicFields();
        string ReadInternet(string url);
    }
}
namespace cYo.Projects.ComicRack.Engine.Display
{
    public interface IComicDisplay { bool TwoPageDisplay {get;set;} }
}
namespace cYo.Projects.ComicRack.Plugins
{
    using cYo.Projects.ComicRack.Engine;
    public interface IDotNetCommand {}
    public interface IBooks : IDotNetCommand { void Execute(ComicBook[] books); }
    public interface ICreateBookList : IDotNetCommand { int PCount {get;set;} IEnumerable<ComicBook> Execute(ComicBook[] books,string a,string b); }
    // Native source port: no Windows Forms control or GDI+ object is instantiated.
    public abstract class UIControl
    {
        private readonly List<PluginPanelRow> rows=new();
        public abstract void ShowInfo(ComicBook[] books);
        public void Clear()=>rows.Clear();
        public void AddHeading(string text)=>Add("Heading","",text);
        public void AddText(string text)=>Add("Text","",text);
        public void AddField(string label,string value)=>Add("Field",label,value);
        public void AddLink(string label,string url)=>Add("Link",label,url);
        private void Add(string kind,string label,string value){
            if(rows.Count>=200)throw new InvalidOperationException("Panel row limit reached.");
            rows.Add(new(kind,label,value));
        }
        internal IReadOnlyList<PluginPanelRow> Snapshot()=>PluginVisuals.ValidatePanel(rows);
    }
    public interface IComicInfoUI : IDotNetCommand { UIControl Execute(); }
    public interface IQuickOpenUI : IDotNetCommand { UIControl Execute(); }
    public sealed class OverlayCanvas
    {
        private readonly List<PluginOverlayMark> marks=new();
        public void FillRectangle(string color,int x,int y,int width,int height)=>Add(new("FillRectangle",x,y,width,height,color));
        public void DrawRectangle(string color,int x,int y,int width,int height)=>Add(new("DrawRectangle",x,y,width,height,color));
        public void DrawText(string color,string text,int x,int y,int fontSize=12)=>Add(new("DrawText",x,y,0,0,color,text,fontSize));
        private void Add(PluginOverlayMark mark){
            if(marks.Count>=100)throw new InvalidOperationException("Overlay drawing limit reached.");
            marks.Add(mark);
        }
        internal List<PluginOverlayMark> Snapshot()=>marks.ToList();
    }
    public interface IDrawThumbnailOverlay : IDotNetCommand
    {
        void Execute(ComicBook book,OverlayCanvas graphics,PluginOverlayRect bounds,int flags);
    }
    public interface IReaderResized : IDotNetCommand { void Execute(int width,int height); }
    public sealed class LegacyComicDisplay : cYo.Projects.ComicRack.Engine.Display.IComicDisplay { public bool TwoPageDisplay {get;set;} }
    public interface IParseComicPath : IDotNetCommand { void Execute(string path,ComicNameInfo proposed); }
    public interface ISearch : IDotNetCommand { Dictionary<string,string> Execute(string hint,string text,int limit); }
    public interface IComicInfoHtml : IDotNetCommand { string Execute(ComicBook[] books); }
    public interface IQuickOpenHtml : IDotNetCommand { string Execute(ComicBook[] books); }
    public interface INewBooks : IDotNetCommand { void Execute(ComicBook[] books); }
    public interface IStartup : IDotNetCommand { void Execute(); }
    public interface IShutdown : IDotNetCommand { bool Execute(bool user_is_closing); }
    public interface IConfig : IDotNetCommand { void Execute(); }
    public interface IBookOpened : IDotNetCommand { void Execute(ComicBook book); }
    public interface ILibrary : IDotNetCommand { void Execute(ComicBook[] books); }
    public interface IEditor : IDotNetCommand { void Execute(ComicBook[] books); }
    public interface IPluginConfig { IEnumerable<string> LibraryPaths {get;} }
    public interface IPluginEnvironment : IPluginConfig,ICloneable
    {
        Automation.IApplication App {get;}
        cYo.Projects.ComicRack.Engine.Display.IComicDisplay ComicDisplay {get;}
        string CommandPath {get;set;}
        string Localize(string resourceKey,string elementKey,string text);
    }
    public sealed class LegacyApplication(ComicBook[] books,string hook,List<ScriptBook> records):Automation.IApplication
    {
        private readonly List<ComicBook> created=new();
        public ComicBook AddNewBook(bool showDialog=false)
        {
            if(hook!="NewBooks"||showDialog)throw new NotSupportedException("Only noninteractive fileless creation in NewBooks is supported.");
            if(created.Count>=101)throw new InvalidOperationException("NewBooks record limit reached.");
            var id=Guid.NewGuid();var record=new ScriptBook(id,"unlinked:"+id,MetadataFields.All.ToDictionary(f=>f,f=>(string?)null));
            records.Add(record);var book=new ComicBook(record);created.Add(book);return book;
        }
        public string ReadInternet(string url)=>PluginHostNetwork.Read(url);
        public string ProductVersion=>"0.1.0-linux-preview";
        public IEnumerable<ComicBook> GetLibraryBooks()=>hook is "Library" or "CreateBookList" or "NewBooks"?books.Concat(created):throw new NotSupportedException("Full library snapshot is available only for Library commands.");
        public ComicBook? GetBook(string path)=>books.Concat(created).FirstOrDefault(b=>b.FilePath==path);
        public IEnumerable<ComicBook> ReadDatabaseBooks(string file){
            // Detached read-only-to-host snapshots: edits never flow into the active library.
            return ComicRackImport.ImportDatabase(file,"","").Books.Select(b=>new ComicBook(new ScriptBook(b.Id,b.Path,MetadataFields.All.ToDictionary(f=>f,f=>b.Field(f)),b.Read,b.LastPage,b.ScannedLength??b.ImportedFileSize,null,b.FurthestPageRead,b.OpenedCount,b.Bookmarks.Count,b.HasRecordedOpen))).ToArray();
        }
        public byte[] GetComicPageBytes(ComicBook cb,int page){
            if(!books.Contains(cb)&&!created.Contains(cb))throw new InvalidOperationException("Page access requires a comic in the current plugin snapshot.");
            if(string.IsNullOrWhiteSpace(cb.FilePath)||!File.Exists(cb.FilePath))throw new IOException("Comic file is unavailable.");
            var pages=ComicArchive.ListPages(cb.FilePath);
            if(page<0||page>=pages.Count)throw new ArgumentOutOfRangeException(nameof(page));
            if(pages[page].Size>64L*1024*1024)throw new InvalidDataException("Page exceeds portable plugin limit.");
            byte[] bytes=ComicArchive.ReadPage(cb.FilePath,pages[page]);
            if(bytes.Length>64L*1024*1024)throw new InvalidDataException("Decoded page exceeds portable plugin limit.");
            return bytes;
        }
        public IDictionary<string,string> GetComicFields()=>MetadataFields.All.ToDictionary(f=>f,f=>f);
    }
    internal sealed class LegacyEnvironment(ComicBook[] books,string hook,List<ScriptBook> records,string commandPath,string[]? paths):IPluginEnvironment
    {
        public Automation.IApplication App {get;}=new LegacyApplication(books,hook,records);
        public cYo.Projects.ComicRack.Engine.Display.IComicDisplay ComicDisplay {get;}=new LegacyComicDisplay();
        public string CommandPath {get;set;}=commandPath;
        public IEnumerable<string> LibraryPaths {get;}=paths??[];
        public object Clone()=>MemberwiseClone();
        public string Localize(string resourceKey,string elementKey,string text)=>text;
    }
    public abstract class DotNetPlugin
    {
        public abstract string Key {get;set;}
        private string? name;
        public virtual string Name {get=>name??Key;set=>name=value;}
        public virtual string? Description {get;set;}
        public virtual string? Image {get;set;}
        public virtual bool Enabled {get;set;}=true;
        protected string ScriptPath {get;private set;}="";
        protected IPluginEnvironment ComicRack {get;private set;}=null!;
        protected virtual void OnLoad(){}
        protected void Log(string message,[System.Runtime.CompilerServices.CallerMemberName]string caller="")=>Console.WriteLine($"[{Key}.{caller}] {message}");
        internal void Initialize(string folder,IPluginEnvironment environment){ScriptPath=folder;ComicRack=environment;OnLoad();}
    }
}
