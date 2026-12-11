namespace ComicRack.Linux.Core;

/// <summary>Reusable native Organizer configuration; does not contain an automatic file-operation mode.</summary>
public sealed record OrganizerProfile(string Name,string Template,bool NumberCollisions,LegacyOrganizerFilter? Filter)
{
    public override string ToString()=>Name;
    public void Validate(){
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>100||Name.Any(char.IsControl))
            throw new ArgumentException("Profile name must be 1–100 printable characters.");
        Filter?.Validate();
        _=LibraryOrganizer.BuildRelativePath(new LibraryBook{Path="/fixture/book.cbz"},Template);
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
