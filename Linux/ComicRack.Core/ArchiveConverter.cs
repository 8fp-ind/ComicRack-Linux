using System.IO.Compression;
using SharpCompress.Archives;
namespace ComicRack.Linux.Core;

/// <summary>Copy an archive into a new ZIP-based comic without extracting files onto disk.</summary>
public static class ArchiveConverter
{
    public static void ConvertToCbz(string source,string destination,CancellationToken token=default,IReadOnlyDictionary<string,string?>? metadata=null)
    {
        source=Path.GetFullPath(source);destination=Path.GetFullPath(destination);
        if(!destination.EndsWith(".cbz",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Destination must be a CBZ file.");
        if(File.Exists(destination)||Directory.Exists(destination)||new FileInfo(destination).LinkTarget!=null)throw new IOException("Destination already exists.");
        for(var parent=new DirectoryInfo(Path.GetDirectoryName(destination)!);parent!=null;parent=parent.Parent)
            if(parent.LinkTarget!=null)throw new IOException("Conversion destination contains a symbolic link.");
        if(metadata?.Keys.Any(MetadataFields.IsLocalOnlyField)==true)throw new ArgumentException("Collection metadata cannot be embedded.");
        var patch=metadata==null?null:MetadataFields.Validate(metadata);
        var original=new FileInfo(source);long length=original.Length,ticks=original.LastWriteTimeUtc.Ticks;
        string temporary=destination+"."+Guid.NewGuid().ToString("N")+".cbz";
        try
        {
            if(ArchiveDetector.DetectFile(source)==ArchiveFormat.Pdf){
                var pages=ComicArchive.ListPages(source,token);
                PageExport.CreateComic(source,temporary,Enumerable.Range(0,pages.Count).ToArray(),token:token);
            }else{
            var sourceCheck=ArchiveVerification.Verify(source,token);
            if(!sourceCheck.Success)throw new InvalidDataException(sourceCheck.Error??"Source verification failed.");
            using(var archive=ArchiveFactory.OpenArchive(source))
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                using(var zip=new ZipArchive(output,ZipArchiveMode.Create,leaveOpen:true))
                {
                    var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    byte[] buffer=new byte[128*1024];
                    long total=0;int files=0;
                    foreach(var entry in archive.Entries)
                    {
                        token.ThrowIfCancellationRequested();
                        if(entry.IsDirectory)continue;
                        string name=(entry.Key??"").Replace('\\','/');
                        if(string.IsNullOrWhiteSpace(name)||name.StartsWith('/')||name.Contains(':')||
                            name.Split('/').Any(p=>p is ".." or "." or "" || p.Any(char.IsControl))||!names.Add(name))
                            throw new InvalidDataException("Unsafe or duplicate archive entry: "+name);
                        if(entry.Size<0||entry.Size>512L*1024*1024||++files>100000)throw new InvalidDataException("Archive conversion limit exceeded.");
                        using var input=entry.OpenEntryStream();
                        using var target=zip.CreateEntry(name,CompressionLevel.Optimal).Open();
                        long size=0;int read;
                        while((read=input.Read(buffer,0,buffer.Length))!=0)
                        {
                            token.ThrowIfCancellationRequested();size+=read;total+=read;
                            if(size>512L*1024*1024||total>20L*1024*1024*1024)throw new InvalidDataException("Archive conversion size limit exceeded.");
                            target.Write(buffer,0,read);
                        }
                        if(size!=entry.Size)throw new InvalidDataException("Entry size mismatch.");
                    }
                    if(files==0)throw new InvalidDataException("No entries to convert.");
                }
                output.Flush(true);
            }
            }
            if(patch?.Count>0)ZipMetadataWriter.Edit(temporary,patch,keepBackup:false,cancellationToken:token);
            var verified=ArchiveVerification.Verify(temporary,token);
            if(!verified.Success)throw new InvalidDataException(verified.Error??"Converted archive failed verification.");
            original.Refresh();
            if(original.Length!=length||original.LastWriteTimeUtc.Ticks!=ticks)throw new IOException("Source changed during conversion.");
            token.ThrowIfCancellationRequested();
            File.Move(temporary,destination,overwrite:false);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
