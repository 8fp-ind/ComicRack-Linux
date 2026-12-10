namespace ComicRack.Linux.Core;

/// <summary>Hold a cooperative exclusive lock for the lifetime of an application session.</summary>
public sealed class LibrarySession : IDisposable
{
    private readonly FileStream stream;
    private LibrarySession(FileStream stream)=>this.stream=stream;
    public static LibrarySession Open(string libraryPath)
    {
        string directory=Path.GetDirectoryName(Path.GetFullPath(libraryPath))!;
        Directory.CreateDirectory(directory);
        string lockPath=Path.Combine(directory,"library.lock");
        if(new FileInfo(lockPath).LinkTarget!=null)throw new IOException("Library lock is a symbolic link.");
        try{
            var stream=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            return new LibrarySession(stream);
        }catch(IOException ex){throw new IOException("Another ComicRack Linux instance may be using this library. Close it before making changes.",ex);}
    }
    public void Dispose()=>stream.Dispose();
}
