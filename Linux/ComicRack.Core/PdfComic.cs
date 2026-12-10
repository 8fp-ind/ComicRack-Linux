using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

/// <summary>Native Linux PDF rendering via the installed Poppler utilities. No shell invocation.</summary>
public static class PdfComic
{
    private const int MaxPages=20000;
    private const int MaxImageBytes=128*1024*1024;
    private static async Task<string> Run(string command,IEnumerable<string> args,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        var info=new ProcessStartInfo(command) { UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true };
        info.Environment["LC_ALL"]="C";
        foreach(string arg in args)info.ArgumentList.Add(arg);
        using var process=new Process { StartInfo=info };
        try{process.Start();}
        catch(System.ComponentModel.Win32Exception){throw new NotSupportedException("PDF support requires poppler-utils (pdfinfo and pdftoppm).");}
        var stdout=process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr=process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            var output=await stdout;
            var error=await stderr;
            if(process.ExitCode!=0)throw new InvalidDataException("PDF utility failed: "+error[..Math.Min(error.Length,300)]);
            return output;
        }
        catch(OperationCanceledException)
        {
            if(!process.HasExited){process.Kill(entireProcessTree:true);await process.WaitForExitAsync();}
            if(token.IsCancellationRequested)throw;
            throw new TimeoutException("PDF processing exceeded 45 seconds.");
        }
    }
    public static IReadOnlyList<ComicPage> ListPages(string path,CancellationToken token=default)
    {
        string output=Run("pdfinfo",new[]{Path.GetFullPath(path)},token).GetAwaiter().GetResult();
        var match=Regex.Match(output,@"^Pages:\s+(\d+)\s*$",RegexOptions.Multiline,TimeSpan.FromSeconds(1));
        if(!match.Success||!int.TryParse(match.Groups[1].Value,out int pages)||pages<1||pages>MaxPages)
            throw new InvalidDataException("Invalid or unsupported PDF page count.");
        return Enumerable.Range(0,pages).Select(i=>new ComicPage(i,$"Page {i+1}",0)).ToArray();
    }
    public static byte[] Render(string path,int index,CancellationToken token=default,int maxDimension=2400)
    {
        if(index<0||index>=MaxPages)throw new ArgumentOutOfRangeException(nameof(index));
        if(maxDimension<100||maxDimension>4000)throw new ArgumentOutOfRangeException(nameof(maxDimension));
        string temp=Directory.CreateTempSubdirectory("comicrack-pdf-").FullName;
        try
        {
            string page=(index+1).ToString(CultureInfo.InvariantCulture);
            string prefix=Path.Combine(temp,"page");
            Run("pdftoppm",new[]{"-f",page,"-l",page,"-scale-to",maxDimension.ToString(CultureInfo.InvariantCulture),"-png","-singlefile",Path.GetFullPath(path),prefix},token).GetAwaiter().GetResult();
            token.ThrowIfCancellationRequested();
            string output=prefix+".png";
            var file=new FileInfo(output);
            if(!file.Exists||file.Length<8||file.Length>MaxImageBytes)throw new InvalidDataException("PDF page rendering produced invalid output.");
            var data=File.ReadAllBytes(output);
            if(!data.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}))throw new InvalidDataException("PDF renderer did not produce PNG.");
            return data;
        }
        finally{Directory.Delete(temp,true);}
    }
}
