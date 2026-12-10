using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed record OnlineIssue(string Number, string Title, string Date, string Summary, string Web);

public sealed class ComicVineClient
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(30) };

    public static string NormalizeIssue(string value) =>
        decimal.TryParse(value.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var n) ? n.ToString("G29", CultureInfo.InvariantCulture) : value.Trim().ToUpperInvariant();

    public static OnlineIssue? Match(IEnumerable<OnlineIssue> issues, string number)
    {
        var matches = issues.Where(x => NormalizeIssue(x.Number) == NormalizeIssue(number)).Take(2).ToArray();
        return matches.Length == 1 && !string.IsNullOrWhiteSpace(number) ? matches[0] : null;
    }

    public async Task<IReadOnlyList<OnlineIssue>> GetVolumeIssuesAsync(string key, int volume,
        IProgress<int>? progress = null, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(key) || volume <= 0) throw new ArgumentException("An API key and valid volume ID are required.");
        var issues = new List<OnlineIssue>();
        for (int offset = 0; offset < 10000;)
        {
            if (offset > 0) await Task.Delay(TimeSpan.FromSeconds(1.2), token);
            var url = "https://comicvine.gamespot.com/api/issues/?format=json&limit=100&offset=" + offset +
                "&filter=volume:" + volume + "&field_list=issue_number,name,cover_date,description,site_detail_url&api_key=" +
                Uri.EscapeDataString(key);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("ComicRack-Linux-Preview/0.1");
            try
            {
                using var response = await Http.SendAsync(request, token);
                if (!response.IsSuccessStatusCode)
                    throw new IOException("Comic Vine HTTP status " + (int)response.StatusCode);
                await using var stream = await response.Content.ReadAsStreamAsync(token);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token);
                var root = json.RootElement;
                if (root.GetProperty("status_code").GetInt32() != 1) throw new IOException("Comic Vine rejected the request; check key or rate limit.");
                var entries = root.GetProperty("results");
                int count = entries.GetArrayLength();
                foreach (var issue in entries.EnumerateArray())
                    issues.Add(new OnlineIssue(Text(issue,"issue_number"), Text(issue,"name"), Text(issue,"cover_date"),
                        WebUtility.HtmlDecode(Regex.Replace(Text(issue,"description"), "<[^>]*>", " ")).Trim(), Text(issue,"site_detail_url")));
                progress?.Report(issues.Count);
                offset += count;
                if (count == 0 || offset >= root.GetProperty("number_of_total_results").GetInt32()) return issues;
            }
            catch (HttpRequestException) { throw new IOException("Comic Vine network request failed."); }
            catch (JsonException) { throw new IOException("Comic Vine returned invalid JSON."); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException("Comic Vine request timed out."); }
        }
        throw new IOException("Volume exceeds the preview pagination limit.");
    }

    public static Dictionary<string,string?> Patch(OnlineIssue issue)
    {
        var patch = new Dictionary<string,string?>();
        if (!string.IsNullOrWhiteSpace(issue.Title)) patch["Title"] = issue.Title;
        if (!string.IsNullOrWhiteSpace(issue.Summary)) patch["Summary"] = issue.Summary;
        if (!string.IsNullOrWhiteSpace(issue.Web)) patch["Web"] = issue.Web;
        if (DateOnly.TryParseExact(issue.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            patch["Year"] = date.Year.ToString(CultureInfo.InvariantCulture);
            patch["Month"] = date.Month.ToString(CultureInfo.InvariantCulture);
            patch["Day"] = date.Day.ToString(CultureInfo.InvariantCulture);
        }
        return patch;
    }

    private static string Text(JsonElement value, string key) =>
        value.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() ?? "" : "";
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
