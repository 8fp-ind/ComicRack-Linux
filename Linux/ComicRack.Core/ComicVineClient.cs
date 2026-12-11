using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record OnlineIssue(string Number,string Title,string Date,string Summary,string Web,int Id=0)
{
    public Dictionary<string,string?> Extra {get;init;}=new();
}
public sealed record OnlineVolume(int Id,string Name,string Year,string Publisher,int Count)
{
    public override string ToString()=>$"{Name} ({Year}) — {Publisher} — {Count} issues [ID {Id}]";
}
public sealed record OnlineRun(string Series,string Volume,IReadOnlyList<LibraryBook> Books)
{
    public string Publisher=>Books.FirstOrDefault()?.Publisher.Trim()??"";
    public string EarliestYear=>Books.Select(b=>b.Year).Where(y=>int.TryParse(y,out int n)&&n>0).Order().FirstOrDefault()??"";
    public override string ToString()=>Series+(string.IsNullOrEmpty(Volume)?"":" (volume "+Volume+")")+(Publisher.Length==0?"":" — "+Publisher)+" — "+Books.Count+" comics";
}
public static class ComicVineBatch
{
    public static IReadOnlyList<OnlineRun> Group(IEnumerable<LibraryBook> books)=>books.DistinctBy(b=>b.Id)
        .GroupBy(b=>(b.Series.Trim().ToUpperInvariant(),b.Volume.Trim().ToUpperInvariant(),b.Publisher.Trim().ToUpperInvariant()))
        .Select(g=>new OnlineRun(g.First().Series.Trim(),g.First().Volume.Trim(),g.ToArray()))
        .OrderBy(g=>g.Series,StringComparer.OrdinalIgnoreCase).ThenBy(g=>g.Volume,NaturalNameComparer.Instance).ToArray();

