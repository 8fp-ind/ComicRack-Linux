using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ComicRack.Linux.Core;

// Stored separately from library backups. A restored library cannot authorize automatic execution.
public sealed record PluginEventApproval(string Path,string Method,string Hook,string Fingerprint);
public static class PluginEventTrust
{
    public static string Fingerprint(string folder)
    {
        folder=Path.GetFullPath(folder);
        if(new DirectoryInfo(folder).LinkTarget!=null)throw new InvalidDataException("Symlinked plugin folder.");
        var options=new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
        var files=Directory.EnumerateFiles(folder,"*",options).OrderBy(x=>x,StringComparer.Ordinal).Take(2001).ToArray();
        if(files.Length>2000||files.Sum(x=>new FileInfo(x).Length)>256L*1024*1024)throw new InvalidDataException("Plugin package exceeds trust fingerprint limits.");
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(string file in files){
            digest.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(folder,file)+"\0"));
            using var input=File.OpenRead(file);
            digest.AppendData(SHA256.HashData(input));
        }
        return Convert.ToHexString(digest.GetHashAndReset());
    }
    public static IReadOnlyList<PluginEventApproval> Load(string path)
    {
        if(!File.Exists(path))return [];
        if(new FileInfo(path).Length>1024*1024)throw new InvalidDataException("Event approvals exceed size limit.");
        return JsonSerializer.Deserialize<List<PluginEventApproval>>(File.ReadAllText(path))??[];
    }
    public static void Save(string path,IEnumerable<PluginEventApproval> approvals)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write)){
                JsonSerializer.Serialize(stream,approvals.ToArray());stream.Flush(true);
            }
            File.Move(temporary,path,true);
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    public static IReadOnlyList<ScriptCommand> Authorized(string root,string path,string hook)
    {
        var approvals=Load(path);
        if(approvals.Count==0)return [];
        var result=new List<ScriptCommand>();
        foreach(var package in PluginPackages.List(root)){
            var candidates=package.Commands.Where(c=>c.IsEvent&&c.Hook==hook&&approvals.Any(a=>a.Path==c.Path&&a.Method==c.Method&&a.Hook==hook)).ToArray();
            if(candidates.Length==0)continue;
            string fingerprint=Fingerprint(package.Folder);
            result.AddRange(candidates.Where(c=>approvals.Any(a=>a.Path==c.Path&&a.Method==c.Method&&a.Hook==hook&&a.Fingerprint==fingerprint)));
        }
        return result;
    }
}
