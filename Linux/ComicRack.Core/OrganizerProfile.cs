namespace ComicRack.Linux.Core;

/// <summary>Bounded formatting settings. The native filename sanitizer always runs last.</summary>
public sealed record OrganizerFormatting(string EmptyFolder,bool CollapseSpaces,Dictionary<string,string> Replacements,Dictionary<int,string> Months)
{
    public string CultureName {get;init;}="";
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Globalization.CultureInfo Culture=>System.Globalization.CultureInfo.GetCultureInfo(CultureName);
    public string[] RequiredFields {get;init;}=Array.Empty<string>();
    public void Validate(){
        if(CultureName==null||CultureName.Length>80)throw new ArgumentException("Invalid Organizer culture.");
        _=Culture;
        if(RequiredFields==null||RequiredFields.Length>128||RequiredFields.Any(f=>!MetadataFields.All.Contains(f)||f==CustomMetadata.Field)||RequiredFields.Distinct(StringComparer.Ordinal).Count()!=RequiredFields.Length)
            throw new ArgumentException("Invalid Organizer required fields.");
        if(EmptyFolder==null||EmptyFolder.Length>60||Replacements==null||Replacements.Count>128||Months==null||Months.Count>16)
            throw new ArgumentException("Invalid Organizer formatting settings.");
        foreach(var (key,value) in Replacements)
            if(string.IsNullOrEmpty(key)||key.Length>8||value==null||value.Length>32||key.Any(char.IsControl)||value.Any(char.IsControl))
                throw new ArgumentException("Invalid Organizer replacement.");
        foreach(var (month,name) in Months)
            if(month<1||month>16||name==null||name.Length>60||name.Any(char.IsControl))
                throw new ArgumentException("Invalid Organizer month label.");
    }
}
/// <summary>Reusable native Organizer configuration; does not contain an automatic file-operation mode.</summary>
public sealed record OrganizerProfile(string Name,string Template,bool NumberCollisions,LegacyOrganizerFilter? Filter)
{
    public OrganizerFormatting? Formatting {get;init;}
    public bool InPlace {get;init;}
    public override string ToString()=>Name+(InPlace?" (in-place naming)":"");
    public void Validate(){
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>100||Name.Any(char.IsControl))
            throw new ArgumentException("Profile name must be 1–100 printable characters.");
        Filter?.Validate();Formatting?.Validate();
        if(InPlace&&Template.Contains('/'))throw new ArgumentException("In-place profile must have a filename-only template.");
        _=LibraryOrganizer.BuildRelativePath(new LibraryBook{Path="/fixture/book.cbz"},Template,Formatting,validateOnly:true);
    }
    public static List<OrganizerProfile> Upsert(IEnumerable<OrganizerProfile> profiles,OrganizerProfile profile){
        profile.Validate();
        var result=profiles.ToList();
        int index=result.FindIndex(p=>string.Equals(p.Name,profile.Name,StringComparison.OrdinalIgnoreCase));
        if(index>=0)result[index]=profile;
        else{
            if(result.Count>=256)throw new InvalidOperationException("Maximum of 256 Organizer profiles.");
            result.Add(profile);
        }
        return result;
    }
}
