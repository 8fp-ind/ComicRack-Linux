using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record OrganizePlan(string Source, string Destination, string? Error)
{
    public long? SourceLength { get; init; }
    public DateTime? SourceModifiedUtc { get; init; }
}
public sealed record OrganizeResult(OrganizePlan Plan, bool Success, string? Error);
public sealed record OrganizerRelink(Guid BookId,string OriginalPath,string CopyPath,string? OriginalScanError);

/// <summary>Non-destructive organization: copy only; never overwrite a destination or delete a source.</summary>
public static class LibraryOrganizer
{
    private static string Component(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var sb = new StringBuilder();
        foreach (char c in value)
        {
            if (char.IsControl(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
                sb.Append('_');
            else sb.Append(c);
        }
        string name = sb.ToString().Trim().Trim('.');
        if (name.Length > 60) name = name[..60];
        return string.IsNullOrWhiteSpace(name) ? fallback : name;
    }

    public const string DefaultTemplate="{Publisher}/{Series}/Volume {Volume}/{Series} #{Number}";
    private static readonly HashSet<string> Tokens=new(MetadataFields.All.Concat(new[]{"FileName"}),StringComparer.Ordinal);
    private static readonly Regex Placeholder=new(@"\{([A-Za-z]+)(?:\(([^{}()/\\]+)\)|:(0{1,8}))?\}",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    public static string BuildRelativePath(LibraryBook book,string template)
    {
        if(string.IsNullOrWhiteSpace(template)||template.Length>1024||template.Contains('\\')||template.StartsWith('/'))
            throw new ArgumentException("Enter a relative template with / between folders.");
        var parts=template.Split('/');
        if(parts.Any(p=>string.IsNullOrWhiteSpace(p)||p is "." or ".."))
            throw new ArgumentException("Template contains an empty or unsafe path component.");
        string Expand(string part)
        {
            var withoutTokens=Placeholder.Replace(part,"");
            if(withoutTokens.Contains('{')||withoutTokens.Contains('}'))
                throw new ArgumentException("Invalid template placeholder.");
            string expanded=Placeholder.Replace(part,m=>{
                string key=m.Groups[1].Value;
                string? value;
                if(key=="Custom"&&m.Groups[2].Success)
                    value=CustomMetadata.Get(book.Field(CustomMetadata.Field),m.Groups[2].Value.Trim());
                else {
                    if(!Tokens.Contains(key)||key==CustomMetadata.Field||m.Groups[2].Success)
                        throw new ArgumentException("Unknown template field: "+key);
                    value=key=="FileName"?Path.GetFileNameWithoutExtension(book.Path):book.Field(key);
                }
                if(m.Groups[3].Success){
                    if(key is not ("Number" or "AlternateNumber" or "Volume" or "Count" or "AlternateCount" or "Year" or "Month" or "Day"))
                        throw new ArgumentException("Numeric padding is not supported for "+key);
                    // Preserve non-integer issue identifiers such as 1.5 or 12A.
                    if(long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out long number))
                        value=number.ToString(m.Groups[3].Value,CultureInfo.InvariantCulture);
                }
                return Component(value,"Unknown "+key.ToLowerInvariant());
            });
            return Component(expanded,"Unknown");
        }
        var names=parts.Select(Expand).ToArray();
        string extension=Path.GetExtension(book.Path);
        if(extension.Length>16||extension.Any(c=>char.IsControl(c)||c is '/' or '\\' or ':'))
            throw new ArgumentException("Unsupported original extension.");
        names[^1]+=extension;
        return Path.Combine(names);
    }
    private static void RejectLinkedParents(string path)
    {
        var parent=new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(path))!);
        while(parent!=null)
        {
            if(parent.LinkTarget!=null)throw new IOException("Destination contains a symbolic link: "+parent.FullName);
            parent=parent.Parent;
        }
    }

