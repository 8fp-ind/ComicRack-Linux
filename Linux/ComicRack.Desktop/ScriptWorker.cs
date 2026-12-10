using System.Diagnostics;
using System.Text.Json;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

internal static class ScriptWorker
{
    private static async Task<string> Drain(StreamReader reader)
    {
        char[] buffer=new char[4096];int read;var text=new System.Text.StringBuilder();
        while((read=await reader.ReadAsync(buffer))>0)
            if(text.Length<8192)text.Append(buffer,0,Math.Min(read,8192-text.Length));
        return text.ToString();
    }
    public static Task<IReadOnlyList<ScriptBook>> RunAsync(ScriptInput request,CancellationToken token=default)=>Run<ScriptBook>(request,token);
    public static Task<IReadOnlyList<Guid>> RunListAsync(ScriptInput request,CancellationToken token=default)=>Run<Guid>(request,token);
    public static async Task<bool> RunEventAsync(ScriptInput request,CancellationToken token=default)
    {
        var result=await Run<bool>(request,token);return result.Count==1?result[0]:throw new InvalidDataException("Invalid plugin event result.");
    }
    public static Task<IReadOnlyList<ScriptSearchLink>> RunSearchAsync(ScriptInput request,CancellationToken token=default)=>Run<ScriptSearchLink>(request,token);
    public static async Task<string> RunHtmlAsync(ScriptInput request,CancellationToken token=default)
    {
        var result=await Run<string>(request,token);return result.Count==1&&result[0].Length<=1024*1024?result[0]:throw new InvalidDataException("Invalid plugin HTML result.");
    }
    public static async Task<IReadOnlyList<PluginPanelRow>> RunPanelAsync(ScriptInput request,CancellationToken token=default)
        =>PluginVisuals.ValidatePanel(await Run<PluginPanelRow>(request,token));
    public static async Task<IReadOnlyList<PluginOverlayResult>> RunOverlayAsync(ScriptInput request,CancellationToken token=default)
        =>PluginVisuals.ValidateOverlay(request,await Run<PluginOverlayResult>(request,token));
    private static async Task<IReadOnlyList<T>> Run<T>(ScriptInput request,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        string dir=Directory.CreateTempSubdirectory("comicrack-script-").FullName;
        try{
            string input=Path.Combine(dir,"input.json"),output=Path.Combine(dir,"output.json");
            await File.WriteAllTextAsync(input,JsonSerializer.Serialize(request),token);
            bool csharp=request.ScriptPath.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)||request.ScriptPath.EndsWith(".csplugin",StringComparison.OrdinalIgnoreCase)||request.ScriptPath.EndsWith(".dll",StringComparison.OrdinalIgnoreCase);
            string executable=csharp?(Environment.ProcessPath??throw new InvalidOperationException("Cannot locate desktop executable.")):Path.Combine(AppContext.BaseDirectory,"legacy-worker","ComicRack.LegacyWorker");
            if(!File.Exists(executable))throw new FileNotFoundException("The script worker is not installed. Install the complete package.",executable);
            var info=new ProcessStartInfo(executable){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=dir};
            if(csharp){
                if(Path.GetFileNameWithoutExtension(executable)=="dotnet")info.ArgumentList.Add(typeof(ScriptWorker).Assembly.Location);
                info.ArgumentList.Add("--csharp-worker");
            }
            foreach(string arg in new[]{input,output})info.ArgumentList.Add(arg);
            using var process=Process.Start(info)??throw new IOException("Cannot start script worker.");
            var stdout=Drain(process.StandardOutput);var stderr=Drain(process.StandardError);
            try{
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(stdout,stderr).WaitAsync(timeout.Token);
            }
            catch(OperationCanceledException){
                if(!process.HasExited)process.Kill(entireProcessTree:true);
                if(token.IsCancellationRequested)throw;
                throw new TimeoutException("Script exceeded two minutes.");
            }
            if(process.ExitCode!=0)throw new InvalidOperationException("Script failed: "+await stderr);
            var file=new FileInfo(output);
            if(!file.Exists||file.Length>128L*1024*1024)throw new InvalidDataException("Script result missing or too large.");
            return JsonSerializer.Deserialize<List<T>>(await File.ReadAllTextAsync(output,token))??throw new InvalidDataException("Empty result.");
        }finally{Directory.Delete(dir,true);}
    }
}

