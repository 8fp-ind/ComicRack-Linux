using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record LeagueIssue(string Series,string Number,string Url,Dictionary<string,string?> Fields);
public sealed class LeagueComicGeeksClient : IDisposable
{
    private readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(30)};
    private DateTimeOffset next=DateTimeOffset.MinValue;
    private readonly Dictionary<string,LeagueIssue> cache=new(StringComparer.Ordinal);
    private const int Limit=2*1024*1024;
    public static Uri IssueUri(string value)
    {
        if(!Uri.TryCreate(value.Trim(),UriKind.Absolute,out var u)||u.Scheme!="https"||
           !(u.Host=="leagueofcomicgeeks.com"||u.Host=="www.leagueofcomicgeeks.com")||
           !u.IsDefaultPort||u.UserInfo.Length!=0||u.Query.Length!=0||
           !Regex.IsMatch(u.AbsolutePath,@"^/comic/[0-9]+(?:/[a-zA-Z0-9_-]+)?/?$"))
            throw new ArgumentException("Use a public HTTPS League of Comic Geeks issue URL (/comic/id/slug), without query parameters.");
        return new Uri(u.GetLeftPart(UriPartial.Path));
    }
    public async Task<LeagueIssue> FetchAsync(string value,CancellationToken token)
    {
        var uri=IssueUri(value);
        if(cache.TryGetValue(uri.AbsoluteUri,out var found))return found;
        var wait=next-DateTimeOffset.UtcNow;if(wait>TimeSpan.Zero)await Task.Delay(wait,token);
        next=DateTimeOffset.UtcNow.AddSeconds(3);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));token=deadline.Token;
        using var request=new HttpRequestMessage(HttpMethod.Get,uri);
        request.Headers.UserAgent.ParseAdd("ComicRackLinux-Experimental/0.1");
        request.Headers.Accept.ParseAdd("text/html");
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
        if(!response.IsSuccessStatusCode)throw new HttpRequestException("League returned HTTP "+(int)response.StatusCode+"; stopping the batch, no bypass or retry.");
        if(response.Content.Headers.ContentType?.MediaType!="text/html")throw new IOException("Expected an HTML issue page.");
        if(response.Content.Headers.ContentLength>Limit)throw new IOException("Issue page exceeds size limit.");
        using var stream=await response.Content.ReadAsStreamAsync(token);
        using var buffer=new MemoryStream();var chunk=new byte[8192];
        int count;while((count=await stream.ReadAsync(chunk.AsMemory(),token))>0){
            if(buffer.Length+count>Limit)throw new IOException("Issue page exceeds size limit.");
            buffer.Write(chunk,0,count);
        }
        var issue=Parse(uri,Encoding.UTF8.GetString(buffer.ToArray()));
        cache[uri.AbsoluteUri]=issue;return issue;
    }
    private static string Clean(string value)=>WebUtility.HtmlDecode(Regex.Replace(value,@"<[^>]*>"," ")).Trim();
    private static string Str(JsonElement e,string key)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(key,out var v)?
        v.ValueKind==JsonValueKind.String?v.GetString()??"":v.ValueKind==JsonValueKind.Number?v.GetRawText():"":"";
    private static string Names(JsonElement e,string key){
        if(e.ValueKind!=JsonValueKind.Object||!e.TryGetProperty(key,out var v))return "";
        string Name(JsonElement n)=>n.ValueKind==JsonValueKind.String?n.GetString()??"":Str(n,"name");
        return v.ValueKind==JsonValueKind.Array?string.Join(", ",v.EnumerateArray().Select(Name).Where(n=>n.Length>0)):Name(v);
    }
    private static IEnumerable<JsonElement> Nodes(JsonElement e){
        if(e.ValueKind==JsonValueKind.Array){foreach(var item in e.EnumerateArray())foreach(var n in Nodes(item))yield return n;}
        else if(e.ValueKind==JsonValueKind.Object){yield return e;if(e.TryGetProperty("@graph",out var graph))foreach(var n in Nodes(graph))yield return n;}
    }
    public static LeagueIssue Parse(Uri uri,string html)
    {
        uri=IssueUri(uri.AbsoluteUri);
        if(html.Length>Limit)throw new IOException("Issue page exceeds size limit.");
        var meta=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(Match tag in Regex.Matches(html,@"<meta\b[^>]*>",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2))){
            var attrs=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(Match a in Regex.Matches(tag.Value,@"([\w:-]+)\s*=\s*(['""])(.*?)\2",RegexOptions.Singleline))
                attrs[a.Groups[1].Value]=Clean(a.Groups[3].Value);
            if(attrs.TryGetValue("content",out var content)){
                var k=attrs.GetValueOrDefault("property",attrs.GetValueOrDefault("name",""));
                if(k.Length>0)meta.TryAdd(k,content);
            }
        }
        string series="",number="",display=meta.GetValueOrDefault("og:title","");
        var fields=new Dictionary<string,string?>{{"Web",uri.AbsoluteUri}};
        void Add(string k,string v){v=Clean(v);if(v.Length>0)fields[k]=v;}
        foreach(Match script in Regex.Matches(html,@"<script\b[^>]*type\s*=\s*['""]application/ld\+json['""][^>]*>(.*?)</script\s*>",RegexOptions.IgnoreCase|RegexOptions.Singleline,TimeSpan.FromSeconds(2))){
            try{
                using var doc=JsonDocument.Parse(script.Groups[1].Value);
                foreach(var node in Nodes(doc.RootElement)){
                    var type=Str(node,"@type");
                    if(type!="ComicIssue"&&type!="Book")continue;
                    var n=Str(node,"issueNumber");
                    var s=Names(node,"partOfSeries");if(s.Length==0)s=Names(node,"isPartOf");
                    if(s.Length==0||n.Length==0)continue;
                    if(series.Length>0&&(series!=s||number!=n))throw new InvalidDataException("Conflicting issue identities.");
                    series=s;number=n;
                    Add("Publisher",Names(node,"publisher"));Add("Writer",Names(node,"author"));
                    Add("Summary",Str(node,"description"));
                    if(int.TryParse(Str(node,"numberOfPages"),out var pages)&&pages>0)Add("PageCount",pages.ToString(CultureInfo.InvariantCulture));
                    if(DateOnly.TryParseExact(Str(node,"datePublished"),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)){
                        Add("Year",date.Year.ToString(CultureInfo.InvariantCulture));Add("Month",date.Month.ToString(CultureInfo.InvariantCulture));Add("Day",date.Day.ToString(CultureInfo.InvariantCulture));
                    }
                }
            }catch(JsonException){}
        }
        if(series.Length==0){
            if(display.Length==0){var title=Regex.Match(html,@"<title\b[^>]*>(.*?)</title>",RegexOptions.IgnoreCase|RegexOptions.Singleline,TimeSpan.FromSeconds(2));display=Clean(title.Groups[1].Value);}
            var m=Regex.Match(display,@"^(?<series>.+?)\s+#(?<number>[\w.+/-]+)(?:\s|$)",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
            if(!m.Success)throw new InvalidDataException("No recognizable issue identity; page layout or access may have changed.");
            series=m.Groups["series"].Value.Trim();number=m.Groups["number"].Value;
        }
        if(!fields.ContainsKey("Summary"))Add("Summary",meta.GetValueOrDefault("og:description",""));
        return new LeagueIssue(Clean(series),Clean(number),uri.AbsoluteUri,fields);
    }
    public static bool Matches(LeagueIssue issue,LibraryBook book)=>
        issue.Series.Trim().Equals(book.Series.Trim(),StringComparison.OrdinalIgnoreCase)&&
        ComicVineClient.NormalizeIssue(issue.Number)==ComicVineClient.NormalizeIssue(book.Number);
    public static Dictionary<string,string?> Changes(LeagueIssue issue,LibraryBook book,bool fill)
    {
        if(!Matches(issue,book))throw new InvalidDataException("Issue identity does not match.");
        if(issue.Fields.TryGetValue("Publisher",out var publisher)&&!string.IsNullOrWhiteSpace(book.Publisher)&&
            !string.Equals(publisher,book.Publisher,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Publisher differs; skipped to prevent an incorrect match.");
        var patch=issue.Fields.Where(p=>!fill||string.IsNullOrWhiteSpace(book.Field(p.Key))||book.Field(p.Key)=="-1")
            .Where(p=>book.Field(p.Key)!=p.Value).ToDictionary(p=>p.Key,p=>p.Value);
        // Archive page count describes the local file, not the provider edition.
        patch.Remove("PageCount");
        return MetadataFields.Validate(patch);
    }
    public void Dispose()=>http.Dispose();
}