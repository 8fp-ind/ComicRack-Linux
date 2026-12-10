using SharpCompress.Archives;

namespace ComicRack.Linux.Core;

public sealed record ArchiveVerificationResult(string Path,bool Success,int Entries,long Bytes,string? Error);

public static class ArchiveVerification
{
    private static readonly uint[] CrcTable=Enumerable.Range(0,256).Select(n=>{
        uint c=(uint)n;for(int j=0;j<8;j++)c=(c&1)!=0?(c>>1)^0xedb88320u:c>>1;return c;
    }).ToArray();
    public static ArchiveVerificationResult Verify(string path,CancellationToken token=default)
    {
        int files=0;long total=0;
        try{
            var format=ArchiveDetector.DetectFile(path);
            if(format==ArchiveFormat.Unknown)throw new InvalidDataException("Unknown archive signature.");
            var original=new FileInfo(path);long length=original.Length,ticks=original.LastWriteTimeUtc.Ticks;
            if(format==ArchiveFormat.Pdf){
                var pages=PdfComic.ListPages(path,token);
                foreach(var page in pages){token.ThrowIfCancellationRequested();var bytes=PdfComic.Render(path,page.EntryIndex,token,800);files++;total+=bytes.Length;}
            }else{
                using var archive=ArchiveFactory.OpenArchive(path);
                var buffer=new byte[128*1024];
                foreach(var entry in archive.Entries){
                    token.ThrowIfCancellationRequested();
                    if(entry.IsDirectory)continue;
                    if(++files>100000||entry.Size<0||entry.Size>512L*1024*1024)throw new InvalidDataException("Entry count or size exceeds verification limit.");
                    using var stream=entry.OpenEntryStream();
                    uint crc=0xffffffff;long size=0;int n;
                    while((n=stream.Read(buffer,0,buffer.Length))>0){
                        token.ThrowIfCancellationRequested();size+=n;total+=n;
                        if(size>entry.Size||total>20L*1024*1024*1024)throw new InvalidDataException("Decompressed size exceeds verification limit.");
                        if(format is ArchiveFormat.Zip or ArchiveFormat.Rar4 or ArchiveFormat.Rar5)
                            for(int i=0;i<n;i++)crc=CrcTable[(crc^buffer[i])&255]^(crc>>8);
                    }
                    if(size!=entry.Size)throw new InvalidDataException("Entry length mismatch: "+entry.Key);
                    if(format is ArchiveFormat.Zip or ArchiveFormat.Rar4 or ArchiveFormat.Rar5)
                        if(~crc!=unchecked((uint)entry.Crc))throw new InvalidDataException("CRC mismatch: "+entry.Key);
                }
                if(files==0)throw new InvalidDataException("Archive has no files.");
            }
            original.Refresh();
            if(original.Length!=length||original.LastWriteTimeUtc.Ticks!=ticks)throw new IOException("Archive changed during verification.");
            return new(path,true,files,total,null);
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){return new(path,false,files,total,ex.Message);}
    }
}
