using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record OrganizePlan(string Source, string Destination, string? Error);
public sealed record OrganizeResult(OrganizePlan Plan, bool Success, string? Error);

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
    private static readonly Regex Placeholder=new(@"\{([A-Za-z]+)\}",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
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
                if(!Tokens.Contains(key))throw new ArgumentException("Unknown template field: "+key);
                return Component(key=="FileName"?Path.GetFileNameWithoutExtension(book.Path):book.Field(key),"Unknown "+key.ToLowerInvariant());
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

    public static IReadOnlyList<OrganizePlan> Plan(IEnumerable<LibraryBook> books,string root,string template=DefaultTemplate)
    {
        if(!Path.IsPathFullyQualified(root))throw new ArgumentException("Use an absolute destination folder.");
        root=Path.GetFullPath(root);
        var reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return books.Select(book=>{
            string destination=Path.Combine(root,BuildRelativePath(book,template));
            string? error=null;
            if(!File.Exists(book.Path))error="Source missing";
            else if(Path.GetFullPath(book.Path)==destination)error="Already organized";
            else if(File.Exists(destination)||Directory.Exists(destination)||new FileInfo(destination).LinkTarget!=null||!reserved.Add(destination))error="Destination collision";
            else try{RejectLinkedParents(destination);}catch(IOException ex){error=ex.Message;}
            return new OrganizePlan(book.Path,destination,error);
        }).ToArray();
    }

    // Relink only a successfully copied archive. Original files are intentionally retained.
    public static void Relink(LocalLibrary library,OrganizeResult result)
    {
        if(!result.Success)throw new InvalidOperationException("Cannot relink an unsuccessful copy.");
        string source=Path.GetFullPath(result.Plan.Source),destination=Path.GetFullPath(result.Plan.Destination);
        var book=library.Books.SingleOrDefault(b=>Path.GetFullPath(b.Path)==source)
            ??throw new InvalidOperationException("Original record is no longer in the library.");
        if(library.Books.Any(b=>Path.GetFullPath(b.Path)==destination))
            throw new InvalidOperationException("Destination is already registered.");
        RejectLinkedParents(destination);
        if(!File.Exists(source)||!File.Exists(destination))throw new IOException("Source or destination is missing.");
        using var a=File.OpenRead(source);using var b=File.OpenRead(destination);
        if(a.Length!=b.Length||!SHA256.HashData(a).AsSpan().SequenceEqual(SHA256.HashData(b)))
            throw new IOException("Destination differs from original; relink refused.");
        book.Path=destination;
        book.ScanError=null;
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
                        if(new FileInfo(item.Destination).LinkTarget!=null)throw new IOException("Destination is a symbolic link.");
                        using (var input = File.OpenRead(item.Source))
                        using (var output = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        {
                            byte[] buffer = new byte[128*1024];
                            int count;
                            while ((count = input.Read(buffer,0,buffer.Length)) != 0)
                            {
                                token.ThrowIfCancellationRequested();
                                output.Write(buffer,0,count);
                            }
                            output.Flush(true);
                        }
                        token.ThrowIfCancellationRequested();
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
