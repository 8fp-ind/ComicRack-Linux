namespace ComicRack.Linux.Core;

/// <summary>Write an explicit snapshot of library overrides to a supported archive; retain an original-file backup.</summary>
public static class MetadataSync
{
    public static Dictionary<string,string?> Prepare(LibraryBook book) => MetadataFields.Validate(book.LocalOverrides.Where(p=>MetadataFields.IsArchiveField(p.Key)).ToDictionary(p=>p.Key,p=>p.Value));
    public static string? Write(string path,IReadOnlyDictionary<string,string?> patch,CancellationToken token=default)
    {
        if(patch.Keys.Any(MetadataFields.IsLocalOnlyField))throw new ArgumentException("Collection metadata cannot be embedded.");
        if(patch.Count==0)return null;
        var validated=MetadataFields.Validate(patch);
        return ArchiveDetector.DetectFile(path) switch {
            ArchiveFormat.Zip=>ZipMetadataWriter.Edit(path,validated,keepBackup:true,cancellationToken:token),
            ArchiveFormat.Tar=>TarMetadataWriter.Edit(path,validated,true,token),
            ArchiveFormat.SevenZip=>SevenZipMetadataWriter.Edit(path,validated,token),
            _=>throw new NotSupportedException("Metadata writing supports ZIP, 7z and ordinary uncompressed TAR archives; convert other formats to CBZ.")
        };
    }
    public static string? WritePages(string path,IReadOnlyList<PageMetadata> changes,CancellationToken token=default)=>ArchiveDetector.DetectFile(path) switch{
        ArchiveFormat.Zip=>ZipMetadataWriter.EditPages(path,changes,token),
        ArchiveFormat.Tar=>TarMetadataWriter.EditPages(path,changes,token),
        ArchiveFormat.SevenZip=>SevenZipMetadataWriter.EditPages(path,changes,token),
        _=>throw new NotSupportedException("Page metadata writing supports ZIP, 7z and ordinary uncompressed TAR archives.")
    };
    // Only call after Write succeeds. Later changes to the local override are not discarded.
    public static void Complete(LibraryBook book,IReadOnlyDictionary<string,string?> original,IReadOnlyDictionary<string,string?> validated)
    {
        foreach(var pair in original)
            if(validated.ContainsKey(pair.Key)&&book.LocalOverrides.TryGetValue(pair.Key,out var current)&&string.Equals(current,pair.Value,StringComparison.Ordinal))
            {
                book.LocalOverrides.Remove(pair.Key);
                if(validated.TryGetValue(pair.Key,out var value))
                    book.ApplyFields(new Dictionary<string,string?>{{pair.Key,value}},local:false);
            }
    }
}
