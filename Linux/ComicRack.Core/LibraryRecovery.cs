using System.Text.Json;

namespace ComicRack.Linux.Core;

/// <summary>Validated library snapshots, never including API credentials or comic files.</summary>
public static class LibraryRecovery
{
    public static LocalLibrary ReadValidated(string path)
    {
        if(!File.Exists(path))throw new FileNotFoundException("Library snapshot not found.",path);
        using var input=File.OpenRead(path);
        using var json=JsonDocument.Parse(input);
        if(json.RootElement.ValueKind!=JsonValueKind.Object||
            !json.RootElement.TryGetProperty("Books",out var books)||books.ValueKind!=JsonValueKind.Array||
            !json.RootElement.TryGetProperty("Lists",out var lists)||lists.ValueKind!=JsonValueKind.Array)
            throw new InvalidDataException("This file is not a ComicRack Linux library snapshot.");
        var library=json.RootElement.Deserialize<LocalLibrary>()??throw new InvalidDataException("Empty library snapshot.");
        Validate(library);
        return library;
    }
    public static void Validate(LocalLibrary library)
    {
        if(library.Books==null||library.Lists==null||library.DataRules==null||library.LastDataEdits==null||library.ScanRoots==null||library.LastOrganizerRelinks==null)
            throw new InvalidDataException("Library collections are missing.");
        var ids=new HashSet<Guid>();var paths=new HashSet<string>(StringComparer.Ordinal);
        foreach(var book in library.Books){
            if(book==null||book.Id==Guid.Empty||!ids.Add(book.Id)||string.IsNullOrWhiteSpace(book.Path)||!paths.Add(book.Path))
                throw new InvalidDataException("Missing or duplicate book ID/path.");
            if(book.Metadata==null||book.LocalOverrides==null||book.Bookmarks==null||book.FurthestPageRead<0||book.OpenedCount<0)
                throw new InvalidDataException("Invalid book metadata collections.");
        }
        if(library.BrowserColumns==null||library.BrowserColumns.Count==0||library.BrowserColumns.Distinct(StringComparer.Ordinal).Count()!=library.BrowserColumns.Count||library.BrowserColumns.Any(c=>!LocalLibrary.AvailableBrowserColumns.Contains(c)))
            throw new InvalidDataException("Invalid browser column configuration.");
        if(library.BrowserWorkspaces==null||library.BrowserWorkspaces.Count>128||library.BrowserWorkspaces.Any(w=>w==null)||
           library.BrowserWorkspaces.Select(w=>w.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=library.BrowserWorkspaces.Count)
            throw new InvalidDataException("Invalid browser workspace collection.");
        foreach(var workspace in library.BrowserWorkspaces)workspace.Validate();
        if(library.BrowserLayout==null)throw new InvalidDataException("Missing browser pane layout.");
        library.BrowserLayout.Validate();
        library.OrganizerImportedFilter?.Validate();library.OrganizerFormatting?.Validate();
        if(library.OrganizerExcludedFolders==null)throw new InvalidDataException("Missing Organizer folder exclusions.");
        _=LibraryOrganizer.NormalizeExcludedFolders(library.OrganizerExcludedFolders);
        if(library.OrganizerValuePreferences==null||library.OrganizerValuePreferences.Count>10000||library.OrganizerValuePreferences.Any(p=>p==null))throw new InvalidDataException("Invalid Organizer value preferences.");
        foreach(var preference in library.OrganizerValuePreferences)preference.Validate();
        if(library.OrganizerValuePreferences.Select(p=>p.Key).Distinct().Count()!=library.OrganizerValuePreferences.Count)throw new InvalidDataException("Duplicate Organizer value preferences.");
        if(library.OrganizerProfiles==null||library.OrganizerProfiles.Count>256||library.OrganizerProfiles.Any(p=>p==null)||
           library.OrganizerProfiles.Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=library.OrganizerProfiles.Count)
            throw new InvalidDataException("Invalid Organizer profile collection.");
        foreach(var profile in library.OrganizerProfiles)profile.Validate();
        if(library.LastOrganizerRelinks.Any(x=>x==null||x.BookId==Guid.Empty||string.IsNullOrWhiteSpace(x.OriginalPath)||string.IsNullOrWhiteSpace(x.CopyPath)||(x.FinalizationHash!=null&&(x.FinalizationHash.Length!=64||x.FinalizationHash.Any(c=>!Uri.IsHexDigit(c)))))||
           library.LastOrganizerRelinks.Select(x=>x.BookId).Distinct().Count()!=library.LastOrganizerRelinks.Count)
            throw new InvalidDataException("Invalid organizer relink journal.");
        if(library.Lists.Any(x=>x==null||x.Rules==null||x.BookIds==null||x.FilteredIds==null||x.ChildListIds==null)||library.Lists.Select(x=>x.Id).Distinct().Count()!=library.Lists.Count)
            throw new InvalidDataException("Invalid or duplicate reading lists.");
        if(library.DataRules.Any(x=>x==null||x.Actions==null||x.Conditions==null)||library.DataRules.Select(x=>x.Id).Distinct().Count()!=library.DataRules.Count)
            throw new InvalidDataException("Invalid or duplicate data presets.");
    }
    public static void CreateDailyBackup(string livePath,string backupDirectory)
    {
        if(!File.Exists(livePath))return;
        Directory.CreateDirectory(backupDirectory);
        string destination=Path.Combine(backupDirectory,"auto-"+DateTime.UtcNow.ToString("yyyyMMdd")+".json");
        if(File.Exists(destination))return;
        // Backup the last committed file, not the in-memory changes.
        string temporary=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var input=File.OpenRead(livePath))
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                input.CopyTo(output);output.Flush(true);
            }
            _=ReadValidated(temporary);
            File.Move(temporary,destination,false);
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    public static string CreateBackup(LocalLibrary library,string directory)
    {
        Validate(library);Directory.CreateDirectory(directory);
        string path=Path.Combine(directory,"comicrack-library-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]+".json");
        library.Save(path);return path;
    }
    public static LocalLibrary Restore(string snapshot,string livePath,string backupDirectory)
    {
        return Restore(ReadValidated(snapshot),livePath,backupDirectory);
    }
    public static LocalLibrary Restore(LocalLibrary restored,string livePath,string backupDirectory)
    {
        Validate(restored);
        if(File.Exists(livePath))
        {
            // Preserve raw bytes even when the live file is corrupted; no existing backup is overwritten.
            Directory.CreateDirectory(backupDirectory);
            string backup=Path.Combine(backupDirectory,"before-restore-"+Guid.NewGuid().ToString("N")+".json");
            File.Copy(livePath,backup,overwrite:false);
        }
        restored.Save(livePath);
        return restored;
    }
}
