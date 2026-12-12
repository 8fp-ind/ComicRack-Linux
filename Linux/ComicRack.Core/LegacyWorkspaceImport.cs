using System.Xml;
using System.Xml.Linq;

namespace ComicRack.Linux.Core;

public sealed record LegacyWorkspaceResult(BrowserWorkspace Workspace,string[] Warnings);

/// <summary>Translate the supported browser subset of original DisplayWorkspace XML, without loading WinForms objects.</summary>
public static class LegacyWorkspaceImport
{
    // Numeric column IDs are defined in the original ComicBrowserControl.AddColumns.
    private static readonly Dictionary<int,string> Columns=new(){
        [101]="Status",[1]="Series",[2]="Number",[3]="Volume",[4]="Title",[7]="PageCount",[8]="Year",
        [10]="FileName",[11]="Writer",[12]="Penciller",[15]="Rating",[17]="ReadingProgress",[19]="Genre",
        [20]="Publisher",[23]="CoverArtist",[25]="FileSize",[31]="Tags",[34]="Format",[53]="BookOwner",
        [54]="BookCondition",[55]="BookCollectionStatus",[56]="BookLocation",[57]="ISBN",
        [5]="OpenedTime",[6]="AddedTime",[13]="Inker",[14]="Colorist",[21]="Count",[22]="Letterer",[24]="Editor",
        [26]="AlternateSeries",[27]="AlternateNumber",[28]="AlternateCount",[29]="Month",[32]="Imprint",[33]="LanguageISO",
        [35]="BlackAndWhite",[36]="Manga",[38]="AgeRating",[40]="Characters",[45]="Teams",[46]="Locations",[47]="Web",
        [48]="CommunityRating",[50]="BookPrice",[51]="BookAge",[52]="BookStore",[58]="SeriesComplete",[63]="ScanInformation",
        [64]="StoryArc",[65]="SeriesGroup",[66]="MainCharacterOrTeam",[67]="Review",[68]="Day",[70]="ReleasedTime",[72]="Translator"
    };
    private static readonly Dictionary<int,int> Sorts=new(){
        [1]=0,[20]=1,[8]=2,[4]=3,[9]=4,[11]=5,[19]=6,[7]=7,[2]=8,[3]=9,[17]=10,[25]=11,[15]=12,[6]=13,[5]=14,[70]=15,[23]=16,[34]=17,[33]=18
    };
    public static LegacyWorkspaceResult Read(string path)
    {
        using var input=File.OpenRead(path);
        if(input.Length>4*1024*1024)throw new InvalidDataException("Workspace file exceeds size limit.");
        using var reader=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4*1024*1024});
        var root=XDocument.Load(reader).Root??throw new InvalidDataException("Empty workspace.");
        if(root.Name!="DisplayWorkspace")throw new InvalidDataException("Expected original DisplayWorkspace XML.");
        string name=(root.Element("Name")?.Value??Path.GetFileNameWithoutExtension(path)).Trim();
        var warnings=new List<string>{"Windows reader display, separate preview/info panes, window bounds, grouping and custom docking are not imported."};
        var view=root.Element("DatabaseView");
        var config=view?.Element("ItemViewConfig");
        var columns=new List<string>();
        foreach(var column in config?.Element("Columns")?.Elements("Column")??Enumerable.Empty<XElement>()){
            string? visible=(string?)column.Attribute("Visible");
            if(visible!=null&&!bool.TryParse(visible,out _))throw new InvalidDataException("Invalid column visibility.");
            if(visible?.Equals("false",StringComparison.OrdinalIgnoreCase)==true)continue;
            if(!int.TryParse((string?)column.Attribute("Id")??"0",out int id))throw new InvalidDataException("Invalid column ID.");
            if(!Columns.TryGetValue(id,out var field)){warnings.Add("Unsupported visible column ID "+id+".");continue;}
            if(columns.Contains(field))continue;
            if(columns.Count==10){warnings.Add("Only the first ten supported visible columns are retained.");break;}
            columns.Add(field);
        }
        if(columns.Count==0){columns.AddRange(LocalLibrary.DefaultBrowserColumns);warnings.Add("No supported visible columns; native defaults used.");}
        int sort=0;
        string? sortKey=(string?)config?.Attribute("SortKey");
        if(!string.IsNullOrWhiteSpace(sortKey)){
            var keys=sortKey.Split(',');
            if(!int.TryParse(keys[0],out int id)||!Sorts.TryGetValue(id,out sort)){sort=0;warnings.Add("Unsupported sort key; default used.");}
            if(keys.Length>1)warnings.Add("Secondary sort keys not imported.");
        }
        bool descending=(string?)config?.Attribute("ItemSortOrder")=="Descending";
        int width=250;
        if(int.TryParse((string?)view?.Attribute("BrowserSplit"),out int supplied))width=Math.Clamp(supplied,180,500);
        bool hidden=(string?)view?.Attribute("ShowBrowser")=="false";
        var workspace=new BrowserWorkspace(name,columns.ToArray(),"","All",null,null,sort,descending,null){PaneLayout=new BrowserPaneLayout(hidden?"Hidden":"Left",width)};
        workspace.Validate();
        return new(workspace,warnings.Distinct().ToArray());
    }
}
