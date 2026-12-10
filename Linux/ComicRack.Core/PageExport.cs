using System.IO.Compression;
using SharpCompress.Archives;

namespace ComicRack.Linux.Core;

/// <summary>Produce a new comic from an explicit page order. Original source is never modified.</summary>
public sealed record TransformedPage(byte[] Bytes,int Width,int Height);

public static class PageExport
{
    private const long MaxTotal=20L*1024*1024*1024;
    private static void CheckDestination(string path)
    {
        if(File.Exists(path)||Directory.Exists(path)||new FileInfo(path).LinkTarget!=null)
            throw new IOException("Destination already exists.");
    }
    public static void CreateComic(string source,string destination,IReadOnlyList<int> order,
        IReadOnlyList<PageMetadata>? edits=null,CancellationToken token=default,
        Func<int,byte[],TransformedPage?>? transform=null)
    {
        source=Path.GetFullPath(source);destination=Path.GetFullPath(destination);
        if(!destination.EndsWith(".cbz",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Choose a .cbz destination.");
        CheckDestination(destination);
        var original=new FileInfo(source);long length=original.Length,ticks=original.LastWriteTimeUtc.Ticks;
        var pages=ComicArchive.ListPages(source,token);
        if(order.Count==0||order.Count>20000||order.Distinct().Count()!=order.Count||order.Any(i=>i<0||i>=pages.Count))
            throw new ArgumentException("Choose a nonempty sequence of distinct source pages.");
        bool pdf=ArchiveDetector.DetectFile(source)==ArchiveFormat.Pdf;
        var metadata=ComicArchive.ReadMetadata(source,token)??ComicInfoDocument.Empty();
        foreach(var edit in edits??[]){
            if(edit.Image>=pages.Count)throw new ArgumentException("Page edit is outside source.");
            metadata.SetPage(edit);
        }
        metadata.RemapPages(order,pages.Count);
        string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true)){
                    long total=0;
                    for(int i=0;i<order.Count;i++){
                        token.ThrowIfCancellationRequested();
                        var page=pages[order[i]];
                        var bytes=ComicArchive.ReadPage(source,page,token);
                        string ext=pdf?".png":Path.GetExtension(page.Name).ToLowerInvariant();
                        var transformed=transform?.Invoke(order[i],bytes);
                        if(transformed!=null){
                            bytes=transformed.Bytes;ext=".png";
                            metadata.UpdateImageGeometry(i,transformed.Width,transformed.Height,bytes.Length);
                        }
                        if(bytes.Length>128L*1024*1024)throw new InvalidDataException("Page exceeds output size limit.");
                        total+=bytes.Length;if(total>MaxTotal)throw new InvalidDataException("Output exceeds size limit.");
                        using var entry=zip.CreateEntry($"pages/{i+1:D6}"+ext,CompressionLevel.Fastest).Open();
                        entry.Write(bytes);
                    }
                    using var xml=new MemoryStream();metadata.Write(xml);
                    if(xml.Length>8*1024*1024)throw new InvalidDataException("Metadata exceeds size limit.");
                    using var meta=zip.CreateEntry("ComicInfo.xml").Open();xml.Position=0;xml.CopyTo(meta);
                }
                output.Flush(true);
            }
            original.Refresh();
            if(original.Length!=length||original.LastWriteTimeUtc.Ticks!=ticks)throw new IOException("Source changed during export.");
            token.ThrowIfCancellationRequested();
            File.Move(temp,destination,false);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }

    public static void ExportImage(string source,ComicPage page,string destination,CancellationToken token=default,Func<byte[],TransformedPage>? transform=null)
    {
        source=Path.GetFullPath(source);destination=Path.GetFullPath(destination);CheckDestination(destination);
        var original=new FileInfo(source);long length=original.Length,ticks=original.LastWriteTimeUtc.Ticks;
        string expected=transform!=null||ArchiveDetector.DetectFile(source)==ArchiveFormat.Pdf?".png":Path.GetExtension(page.Name);
        if(!Path.GetExtension(destination).Equals(expected,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use the original image extension "+expected+".");
        string temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            byte[] bytes=ComicArchive.ReadPage(source,page,token);
            if(transform!=null)bytes=transform(bytes).Bytes;
            if(bytes.Length>128L*1024*1024)throw new InvalidDataException("Page exceeds output size limit.");
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(bytes);stream.Flush(true);}
            original.Refresh();
            if(original.Length!=length||original.LastWriteTimeUtc.Ticks!=ticks)throw new IOException("Source changed during export.");
            token.ThrowIfCancellationRequested();File.Move(temp,destination,false);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