    public static IReadOnlyList<OrganizePlan> Plan(IEnumerable<LibraryBook> books,string root,string template=DefaultTemplate,bool numberCollisions=false)
    {
        if(!Path.IsPathFullyQualified(root))throw new ArgumentException("Use an absolute destination folder.");
        root=Path.GetFullPath(root);
        var reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return books.Select(book=>{
            string destination=Path.Combine(root,BuildRelativePath(book,template));
            string? error=null;
            if(!File.Exists(book.Path))error="Source missing";
            else if(Path.GetFullPath(book.Path)==destination)error="Already organized";
            else try{
                RejectLinkedParents(destination);
                bool Occupied(string path)=>File.Exists(path)||Directory.Exists(path)||new FileInfo(path).LinkTarget!=null||reserved.Contains(path);
                if(Occupied(destination)&&numberCollisions){
                    string folder=Path.GetDirectoryName(destination)!;
                    string stem=Path.GetFileNameWithoutExtension(destination),extension=Path.GetExtension(destination);
                    string original=destination;
                    for(int suffix=2;suffix<=1000;suffix++){
                        string candidate=Path.Combine(folder,stem+" ("+suffix.ToString(CultureInfo.InvariantCulture)+")"+extension);
                        if(!Occupied(candidate)){destination=candidate;break;}
                    }
                    if(destination==original)error="No available numbered destination.";
                }
                if(error==null&&(Occupied(destination)||!reserved.Add(destination)))error="Destination collision";
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){error=ex.Message;}
            if(error!=null)return new OrganizePlan(book.Path,destination,error);
            try{
                var source=new FileInfo(book.Path);
                return new OrganizePlan(book.Path,destination,null){SourceLength=source.Length,SourceModifiedUtc=source.LastWriteTimeUtc};
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
                return new OrganizePlan(book.Path,destination,ex.Message);
            }
        }).ToArray();
    }

    // Relink only a successfully copied archive. Original files are intentionally retained.
    public static OrganizerRelink Relink(LocalLibrary library,OrganizeResult result)
    {
        if(!result.Success)throw new InvalidOperationException("Cannot relink an unsuccessful copy.");
        string source=Path.GetFullPath(result.Plan.Source),destination=Path.GetFullPath(result.Plan.Destination);
        var book=library.Books.SingleOrDefault(b=>Path.GetFullPath(b.Path)==source)
            ??throw new InvalidOperationException("Original record is no longer in the library.");
        if(library.Books.Any(b=>Path.GetFullPath(b.Path)==destination))
            throw new InvalidOperationException("Destination is already registered.");
        RejectLinkedParents(destination);
        if(!File.Exists(source)||!File.Exists(destination))throw new IOException("Source or destination is missing.");
        if(new FileInfo(destination).LinkTarget!=null)throw new IOException("Destination is a symbolic link.");
        using var a=File.OpenRead(source);using var b=File.OpenRead(destination);
        if(a.Length!=b.Length||!SHA256.HashData(a).AsSpan().SequenceEqual(SHA256.HashData(b)))
            throw new IOException("Destination differs from original; relink refused.");
        var entry=new OrganizerRelink(book.Id,book.Path,destination,book.ScanError);
        book.Path=destination;
        book.ScanError=null;
        return entry;
    }

    // Restore only unchanged links to byte-identical originals. No file is deleted or overwritten.
    public static int UndoRelinks(LocalLibrary library,Action persist,CancellationToken token=default)
    {
        var journal=library.LastOrganizerRelinks;
        if(journal.Count==0)return 0;
        var books=library.Books.ToDictionary(b=>b.Id);
        var occupied=library.Books.ToDictionary(b=>b.Path,b=>b.Id,StringComparer.Ordinal);
        var originals=new HashSet<string>(StringComparer.Ordinal);
        var changes=new List<(LibraryBook Book,OrganizerRelink Entry,string? CurrentError)>();
        foreach(var entry in journal){
            token.ThrowIfCancellationRequested();
            if(!books.TryGetValue(entry.BookId,out var book)||book.Path!=entry.CopyPath)
                throw new InvalidOperationException("A library link has changed since organization; undo refused.");
            if(!originals.Add(entry.OriginalPath)||occupied.ContainsKey(entry.OriginalPath))
                throw new InvalidOperationException("Original path is already registered; undo refused.");
            if(!Path.IsPathFullyQualified(entry.OriginalPath)||!Path.IsPathFullyQualified(entry.CopyPath))
                throw new IOException("Invalid organizer journal path.");
            RejectLinkedParents(entry.OriginalPath);
            RejectLinkedParents(entry.CopyPath);
            if(new FileInfo(entry.OriginalPath).LinkTarget!=null||new FileInfo(entry.CopyPath).LinkTarget!=null)
                throw new IOException("Organizer undo refuses symbolic links.");
            using var original=File.OpenRead(entry.OriginalPath);
            using var copy=File.OpenRead(entry.CopyPath);
            if(original.Length!=copy.Length||!SHA256.HashData(original).AsSpan().SequenceEqual(SHA256.HashData(copy)))
                throw new IOException("Original and copy differ; undo refused.");
            changes.Add((book,entry,book.ScanError));
        }
        token.ThrowIfCancellationRequested();
        foreach(var change in changes){
            change.Book.Path=change.Entry.OriginalPath;
            change.Book.ScanError=change.Entry.OriginalScanError;
        }
        library.LastOrganizerRelinks=new();
        try{persist();}
        catch{
            foreach(var change in changes){change.Book.Path=change.Entry.CopyPath;change.Book.ScanError=change.CurrentError;}
            library.LastOrganizerRelinks=journal;throw;
        }
        return changes.Count;
    }

