using System.Globalization;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

public class ScriptComicBook
{
    private readonly ScriptBook data;
    public ScriptComicBook(ScriptBook data)=>this.data=data;
    public Guid Id=>data.Id;
    public string ShadowSeries=>Series;
    public string ShadowNumber=>Number;
    public string ShadowTitle=>Title;
    public int ShadowVolume=>Volume;
    public int ShadowYear=>Year;
    public int ShadowCount=>Count;
    public string ShadowFormat=>Format;
    public bool HasBeenRead=>data.Read;
    public bool HasBeenOpened=>data.RecordedOpen??(data.Read||data.LastPage>0||data.FurthestPageRead>0||data.OpenedCount>0);
    public int LastPageRead=>data.FurthestPageRead??data.LastPage;
    public int CurrentPage=>data.LastPage;
    public int BookmarkCount=>data.BookmarkCount;
    public long FileSize=>data.FileSize??-1;
    public int ReadPercentage=>HasBeenRead?100:HasBeenOpened&&PageCount>0?(int)Math.Min(99,100L*((long)LastPageRead+1)/PageCount):0;
    public string CaptionWithoutTitle=>Series+" #"+Number;
    public string Caption=>CaptionWithoutTitle+(Title.Length==0?"":" - "+Title);
    public string FilePath=>data.Path.StartsWith("unlinked:",StringComparison.Ordinal)?"":data.Path;
    public string FileName=>Path.GetFileName(FilePath);
    public string FileDirectory=>Path.GetDirectoryName(FilePath)??"";
    public int OpenedCount=>data.OpenedCount??(HasBeenOpened?1:0);
    public string FileNameWithExtension=>Path.GetFileName(FilePath);
    public bool FileIsMissing=>FilePath.Length>0&&!File.Exists(FilePath);
    public bool IsLinked=>FilePath.Length>0;
    public string FileFormat=>Path.GetExtension(FilePath).TrimStart('.').ToUpperInvariant();
    public int FrontCoverPageIndex=>Math.Max(0,PreferredFrontCover);
    public string? GetCustomValue(string key)=>CustomMetadata.Get(data.Fields.GetValueOrDefault(CustomMetadata.Field),key);
    public void SetCustomValue(string key,string? value)=>data.Fields[CustomMetadata.Field]=CustomMetadata.Set(data.Fields.GetValueOrDefault(CustomMetadata.Field),key,value);
    public void DeleteCustomValue(string key)=>SetCustomValue(key,null);
    public string CustomValuesStore {get=>Get(CustomMetadata.Field);set=>Set(CustomMetadata.Field,value);}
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
    public string BookNotes {get=>Get("BookNotes");set=>Set("BookNotes",value);}
    public string BookOwner {get=>Get("BookOwner");set=>Set("BookOwner",value);}
    public string BookStore {get=>Get("BookStore");set=>Set("BookStore",value);}
    public string BookAge {get=>Get("BookAge");set=>Set("BookAge",value);}
    public string BookCondition {get=>Get("BookCondition");set=>Set("BookCondition",value);}
    public string BookCollectionStatus {get=>Get("BookCollectionStatus");set=>Set("BookCollectionStatus",value);}
    public string BookLocation {get=>Get("BookLocation");set=>Set("BookLocation",value);}
    public string ISBN {get=>Get("ISBN");set=>Set("ISBN",value);}
    public float Rating {get=>float.TryParse(Get("Rating"),NumberStyles.Float,CultureInfo.InvariantCulture,out float f)?f:0;set=>Set("Rating",value.ToString(CultureInfo.InvariantCulture));}
    public float BookPrice {get=>float.TryParse(Get("BookPrice"),NumberStyles.Float,CultureInfo.InvariantCulture,out float f)?f:0;set=>Set("BookPrice",value.ToString(CultureInfo.InvariantCulture));}
    public string SeriesComplete {get=>Get("SeriesComplete");set=>Set("SeriesComplete",value);}
    public float CommunityRating {get=>float.TryParse(Get("CommunityRating"),NumberStyles.Float,CultureInfo.InvariantCulture,out float f)?f:0;set=>Set("CommunityRating",value.ToString(CultureInfo.InvariantCulture));}
}

