using System.Net.Http;

namespace ComicRack.Linux.Desktop;

internal static class PluginHostNetwork
{
    public static string Read(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var address)||address.Scheme is not ("http" or "https"))
            throw new ArgumentException("Only HTTP(S) plugin requests are supported.");
        using var handler=new HttpClientHandler{AllowAutoRedirect=false};
        using var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(30)};
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var response=client.GetAsync(address,HttpCompletionOption.ResponseHeadersRead,timeout.Token).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        using var input=response.Content.ReadAsStream(timeout.Token);
        using var output=new MemoryStream();
        byte[] buffer=new byte[65536];int read;
        while((read=input.ReadAsync(buffer,timeout.Token).AsTask().GetAwaiter().GetResult())>0){
            if(output.Length+read>8L*1024*1024)throw new IOException("Plugin response exceeds 8 MiB.");
            output.Write(buffer,0,read);
        }
        output.Position=0;
        using var reader=new StreamReader(output,System.Text.Encoding.UTF8,true);
        return reader.ReadToEnd();
    }
}
