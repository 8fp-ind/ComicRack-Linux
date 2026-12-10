using SharpCompress.Archives;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record ComicPage(int EntryIndex, string Name, long Size);

/// <summary>Read-only archive access based on the same SharpCompress library as ComicRackCE.</summary>
public static class ComicArchive
{
    private const int MaxMetadata = 8 * 1024 * 1024;
    private const int MaxPage = 128 * 1024 * 1024;
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".avif", ".heif", ".heic", ".jxl", ".jp2" };

    public static IReadOnlyList<ComicPage> ListPages(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (ArchiveDetector.DetectFile(path) == ArchiveFormat.Pdf) return PdfComic.ListPages(path,token);
        using var archive = ArchiveFactory.OpenArchive(path);
        return archive.Entries.Select((entry, index) => (entry, index))
            .Where(x => !x.entry.IsDirectory && x.entry.Key != null &&
                ImageExtensions.Contains(Path.GetExtension(x.entry.Key)) &&
                !x.entry.Key.Split('/', '\\').Contains("__MACOSX"))
            .Select(x => new ComicPage(x.index, x.entry.Key!, x.entry.Size))
            .OrderBy(x => x.Name, NaturalNameComparer.Instance)
            .ThenBy(x => x.EntryIndex).ToArray();
    }

    public static byte[] ReadPage(string path, ComicPage page, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ArchiveDetector.DetectFile(path) == ArchiveFormat.Pdf) return PdfComic.Render(path,page.EntryIndex,cancellationToken);
        using var archive = ArchiveFactory.OpenArchive(path);
        var entry = archive.Entries.ElementAt(page.EntryIndex);
        if (entry.IsDirectory || entry.Key != page.Name || entry.Size != page.Size)
            throw new InvalidDataException("Archive changed since pages were listed.");
        if (entry.Size < 0 || entry.Size > MaxPage)
            throw new InvalidDataException("Page exceeds configured size limit.");
        if(archive.IsSolid)return ReadSolidEntry(archive,page.EntryIndex,MaxPage,cancellationToken);
        using var stream = entry.OpenEntryStream();
        return ReadBounded(stream, MaxPage, cancellationToken);
    }

    public static ComicInfoDocument? ReadMetadata(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ArchiveDetector.DetectFile(path) == ArchiveFormat.Pdf)
        {
            var pages=PdfComic.ListPages(path,cancellationToken);
            var info=ComicInfoDocument.Empty();
            info.Set("PageCount",pages.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return info;
        }
        using var archive = ArchiveFactory.OpenArchive(path);
        var matches = archive.Entries.Where(e => !e.IsDirectory && 
            string.Equals(e.Key, "ComicInfo.xml", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) return null;
        if (matches.Length != 1) throw new InvalidDataException("Multiple root ComicInfo.xml entries.");
        if (matches[0].Size < 0 || matches[0].Size > MaxMetadata)
            throw new InvalidDataException("Metadata exceeds configured size limit.");
        byte[] bytes;
        if(archive.IsSolid){
            var index=archive.Entries.Select((entry,i)=>(entry,i)).Single(x=>!x.entry.IsDirectory&&string.Equals(x.entry.Key,"ComicInfo.xml",StringComparison.OrdinalIgnoreCase)).i;
            bytes=ReadSolidEntry(archive,index,MaxMetadata,cancellationToken);
        }else{
            using var source=matches[0].OpenEntryStream();
            bytes=ReadBounded(source,MaxMetadata,cancellationToken);
        }
        using var memory = new MemoryStream(bytes);
        return ComicInfoDocument.Read(memory);
    }

    private static byte[] ReadSolidEntry(IArchive archive,int index,int limit,CancellationToken token)
    {
        // Solid archive decoder state depends on earlier entries. Consume them in archive order.
        byte[] buffer=new byte[128*1024];long total=0;int i=-1;
        foreach(var entry in archive.Entries){
            token.ThrowIfCancellationRequested();i++;
            if(entry.IsDirectory)continue;
            using var stream=entry.OpenEntryStream();
            if(i==index)return ReadBounded(stream,limit,token);
            long size=0;int n;
            while((n=stream.Read(buffer,0,buffer.Length))>0){
                token.ThrowIfCancellationRequested();size+=n;total+=n;
                if(size>entry.Size||total>20L*1024*1024*1024)throw new InvalidDataException("Solid archive prefix exceeds decoding limit.");
            }
            if(size!=entry.Size)throw new InvalidDataException("Solid archive entry length mismatch.");
        }
        throw new InvalidDataException("Solid archive entry not found.");
    }

    private static byte[] ReadBounded(Stream source, int limit, CancellationToken token)
    {
        using var output = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int count;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            count = source.Read(buffer, 0, buffer.Length);
            if (count == 0) break;
            if (output.Length + count > limit) throw new InvalidDataException("Decompressed data exceeds size limit.");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }
}

internal sealed class NaturalNameComparer : IComparer<string>
{
    public static NaturalNameComparer Instance { get; } = new();
    private static readonly Regex Tokens = new("[0-9]+|[^0-9]+", RegexOptions.Compiled);
    public int Compare(string? left, string? right)
    {
        if (left == right) return 0;
        if (left is null) return -1;
        if (right is null) return 1;
        var a = Tokens.Matches(left);
        var b = Tokens.Matches(right);
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
        {
            string x = a[i].Value, y = b[i].Value;
            int result;
            if (char.IsAsciiDigit(x[0]) && char.IsAsciiDigit(y[0]))
            {
                string xx = x.TrimStart('0'), yy = y.TrimStart('0');
                result = xx.Length.CompareTo(yy.Length);
                if (result == 0) result = string.CompareOrdinal(xx, yy);
            }
            else result = StringComparer.OrdinalIgnoreCase.Compare(x, y);
            if (result != 0) return result;
        }
        int length = a.Count.CompareTo(b.Count);
        return length != 0 ? length : StringComparer.Ordinal.Compare(left, right);
    }
}
