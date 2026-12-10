namespace ComicRack.Linux.Core;

public sealed record ScanProgress(int Seen,int Reused,int Inspected);
public sealed record ScanReport(IReadOnlyList<LibraryBook> Changed,ScanProgress Progress);

public static class IncrementalScan
{
    public static Task<ScanReport> RunAsync(IEnumerable<string> roots,IEnumerable<LibraryBook> existing,
        bool force=false,IProgress<ScanProgress>? progress=null,CancellationToken token=default)
    {
        var folders=roots.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToArray();
        var index=existing.ToDictionary(b=>b.Path,StringComparer.Ordinal);
        return Task.Run(()=>{
            var changed=new List<LibraryBook>();
            var visited=new HashSet<string>(StringComparer.Ordinal);
            int reused=0,inspected=0;
            var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
            foreach(string folder in folders)
            {
                token.ThrowIfCancellationRequested();
                if(!Directory.Exists(folder))throw new DirectoryNotFoundException("Scan root missing: "+folder);
                foreach(string file in Directory.EnumerateFiles(folder,"*",options))
                {
                    token.ThrowIfCancellationRequested();
                    if(!LocalLibrary.IsComicPath(file)||!visited.Add(file))continue;
                    bool unchanged=false;
                    if(!force&&index.TryGetValue(file,out var old)&&old.ScanError==null&&old.ScannedLength.HasValue&&old.ScannedWriteTicks.HasValue)
                    {
                        try{
                            var info=new FileInfo(file);
                            unchanged=info.Length==old.ScannedLength&&info.LastWriteTimeUtc.Ticks==old.ScannedWriteTicks;
                        }catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                    if(unchanged)reused++;
                    else{changed.Add(LocalLibrary.Inspect(file,token));inspected++;}
                    if(visited.Count%50==0)progress?.Report(new(visited.Count,reused,inspected));
                }
            }
            var result=new ScanProgress(visited.Count,reused,inspected);
            progress?.Report(result);
            return new ScanReport(changed,result);
        },token);
    }
}