    public static IReadOnlyList<OnlineVolume> RankVolumes(OnlineRun run,IEnumerable<OnlineVolume> volumes){
        int Score(OnlineVolume v){
            int score=0;
            if(v.Name.Trim().Equals(run.Series,StringComparison.OrdinalIgnoreCase))score+=8;
            if(run.Publisher.Length>0&&v.Publisher.Equals(run.Publisher,StringComparison.OrdinalIgnoreCase))score+=4;
            if(run.EarliestYear.Length>0&&v.Year==run.EarliestYear)score+=2;
            return score;
        }
        return volumes.DistinctBy(v=>v.Id).OrderByDescending(Score).ThenBy(v=>v.Name,StringComparer.OrdinalIgnoreCase).ThenBy(v=>v.Year).ThenBy(v=>v.Id).ToArray();
    }
    public static Dictionary<string,OnlineIssue> UniqueIndex(IEnumerable<OnlineIssue> issues)=>issues
        .Where(i=>!string.IsNullOrWhiteSpace(i.Number)).GroupBy(i=>ComicVineClient.NormalizeIssue(i.Number))
        .Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single(),StringComparer.Ordinal);

    public static Dictionary<string,string?> Changes(LibraryBook book,OnlineIssue issue,OnlineVolume? volume,bool onlyEmpty)
    {
        var patch=ComicVineClient.Patch(issue);
        patch.Remove("Series");
        if(volume!=null&&!string.IsNullOrWhiteSpace(volume.Publisher))patch["Publisher"]=volume.Publisher;
        if(onlyEmpty)foreach(var key in patch.Keys.Where(k=>!string.IsNullOrWhiteSpace(book.Field(k))&&book.Field(k)!="-1").ToArray())patch.Remove(key);
        patch=MetadataFields.Validate(patch);
        foreach(var key in patch.Keys.Where(k=>book.Field(k)==patch[k]).ToArray())patch.Remove(key);
        return patch;
    }
}
public sealed class ComicVineClient
{
    private static readonly HttpClient DefaultHttp=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(30)};
    private readonly HttpClient http;
    private readonly TimeSpan interval;
    private readonly SemaphoreSlim gate=new(1);
    private DateTimeOffset lastRequest=DateTimeOffset.MinValue;
    public ComicVineClient():this(DefaultHttp,TimeSpan.FromMilliseconds(1500)){}
    public ComicVineClient(HttpClient http,TimeSpan interval){this.http=http;this.interval=interval;}
    public static string NormalizeIssue(string value)=>
        decimal.TryParse(value.Trim(),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n)?n.ToString("G29",CultureInfo.InvariantCulture):value.Trim().ToUpperInvariant();
    public static OnlineIssue? Match(IEnumerable<OnlineIssue> issues,string number)
    {
        var matches=issues.Where(x=>NormalizeIssue(x.Number)==NormalizeIssue(number)).Take(2).ToArray();
        return matches.Length==1&&!string.IsNullOrWhiteSpace(number)?matches[0]:null;
    }
    private async Task<JsonDocument> Request(string key,string endpoint,IEnumerable<KeyValuePair<string,string>> parameters,CancellationToken token)
    {
        if(string.IsNullOrWhiteSpace(key))throw new ArgumentException("Enter a Comic Vine API key.");
        await gate.WaitAsync(token);
        try{
            var args=parameters.Concat(new[]{KeyValuePair.Create("format","json"),KeyValuePair.Create("api_key",key.Trim())});
            string url="https://comicvine.gamespot.com/api/"+endpoint+"?"+string.Join("&",args.Select(x=>Uri.EscapeDataString(x.Key)+"="+Uri.EscapeDataString(x.Value)));
            for(int attempt=0;;attempt++){
                token.ThrowIfCancellationRequested();
                var wait=interval-(DateTimeOffset.UtcNow-lastRequest);
                if(wait>TimeSpan.Zero)await Task.Delay(wait,token);
                using var request=new HttpRequestMessage(HttpMethod.Get,url);
                request.Headers.UserAgent.ParseAdd("ComicRack-Linux-Preview/0.1");
                lastRequest=DateTimeOffset.UtcNow;
                HttpResponseMessage response;
                try{response=await http.SendAsync(request,token);}
                catch(HttpRequestException) when(attempt<2){
                    await Task.Delay(TimeSpan.FromSeconds(1<<attempt),token);continue;
                }
                using(response){
                    int status=(int)response.StatusCode;
                    if((status==429||status==502||status==503||status==504)&&attempt<2){
                        TimeSpan retry=response.Headers.RetryAfter?.Delta??(response.Headers.RetryAfter?.Date is DateTimeOffset until?until-DateTimeOffset.UtcNow:TimeSpan.FromSeconds(1<<attempt));
                        if(retry>TimeSpan.FromSeconds(60))throw new IOException("Comic Vine requested a longer retry delay; retry later.");
                        await Task.Delay(retry<TimeSpan.Zero?TimeSpan.Zero:retry,token);continue;
                    }
                    if(!response.IsSuccessStatusCode)throw new IOException("Comic Vine HTTP status "+status+(status==429?"; rate limit reached.":""));
                    await using var stream=await response.Content.ReadAsStreamAsync(token);
                    var json=await JsonDocument.ParseAsync(stream,cancellationToken:token);
                    if(Int(json.RootElement,"status_code")!=1){json.Dispose();throw new IOException("Comic Vine rejected the request; check key or rate limit.");}
                    return json;
                }
            }
        }catch(HttpRequestException){throw new IOException("Comic Vine network request failed.");}
        catch(JsonException){throw new IOException("Comic Vine returned invalid JSON.");}
        catch(OperationCanceledException) when(!token.IsCancellationRequested){throw new IOException("Comic Vine request timed out.");}
        finally{gate.Release();}
    }
    public async Task TestConnectionAsync(string key,CancellationToken token=default)
    {
        using var json=await Request(key,"search/",new Dictionary<string,string>{
            ["query"]="Batman",["resources"]="volume",["limit"]="1",["field_list"]="id"},token);
        if(!json.RootElement.TryGetProperty("results",out var results)||results.ValueKind!=JsonValueKind.Array||!results.EnumerateArray().Any(v=>Int(v,"id")>0))
            throw new IOException("Comic Vine returned no valid volume for the connection test.");
    }
    public async Task<IReadOnlyList<OnlineVolume>> SearchVolumesAsync(string key,string query,CancellationToken token=default)
    {
        if(string.IsNullOrWhiteSpace(query))throw new ArgumentException("Enter a series title.");
        using var json=await Request(key,"search/",new Dictionary<string,string>{
            ["query"]=query.Trim(),["resources"]="volume",["limit"]="100",["field_list"]="id,name,start_year,publisher,count_of_issues"},token);
        return json.RootElement.GetProperty("results").EnumerateArray().Select(ParseVolume).Where(v=>v.Id>0).DistinctBy(v=>v.Id).ToArray();
    }
    private static OnlineVolume ParseVolume(JsonElement v)=>new(Int(v,"id"),Text(v,"name"),Text(v,"start_year"),NestedName(v,"publisher"),Int(v,"count_of_issues"));
    public async Task<OnlineVolume> GetVolumeAsync(string key,int volume,CancellationToken token=default){
        if(volume<=0)throw new ArgumentException("Enter a valid volume ID.");
        using var json=await Request(key,"volume/4050-"+volume+"/",new Dictionary<string,string>{
            ["field_list"]="id,name,start_year,publisher,count_of_issues"},token);
        var found=ParseVolume(json.RootElement.GetProperty("results"));
        if(found.Id!=volume||string.IsNullOrWhiteSpace(found.Name))throw new IOException("Comic Vine returned a different or invalid volume.");
        return found;
    }
    public async Task<IReadOnlyList<OnlineIssue>> GetVolumeIssuesAsync(string key,int volume,IProgress<int>? progress=null,CancellationToken token=default)
    {
        if(volume<=0)throw new ArgumentException("Enter a valid volume ID.");
        var issues=new List<OnlineIssue>();
        for(int offset=0;offset<10000;){
            using var json=await Request(key,"issues/",new Dictionary<string,string>{
                ["limit"]="100",["offset"]=offset.ToString(CultureInfo.InvariantCulture),["filter"]="volume:"+volume,
                ["field_list"]="id,issue_number,name,cover_date,description,site_detail_url"},token);
            var root=json.RootElement;var entries=root.GetProperty("results");int count=entries.GetArrayLength();
            foreach(var issue in entries.EnumerateArray())issues.Add(ParseIssue(issue));
            progress?.Report(issues.Count);offset+=count;
            int total=Int(root,"number_of_total_results");
            if(count==0&&offset<total)throw new IOException("Comic Vine returned an incomplete volume page.");
            if(count==0||total>0&&offset>=total||total==0&&count<100)return issues;
        }
        throw new IOException("Volume exceeds the preview pagination limit.");
    }
    public async Task<OnlineIssue> GetIssueDetailsAsync(string key,int id,CancellationToken token=default)
    {
        if(id<=0)throw new ArgumentException("Invalid issue ID.");
        using var json=await Request(key,"issue/4000-"+id+"/",new Dictionary<string,string>{
            ["field_list"]="id,issue_number,name,cover_date,description,site_detail_url,person_credits,character_credits,team_credits,location_credits,story_arc_credits,volume"},token);
        var value=json.RootElement.GetProperty("results");
        var issue=ParseIssue(value);
        if(issue.Id!=id)throw new IOException("Comic Vine returned a different issue ID.");
        var extras=new Dictionary<string,string?>();
        void Add(string field,string text){if(!string.IsNullOrWhiteSpace(text))extras[field]=text;}
        Add("Series",NestedName(value,"volume"));
        foreach(var (source,field) in new[]{("character_credits","Characters"),("team_credits","Teams"),("location_credits","Locations"),("story_arc_credits","StoryArc")})
            if(value.TryGetProperty(source,out var array)&&array.ValueKind==JsonValueKind.Array)
                Add(field,Join(array.EnumerateArray().Select(x=>Text(x,"name"))));
        var roles=new Dictionary<string,List<string>>();
        if(value.TryGetProperty("person_credits",out var people)&&people.ValueKind==JsonValueKind.Array)
            foreach(var person in people.EnumerateArray()){
                string name=Text(person,"name");
                foreach(var role in Text(person,"role").Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
                    string? field=role.ToLowerInvariant() switch{
                        "writer"=>"Writer","penciler" or "penciller"=>"Penciller","inker"=>"Inker","colorist"=>"Colorist",
                        "letterer"=>"Letterer","cover"=>"CoverArtist","editor"=>"Editor","translator"=>"Translator",_=>null};
                    if(field==null)continue;
                    if(!roles.TryGetValue(field,out var names))roles[field]=names=new();
                    names.Add(name);
                }
            }
        foreach(var pair in roles)Add(pair.Key,Join(pair.Value));
        return issue with {Extra=extras};
    }
    private static string Join(IEnumerable<string> names)=>string.Join(", ",names.Where(n=>!string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase));
    private static OnlineIssue ParseIssue(JsonElement issue)=>new(Text(issue,"issue_number"),Text(issue,"name"),Text(issue,"cover_date"),
        WebUtility.HtmlDecode(Regex.Replace(Text(issue,"description"),"<[^>]*>"," ",RegexOptions.None,TimeSpan.FromSeconds(1))).Trim(),Text(issue,"site_detail_url"),Int(issue,"id"));
    public static Dictionary<string,string?> Patch(OnlineIssue issue)
    {
        var patch=new Dictionary<string,string?>(issue.Extra);
        if(!string.IsNullOrWhiteSpace(issue.Title))patch["Title"]=issue.Title;
        if(!string.IsNullOrWhiteSpace(issue.Summary))patch["Summary"]=issue.Summary;
        if(!string.IsNullOrWhiteSpace(issue.Web))patch["Web"]=issue.Web;
        if(DateOnly.TryParseExact(issue.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)){
            patch["Year"]=date.Year.ToString(CultureInfo.InvariantCulture);patch["Month"]=date.Month.ToString(CultureInfo.InvariantCulture);patch["Day"]=date.Day.ToString(CultureInfo.InvariantCulture);
        }
        return patch;
    }
    private static string Text(JsonElement value,string key)=>value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(key,out var p)?p.ValueKind==JsonValueKind.String?p.GetString()??"":p.ValueKind==JsonValueKind.Number?p.GetRawText():"":"";
    private static int Int(JsonElement value,string key)=>int.TryParse(Text(value,key),out int n)?n:0;
    private static string NestedName(JsonElement value,string key)=>value.TryGetProperty(key,out var nested)?Text(nested,"name"):"";
}

public static class LocalApiKey
{
    public static string Load(string path) => File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    public static void Save(string path, string key)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options))
            using (var writer = new StreamWriter(stream)) writer.Write(key.Trim());
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
