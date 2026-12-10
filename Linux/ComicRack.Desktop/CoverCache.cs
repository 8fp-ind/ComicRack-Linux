using System.Security.Cryptography;
using System.Text;
using SkiaSharp;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

/// <summary>Best-effort thumbnail cache; never writes to comic archives or the library database.</summary>
internal sealed class CoverCache
{
    private readonly string directory;
    private readonly long maxBytes;
    private int writes;
    private readonly object cleanupGate=new();
    public static CoverCache Shared {get;}=new(DefaultDirectory());
    internal CoverCache(string directory,long maxBytes=512L*1024*1024){this.directory=directory;this.maxBytes=maxBytes;}
    private static string DefaultDirectory()
    {
        string? root=Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if(string.IsNullOrWhiteSpace(root))root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".cache");
        return Path.Combine(root,"comicrack-linux","covers-v1");
    }
    private static string Fingerprint(string path,int width)
    {
        var info=new FileInfo(path);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path)+"\n"+info.Length+"\n"+info.LastWriteTimeUtc.Ticks+"\n"+width)));
    }
    internal byte[]? Load(string path,int width,CancellationToken token=default)
    {
        if(width<64||width>1024)throw new ArgumentOutOfRangeException(nameof(width));
        token.ThrowIfCancellationRequested();
        string key=Fingerprint(path,width),target=Path.Combine(directory,key+".png");
        try{
            var info=new FileInfo(target);
            if(info.Exists&&info.Length>0&&info.Length<=8*1024*1024&&info.LinkTarget==null){
                byte[] cached=File.ReadAllBytes(target);
                using var codec=SKCodec.Create(new MemoryStream(cached));
                if(codec!=null&&codec.Info.Width<=width&&codec.Info.Width>0&&codec.Info.Height>0&&codec.Info.Height<=4096){
                    token.ThrowIfCancellationRequested();
                    try{File.SetLastWriteTimeUtc(target,DateTime.UtcNow);}catch(IOException){}catch(UnauthorizedAccessException){}
                    return cached;
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        var pages=ComicArchive.ListPages(path,token);
        if(pages.Count==0)return null;
        byte[] source;
        if(ArchiveDetector.DetectFile(path)==ArchiveFormat.Pdf)source=PdfComic.Render(path,0,token,width);
        else{
            int index=0;
            try{index=ReaderLayout.CoverIndex(ComicArchive.ReadMetadata(path,token),pages.Count);}
            catch(Exception ex) when(ex is not OperationCanceledException){}
            source=ComicArchive.ReadPage(path,pages[index],token);
        }
        token.ThrowIfCancellationRequested();
        using var data=SKData.CreateCopy(source);
        using var decoder=SKCodec.Create(data)??throw new InvalidDataException("Cannot decode cover.");
        int w=decoder.Info.Width,h=decoder.Info.Height;
        if(w<=0||h<=0||(long)w*h>40_000_000)throw new InvalidDataException("Cover exceeds decoding limit.");
        using var bitmap=SKBitmap.Decode(data)??throw new InvalidDataException("Cannot decode cover.");
        double scale=Math.Min(1,Math.Min((double)width/w,4096.0/h));
        int tw=Math.Max(1,(int)Math.Round(w*scale)),th=Math.Max(1,(int)Math.Round(h*scale));
        using var thumb=new SKBitmap(tw,th);
        using(var canvas=new SKCanvas(thumb)){canvas.Clear(SKColors.Transparent);canvas.DrawBitmap(bitmap,new SKRect(0,0,tw,th));canvas.Flush();}
        using var image=SKImage.FromBitmap(thumb);
        using var encoded=image.Encode(SKEncodedImageFormat.Png,100);
        byte[] bytes=encoded.ToArray();
        token.ThrowIfCancellationRequested();
        if(bytes.Length<=8*1024*1024&&Fingerprint(path,width)==key)
        {
            string temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                Directory.CreateDirectory(directory);
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(bytes);
                File.Move(temp,target,true);
                if(Interlocked.Increment(ref writes)%64==1)Prune();
            }catch(IOException){}catch(UnauthorizedAccessException){}
            finally{try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        return bytes;
    }
    internal void Prune()
    {
        lock(cleanupGate){
            try{
                if(!Directory.Exists(directory))return;
                var entries=new DirectoryInfo(directory).EnumerateFiles("*.png").Where(f=>f.LinkTarget==null).OrderBy(f=>f.LastWriteTimeUtc).ToArray();
                long total=entries.Sum(f=>f.Length);
                foreach(var item in entries){
                    if(total<=maxBytes)break;
                    long length=item.Length;
                    try{item.Delete();total-=length;}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
