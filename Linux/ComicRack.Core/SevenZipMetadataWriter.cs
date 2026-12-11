using System.Diagnostics;
using System.Security.Cryptography;
using SharpCompress.Archives;

namespace ComicRack.Linux.Core;

/// <summary>Update a private sibling copy with the native 7z executable; verify every untouched entry before replacement.</summary>
public static class SevenZipMetadataWriter
{
    private sealed record EntryDigest(string Name,bool Directory,long Size,string Hash);
    private const long TotalLimit=20L*1024*1024*1024;
    private static List<EntryDigest> Digest(string path,CancellationToken token,out string? metadataName,out string? metadataHash)
    {
        metadataName=null;metadataHash=null;
        using var archive=ArchiveFactory.OpenArchive(path);
        var results=new List<EntryDigest>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        byte[] buffer=new byte[128*1024];long total=0;int count=0;
        foreach(var entry in archive.Entries){
            token.ThrowIfCancellationRequested();
            string name=entry.Key??"";
            string normalized=name.Replace('\\','/').TrimEnd('/');
            if(++count>100000||string.IsNullOrWhiteSpace(normalized)||normalized.StartsWith('/')||normalized.Contains(':')||
               normalized.Split('/').Any(p=>p is "" or "." or ".."||p.Any(char.IsControl))||!names.Add(normalized))
                throw new InvalidDataException("Unsafe or duplicate 7z entry.");
            if(entry.IsDirectory){results.Add(new(name,true,0,""));continue;}
            if(entry.Size<0||entry.Size>512L*1024*1024||(total+=entry.Size)>TotalLimit)throw new InvalidDataException("7z edit limit exceeded.");
            using var input=entry.OpenEntryStream();using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size=0;int n;
            while((n=input.Read(buffer,0,buffer.Length))>0){
                token.ThrowIfCancellationRequested();size+=n;
                if(size>entry.Size)throw new InvalidDataException("7z entry length mismatch.");
                hash.AppendData(buffer,0,n);
            }
            if(size!=entry.Size)throw new InvalidDataException("7z entry length mismatch.");
            string digest=Convert.ToHexString(hash.GetHashAndReset());
            if(name.Equals("ComicInfo.xml",StringComparison.OrdinalIgnoreCase)){
                if(entry.Size>8*1024*1024)throw new InvalidDataException("Oversized ComicInfo.xml.");
                metadataName=name;metadataHash=digest;
            }else results.Add(new(name,false,size,digest));
        }
        return results.OrderBy(x=>x.Name,StringComparer.Ordinal).ToList();
    }
    private static async Task Run(string directory,string[] args,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var info=new ProcessStartInfo("7z"){WorkingDirectory=directory,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in args)info.ArgumentList.Add(arg);
        using var process=new Process{StartInfo=info};
        try{process.Start();}catch(System.ComponentModel.Win32Exception){throw new NotSupportedException("7z editing requires the installed p7zip-full package.");}
        var stdout=process.StandardOutput.BaseStream.CopyToAsync(Stream.Null,timeout.Token);
        var stderr=process.StandardError.BaseStream.CopyToAsync(Stream.Null,timeout.Token);
        try{
            await process.WaitForExitAsync(timeout.Token);await Task.WhenAll(stdout,stderr);
            if(process.ExitCode!=0)throw new IOException("7z metadata update failed (exit "+process.ExitCode+").");
        }catch(OperationCanceledException){
            if(!process.HasExited){process.Kill(entireProcessTree:true);await process.WaitForExitAsync();}
            token.ThrowIfCancellationRequested();throw new TimeoutException("7z metadata update timed out.");
        }
    }
    private static void Copy(Stream source,string destination,CancellationToken token,Action? onCreated=null)
    {
        using var target=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        onCreated?.Invoke();
        byte[] buffer=new byte[128*1024];int n;
        while((n=source.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();target.Write(buffer,0,n);}
        target.Flush(true);
    }
    public static string? Edit(string path,IReadOnlyDictionary<string,string?> changes,CancellationToken token=default)
    {
        if(changes.Keys.Any(MetadataFields.IsLocalOnlyField))throw new ArgumentException("Collection metadata cannot be embedded.");
        if(changes.Count==0)return null;
        return EditDocument(path,info=>{foreach(var pair in changes)info.Set(pair.Key,pair.Value);},token);
    }
    public static string? EditPages(string path,IReadOnlyList<PageMetadata> changes,CancellationToken token=default)
    {
        if(changes.Count==0)return null;
        return EditDocument(path,info=>{foreach(var page in changes)info.SetPage(page);},token);
    }
    private static string EditDocument(string path,Action<ComicInfoDocument> edit,CancellationToken token)
    {
        path=Path.GetFullPath(path);var original=new FileInfo(path);
        if(original.LinkTarget!=null)throw new IOException("Symbolic links cannot be edited.");
        if(ArchiveDetector.DetectFile(path)!=ArchiveFormat.SevenZip)throw new NotSupportedException("Expected 7z archive.");
        token.ThrowIfCancellationRequested();
        string work=Path.Combine(Path.GetDirectoryName(path)!,".comicrack-"+Guid.NewGuid().ToString("N"));
        if(OperatingSystem.IsWindows())Directory.CreateDirectory(work);else Directory.CreateDirectory(work,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        string temp=Path.Combine(work,"archive.7z"),xmlPath=Path.Combine(work,"ComicInfo.xml");
        string backup=path+"."+Guid.NewGuid().ToString("N")+".bak";bool replaced=false,backupCreated=false;
        try{
            using var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            long length=source.Length;DateTime modified=original.LastWriteTimeUtc;
            Copy(source,temp,token);
            var before=Digest(temp,token,out string? oldName,out _);
            var info=ComicArchive.ReadMetadata(temp,token)??ComicInfoDocument.Empty();
            edit(info);
            using(var xml=new FileStream(xmlPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)){info.Write(xml);if(xml.Length>8*1024*1024)throw new InvalidDataException("Metadata exceeds size limit.");xml.Flush(true);}
            string expectedHash;using(var xml=File.OpenRead(xmlPath))expectedHash=Convert.ToHexString(SHA256.HashData(xml));
            if(oldName!=null)Run(work,new[]{"d","-t7z","-y","-spd","--","archive.7z",oldName},token).GetAwaiter().GetResult();
            Run(work,new[]{"a","-t7z","-y","-spd","-ms=off","--","archive.7z","ComicInfo.xml"},token).GetAwaiter().GetResult();
            var after=Digest(temp,token,out string? name,out string? hash);
            if(name!="ComicInfo.xml"||hash!=expectedHash||!before.SequenceEqual(after)||ComicArchive.ReadMetadata(temp,token)==null)
                throw new IOException("7z entry verification failed; original retained.");
            using(var flush=new FileStream(temp,FileMode.Open,FileAccess.Write,FileShare.None))flush.Flush(true);
            if(!OperatingSystem.IsWindows())File.SetUnixFileMode(temp,File.GetUnixFileMode(path));
            source.Position=0;Copy(source,backup,token,()=>backupCreated=true);
            if(!OperatingSystem.IsWindows())File.SetUnixFileMode(backup,File.GetUnixFileMode(path));
            token.ThrowIfCancellationRequested();original.Refresh();
            if(original.LinkTarget!=null||original.Length!=length||original.LastWriteTimeUtc!=modified)throw new IOException("Original 7z changed while editing.");
            source.Dispose();File.Move(temp,path,true);replaced=true;return backup;
        }finally{
            if(!replaced&&backupCreated&&File.Exists(backup))File.Delete(backup);
            Directory.Delete(work,true);
        }
    }
}
