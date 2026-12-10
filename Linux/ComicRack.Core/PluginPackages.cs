using System.IO.Compression;
using System.Text;

namespace ComicRack.Linux.Core;

public sealed record InstalledPlugin(string Folder,string Name,IReadOnlyList<ScriptCommand> Commands,bool Enabled=true,bool Archived=false)
{
    public override string ToString()=>Name+" ("+Commands.Count+" annotated commands)"+(Archived?" [removed]":Enabled?"":" [disabled]");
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
            if(installed.Commands.Count==0)throw new InvalidDataException("No recognized Python XML/annotated commands, C# source markers or managed plugins found. This package may need unsupported APIs.");
            Directory.Move(staging,target);
            return Read(target);
        }finally{if(Directory.Exists(staging))Directory.Delete(staging,true);}
    }
    public static InstalledPlugin Read(string folder)
    {
        var options=new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true};
        var manifests=Directory.EnumerateFiles(folder,"*",options).Where(p=>Path.GetFileName(p).Equals("package.ini",StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        string name=Path.GetFileName(folder);
        if(manifests.Length==1&&new FileInfo(manifests[0]).Length<=65536)
            foreach(string line in File.ReadLines(manifests[0])){
                var pair=line.Split('=',2);if(pair.Length==2&&pair[0].Trim().Equals("Name",StringComparison.OrdinalIgnoreCase)){name=pair[1].Trim();break;}
            }
        var commands=Directory.EnumerateFiles(folder,"*.py",options).SelectMany(PluginCatalog.Discover)
            .Concat(Directory.EnumerateFiles(folder,"*.xml",options).SelectMany(p=>{try{return PluginCatalog.DiscoverXml(p);}catch(System.Xml.XmlException){return Array.Empty<ScriptCommand>();}}))
            .Concat(Directory.EnumerateFiles(folder,"*.csplugin",options).SelectMany(p=>PluginCatalog.SourceHooks.Select(hook=>new ScriptCommand(p,"Execute",Path.GetFileNameWithoutExtension(p),hook,"Candidate source plugin hook; actual interface verified during compilation."))))
            .Concat(Directory.EnumerateFiles(folder,"*.dll",options).Where(PluginCatalog.IsCompiledCandidate).SelectMany(p=>PluginCatalog.SourceHooks.Select(hook=>new ScriptCommand(p,"Execute",Path.GetFileNameWithoutExtension(p),hook,"Candidate portable compiled plugin; compatibility verified only on explicit execution.")))).DistinctBy(c=>(c.Path,c.Method,c.Hook)).ToArray();
        string folderName=Path.GetFileName(folder);
        return new(folder,name,commands,folderName.StartsWith("plugin-",StringComparison.Ordinal),folderName.StartsWith("removed-",StringComparison.Ordinal));
    }
    public static IReadOnlyList<InstalledPlugin> List(string root,bool includeDisabled=false,bool includeRemoved=false)
    {
        if(!Directory.Exists(root))return [];
        return Directory.EnumerateDirectories(root).Where(p=>{
            string name=Path.GetFileName(p);
            return (name.StartsWith("plugin-",StringComparison.Ordinal)||includeDisabled&&name.StartsWith("disabled-plugin-",StringComparison.Ordinal)||includeRemoved&&name.StartsWith("removed-plugin-",StringComparison.Ordinal))&&new DirectoryInfo(p).LinkTarget==null;
        }).Select(Read).OrderBy(p=>p.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static void Archive(string root,InstalledPlugin plugin,bool removed)
    {
        root=Path.GetFullPath(root);
        string folder=Path.GetFullPath(plugin.Folder),name=Path.GetFileName(folder);
        if(Path.GetDirectoryName(folder)!=root||new DirectoryInfo(folder).LinkTarget!=null)throw new InvalidOperationException("Not a managed package folder.");
        if(removed){
            if(name.StartsWith("disabled-plugin-",StringComparison.Ordinal))name=name["disabled-".Length..];
            if(!name.StartsWith("plugin-",StringComparison.Ordinal))throw new InvalidOperationException("Package cannot be removed.");
            Directory.Move(folder,Path.Combine(root,"removed-"+name));
        }else{
            if(!name.StartsWith("removed-plugin-",StringComparison.Ordinal))throw new InvalidOperationException("Package is not removed.");
            Directory.Move(folder,Path.Combine(root,"disabled-"+name["removed-".Length..]));
        }
    }
    public static void SetEnabled(string root,InstalledPlugin plugin,bool enabled)
    {
        root=Path.GetFullPath(root);
        string folder=Path.GetFullPath(plugin.Folder),name=Path.GetFileName(folder);
        if(Path.GetDirectoryName(folder)!=root||new DirectoryInfo(folder).LinkTarget!=null||
            !(name.StartsWith("plugin-",StringComparison.Ordinal)||name.StartsWith("disabled-plugin-",StringComparison.Ordinal)))
            throw new InvalidOperationException("Not a managed plugin directory.");
        bool current=!name.StartsWith("disabled-",StringComparison.Ordinal);
        if(current==enabled)return;
        string target=Path.Combine(root,enabled?name["disabled-".Length..]:"disabled-"+name);
        Directory.Move(folder,target);
    }
}
