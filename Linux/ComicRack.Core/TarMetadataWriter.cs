using System.Formats.Tar;
using System.Security.Cryptography;

namespace ComicRack.Linux.Core;

/// <summary>Transactional, verified metadata updates for ordinary uncompressed TAR/CBT archives.</summary>
public static class TarMetadataWriter
{
    private const int MaxMetadata=8*1024*1024;
    private const long MaxTotal=20L*1024*1024*1024;
    private sealed record EntryDigest(string Name,TarEntryType Type,long Size,string Hash);
    private static bool IsMetadata(TarEntry entry)=>entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile &&
        entry.Name.Equals("ComicInfo.xml",StringComparison.OrdinalIgnoreCase);
    private static void CheckEntry(TarEntry entry)
    {
        if(entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.Directory))
            throw new NotSupportedException("TAR metadata editing supports ordinary files and directories only.");
        if(entry.Length<0||entry.Length>MaxTotal)throw new InvalidDataException("TAR entry exceeds editing limit.");
        string name=entry.Name.Replace('\\','/');
        if(name.StartsWith('/')||name.Split('/').Contains(".."))throw new InvalidDataException("Unsafe TAR entry path.");
    }
    private static List<EntryDigest> Digest(Stream source,CancellationToken token)
    {
        using var reader=new TarReader(source,leaveOpen:true);
        var entries=new List<EntryDigest>();int count=0,metadataCount=0;long total=0;
        while(reader.GetNextEntry(copyData:false) is TarEntry entry)
        {
            token.ThrowIfCancellationRequested();CheckEntry(entry);
            if(++count>100000||(total+=entry.Length)>MaxTotal)throw new InvalidDataException("TAR editing limit exceeded.");
            if(IsMetadata(entry)){
                if(++metadataCount>1||entry.Length>MaxMetadata)throw new InvalidDataException("Duplicate or oversized root ComicInfo.xml.");
                continue;
            }
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long read=0;
            if(entry.DataStream is Stream input){
                byte[] buffer=new byte[128*1024];int n;
                while((n=input.Read(buffer,0,buffer.Length))>0){
                    token.ThrowIfCancellationRequested();read+=n;hash.AppendData(buffer,0,n);
                    if(read>entry.Length)throw new InvalidDataException("TAR entry exceeds declared size.");
                }
            }
            if(read!=entry.Length)throw new InvalidDataException("TAR entry length mismatch.");
            entries.Add(new(entry.Name,entry.EntryType,entry.Length,Convert.ToHexString(hash.GetHashAndReset())));
        }
        return entries;
    }
    public static string? Edit(string path,IReadOnlyDictionary<string,string?> changes,bool keepBackup=true,CancellationToken token=default)
    {
        if(changes.Keys.Any(MetadataFields.IsLocalOnlyField))throw new ArgumentException("Collection metadata cannot be embedded.");
        if(changes.Count==0)return null;
        return EditDocument(path,info=>{foreach(var pair in changes)info.Set(pair.Key,pair.Value);},keepBackup,token);
    }
    public static string? EditPages(string path,IReadOnlyList<PageMetadata> changes,CancellationToken token=default)
    {
        if(changes.Count==0)return null;
        return EditDocument(path,info=>{foreach(var page in changes)info.SetPage(page);},true,token);
    }
    private static string? EditDocument(string path,Action<ComicInfoDocument> edit,bool keepBackup,CancellationToken token)
    {
        path=Path.GetFullPath(path);var original=new FileInfo(path);
        if(original.LinkTarget!=null)throw new IOException("Symbolic links cannot be edited.");
        if(ArchiveDetector.DetectFile(path)!=ArchiveFormat.Tar)throw new NotSupportedException("Expected an uncompressed TAR archive.");
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        string? backup=keepBackup?path+"."+Guid.NewGuid().ToString("N")+".bak":null;
        bool replaced=false;
        try{
            using var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            long length=source.Length;DateTime modified=original.LastWriteTimeUtc;
            var before=Digest(source,token);source.Position=0;
            ComicInfoDocument info=ComicInfoDocument.Empty();
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                using(var writer=new TarWriter(output,leaveOpen:true))
                using(var reader=new TarReader(source,leaveOpen:true))
                {
                    while(reader.GetNextEntry(copyData:false) is TarEntry entry)
                    {
                        token.ThrowIfCancellationRequested();
                        if(IsMetadata(entry)){
                            if(entry.DataStream==null)throw new InvalidDataException("Missing TAR metadata stream.");
                            info=ComicInfoDocument.Read(entry.DataStream);
                        }else writer.WriteEntry(entry);
                    }
                    edit(info);token.ThrowIfCancellationRequested();
                    using var xml=new MemoryStream();info.Write(xml);
                    if(xml.Length>MaxMetadata)throw new InvalidDataException("Metadata exceeds size limit.");
                    xml.Position=0;
                    writer.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile,"ComicInfo.xml"){DataStream=xml});
                }
                output.Flush(true);
            }
            using(var check=File.OpenRead(temp))
                if(!before.SequenceEqual(Digest(check,token)))throw new IOException("TAR entry verification failed; original retained.");
            if(ComicArchive.ReadMetadata(temp,token)==null)throw new IOException("Updated metadata could not be read.");
            if(!OperatingSystem.IsWindows())File.SetUnixFileMode(temp,File.GetUnixFileMode(path));
            if(backup!=null){
                source.Position=0;using var saved=new FileStream(backup,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                byte[] buffer=new byte[128*1024];int n;
                while((n=source.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();saved.Write(buffer,0,n);}
                saved.Flush(true);
                if(!OperatingSystem.IsWindows())File.SetUnixFileMode(backup,File.GetUnixFileMode(path));
            }
            token.ThrowIfCancellationRequested();original.Refresh();
            if(original.LinkTarget!=null||original.Length!=length||original.LastWriteTimeUtc!=modified)throw new IOException("Original TAR changed while editing.");
            source.Dispose();File.Move(temp,path,true);replaced=true;return backup;
        }finally{
            if(File.Exists(temp))File.Delete(temp);
            if(!replaced&&backup!=null&&File.Exists(backup))File.Delete(backup);
        }
    }
}
