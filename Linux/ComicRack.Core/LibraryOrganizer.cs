using System.Security.Cryptography;
using System.Text;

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

    public static IReadOnlyList<OrganizePlan> Plan(IEnumerable<LibraryBook> books, string root)
    {
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("Use an absolute destination folder.");
        root = Path.GetFullPath(root);
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return books.Select(book =>
        {
            string series = Component(book.Series, "Unknown series");
            string publisher = Component(book.Publisher, "Unknown publisher");
            string issue = Component(book.Number,"Unknown issue");
            string volume = Component(book.Volume,"Unknown volume");
            string destination = Path.Combine(root,publisher,series,"Volume " + volume,
                series + " #" + issue + Component(Path.GetExtension(book.Path), "").Replace(".","") );
            // Keep the real original file extension; never infer or transcode the format.
            string extension = Path.GetExtension(book.Path);
            destination = Path.Combine(Path.GetDirectoryName(destination)!,series + " #" + issue + extension);
            string? error = null;
            if (!File.Exists(book.Path)) error = "Source missing";
            else if (Path.GetFullPath(book.Path) == destination) error = "Already organized";
            else if (File.Exists(destination) || Directory.Exists(destination) || !reserved.Add(destination)) error = "Destination collision";
            return new OrganizePlan(book.Path,destination,error);
        }).ToArray();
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
                        Directory.CreateDirectory(Path.GetDirectoryName(item.Destination)!);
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
