using System.IO.Compression;
using System.Text;

namespace ComicRack.Linux.Core;

public sealed record InstalledPlugin(string Folder,string Name,IReadOnlyList<ScriptCommand> Commands)
{
    public override string ToString()=>Name+" ("+Commands.Count+" annotated commands)";
}
public static class PluginPackages
{
    public static InstalledPlugin Install(string archivePath,string root,CancellationToken token=default)
    {
        if(ArchiveDetector.DetectFile(archivePath)!=ArchiveFormat.Zip)throw new InvalidDataException("Plugin package must be a ZIP or .crplugin archive.");
        Directory.CreateDirectory(root);
        string staging=Path.Combine(root,".pending-"+Guid.NewGuid().ToString("N"));
        string target=Path.Combine(root,"plugin-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try{
            using var zip=ZipFile.OpenRead(archivePath);
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=0;int count=0;
            foreach(var entry in zip.Entries){
                token.ThrowIfCancellationRequested();
                string name=entry.FullName.Replace('\\','/').TrimEnd('/');
                if(string.IsNullOrWhiteSpace(name)||name.StartsWith('/')||name.Contains(':')||name.Split('/').Any(p=>p is "" or "." or ".."||p.Any(char.IsControl)))
                    throw new InvalidDataException("Unsafe plugin entry: "+entry.FullName);
                if((entry.ExternalAttributes>>16&0xf000)==0xa000)throw new InvalidDataException("Plugin contains a symbolic link.");
                if(!names.Add(name)||++count>2000)throw new InvalidDataException("Duplicate entry or too many plugin entries.");
                string path=Path.Combine(staging,name);
                if(entry.FullName.EndsWith('/')||entry.FullName.EndsWith('\\')){Directory.CreateDirectory(path);continue;}
                if(entry.Length>32L*1024*1024||total+entry.Length>128L*1024*1024)throw new InvalidDataException("Plugin package exceeds extraction limits.");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var input=entry.Open();
                using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                byte[] buffer=new byte[65536];long size=0;int n;
                while((n=input.Read(buffer,0,buffer.Length))>0){
                    token.ThrowIfCancellationRequested();size+=n;total+=n;
                    if(size>entry.Length||total>128L*1024*1024)throw new InvalidDataException("Plugin extraction limit exceeded.");
                    output.Write(buffer,0,n);
                }
                if(size!=entry.Length)throw new InvalidDataException("Plugin entry size mismatch.");
            }
            var installed=Read(staging);
            if(installed.Commands.Count==0)throw new InvalidDataException("No annotated Python commands found. This package may need unsupported APIs.");
            Directory.Move(staging,target);
            return Read(target);
        }finally{if(Directory.Exists(staging))Directory.Delete(staging,true);}
    }
    public static InstalledPlugin Read(string folder)
    {
        var options=new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true};
        var manifests=Directory.EnumerateFiles(folder,"package.ini",options).Take(2).ToArray();
        string name=Path.GetFileName(folder);
        if(manifests.Length==1&&new FileInfo(manifests[0]).Length<=65536)
            foreach(string line in File.ReadLines(manifests[0])){
                var pair=line.Split('=',2);if(pair.Length==2&&pair[0].Trim().Equals("Name",StringComparison.OrdinalIgnoreCase)){name=pair[1].Trim();break;}
            }
        var commands=Directory.EnumerateFiles(folder,"*.py",options).SelectMany(PluginCatalog.Discover).ToArray();
        return new(folder,name,commands);
    }
    public static IReadOnlyList<InstalledPlugin> List(string root)
    {
        if(!Directory.Exists(root))return [];
        return Directory.EnumerateDirectories(root,"plugin-*").Where(p=>new DirectoryInfo(p).LinkTarget==null).Select(Read).ToArray();
    }
}