    public static async Task<IReadOnlyList<OrganizeResult>> CopyAsync(IEnumerable<OrganizePlan> plan,
        IProgress<OrganizeResult>? progress = null, CancellationToken token = default)
    {
        var entries = plan.ToArray();
        return await Task.Run(() =>
        {
            var results = new List<OrganizeResult>();
            foreach (var item in entries)
            {
                token.ThrowIfCancellationRequested();
                OrganizeResult result;
                if (item.Error != null) result = new(item,false,item.Error);
                else
                {
                    string temporary = item.Destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        RejectLinkedParents(item.Destination);
                        Directory.CreateDirectory(Path.GetDirectoryName(item.Destination)!);
                        RejectLinkedParents(item.Destination);
                        if(File.Exists(item.Destination)||Directory.Exists(item.Destination)||new FileInfo(item.Destination).LinkTarget!=null)
                            throw new IOException("Destination already exists.");
                        var source=new FileInfo(item.Source);
                        long length=source.Length;
                        DateTime modified=source.LastWriteTimeUtc;
                        if((item.SourceLength.HasValue&&item.SourceLength.Value!=length)||
                           (item.SourceModifiedUtc.HasValue&&item.SourceModifiedUtc.Value!=modified))
                            throw new IOException("Source changed after preview; create a new plan.");
                        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        long copied=0;
                        byte[] buffer=new byte[128*1024];
                        using (var input = File.OpenRead(item.Source))
                        using (var output = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        {
                            int count;
                            while ((count = input.Read(buffer,0,buffer.Length)) != 0)
                            {
                                token.ThrowIfCancellationRequested();
                                copied+=count;
                                if(copied>length)throw new IOException("Source grew during copy.");
                                hash.AppendData(buffer,0,count);
                                output.Write(buffer,0,count);
                            }
                            output.Flush(true);
                        }
                        byte[] expected=hash.GetHashAndReset();
                        using(var verification=File.OpenRead(temporary)){
                            int count;
                            while((count=verification.Read(buffer,0,buffer.Length))!=0){
                                token.ThrowIfCancellationRequested();
                                hash.AppendData(buffer,0,count);
                            }
                            if(verification.Length!=length||!expected.AsSpan().SequenceEqual(hash.GetHashAndReset()))
                                throw new IOException("Copied bytes failed SHA-256 verification.");
                        }
                        source.Refresh();
                        if(copied!=length||!source.Exists||source.Length!=length||source.LastWriteTimeUtc!=modified)
                            throw new IOException("Source changed during copy; create a new plan.");
                        File.SetLastWriteTimeUtc(temporary,modified);
                        token.ThrowIfCancellationRequested();
                        RejectLinkedParents(item.Destination);
                        File.Move(temporary,item.Destination,overwrite:false);
                        result = new(item,true,null);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    { result = new(item,false,ex.Message); }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
                results.Add(result); progress?.Report(result);
            }
            return (IReadOnlyList<OrganizeResult>)results;
        },token);
    }

    public static Task<List<List<LibraryBook>>> FindExactDuplicatesAsync(IEnumerable<LibraryBook> books,
        CancellationToken token = default)
    {
        var snapshot = books.DistinctBy(b=>b.Path).ToArray();
        return Task.Run(() =>
        {
            var sizes = new Dictionary<long,List<LibraryBook>>();
            foreach (var book in snapshot)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var file = new FileInfo(book.Path);
                    if (!file.Exists) continue;
                    if (!sizes.TryGetValue(file.Length,out var group)) sizes[file.Length] = group = new();
                    group.Add(book);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            var hashes = new Dictionary<string,List<LibraryBook>>();
            foreach (var group in sizes.Values.Where(g=>g.Count > 1))
                foreach (var book in group)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var stream = File.OpenRead(book.Path);
                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        byte[] buffer = new byte[128*1024]; int count;
                        while ((count=stream.Read(buffer,0,buffer.Length)) != 0)
                        { token.ThrowIfCancellationRequested(); hash.AppendData(buffer,0,count); }
                        string key = Convert.ToHexString(hash.GetHashAndReset());
                        if (!hashes.TryGetValue(key,out var same)) hashes[key] = same = new();
                        same.Add(book);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            return hashes.Values.Where(g=>g.Count>1).ToList();
        },token);
    }
}
