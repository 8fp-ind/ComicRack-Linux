using System.Globalization;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

// A per-resolution snapshot shared by base lists, nested rules and field references.
// Use the original series/volume grouping, not publisher or the current filtered view.
internal sealed class SeriesRuleStatistics
{
    internal static readonly string[] NumericFields=["StatsCount","StatsReadCount","StatsReadPercentage","StatsPageCount","StatsRatingCount","StatsCommunityRatingCount","StatsAverageRating","StatsAverageCommunityRating","StatsFirstYear","StatsLastYear","StatsRunningTimeYears","StatsMinCount","StatsMaxCount","StatsFirstNumber","StatsLastNumber","StatsGapCount","StatsMaxGapSize","StatsPageReadCount"];
    internal static readonly string[] DateFields=["StatsLastAddedTime","StatsLastOpenedTime","StatsLastPublishedTime","StatsLastReleasedTime"];
    internal static readonly string[] YesNoFields=["StatsAllComplete","StatsStartOfGap","StatsEndOfGap"];
    internal static readonly string[] Fields=[..NumericFields,..DateFields,..YesNoFields];
    private readonly Dictionary<(string Series,int Volume),(HashSet<decimal> Starts,HashSet<decimal> Ends)> gapEdges=new();
    private static readonly Regex NumberPrefix=new(@"^\s*([+-]?\d+(?:[.,]\d+)?)([¼½¾]?)",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private static readonly Regex IntegerRange=new(@"^\s*(\d+)\s*-\s*(\d+)\s*$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private static decimal IssueNumber(string? value)
    {
        var m=NumberPrefix.Match(value??"");
        if(!m.Success)return -1;
        if(!decimal.TryParse(m.Groups[1].Value.Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out decimal number)||Math.Abs(number)>1000000000)return -1;
        return number+(m.Groups[2].Value switch{"¼"=>0.25m,"½"=>0.5m,"¾"=>0.75m,_=>0m});
    }
    private static (decimal Start,decimal End) IssueInterval(string? value,decimal number)
    {
        var m=IntegerRange.Match(value??"");
        if(m.Success&&decimal.TryParse(m.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out decimal end)&&end>number&&end<=1000000000)
            return(number,end);
        return(number,number);
    }
    private static string Calendar(string? value)=>value!=null&&value.Length>=10&&DateOnly.TryParseExact(value[..10],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)?date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):"0001-01-01";
    private static string Published(LibraryBook book)
    {
        int year=Integer(book.Year);
        if(year<1||year>9999)return "0001-01-01";
        int month=Math.Clamp(Integer(book.Field("Month")),1,12);
        int day=Math.Clamp(Integer(book.Field("Day")),1,DateTime.DaysInMonth(year,month));
        return new DateOnly(year,month,day).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
    private readonly Dictionary<(string Series,int Volume),Dictionary<string,string>> groups=new();
    private static int Integer(string? value,int fallback=-1)=>int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)?n:fallback;
    private static decimal Rating(string? value)=>decimal.TryParse(value,NumberStyles.Number,CultureInfo.InvariantCulture,out decimal n)&&n>0&&n<=5?n:0;
    private static (string,int) Key(LibraryBook book)=>(book.Series??"",Integer(book.Volume));
    internal SeriesRuleStatistics(IEnumerable<LibraryBook> books)
    {
        foreach(var group in books.GroupBy(Key))
        {
            var values=new Dictionary<string,string>(StringComparer.Ordinal);
            int count=0,read=0,minYear=int.MaxValue,maxYear=int.MinValue,minCount=int.MaxValue,maxCount=int.MinValue,ratings=0,communityRatings=0;
            long pages=0,pagesRead=0;
            decimal firstNumber=decimal.MaxValue,lastNumber=decimal.MinValue;
            var intervals=new List<(decimal Start,decimal End)>();
            var dates=DateFields.ToDictionary(field=>field,_=>"0001-01-01",StringComparer.Ordinal);
            void Latest(string field,string value){if(string.CompareOrdinal(value,dates[field])>0)dates[field]=value;}
            decimal ratingSum=0,communitySum=0;
            string? complete=null;
            foreach(var book in group)
            {
                count++;if(book.Read)read++;
                pages+=Math.Max(0,Integer(book.Field("PageCount"),0));
                pagesRead+=Math.Max(0,book.FurthestPageRead??book.LastPage);
                decimal issue=IssueNumber(book.Number);
                firstNumber=Math.Min(firstNumber,issue);lastNumber=Math.Max(lastNumber,issue);
                if(issue>0)intervals.Add(IssueInterval(book.Number,issue));
                Latest("StatsLastAddedTime",Calendar(book.Field("AddedTime")));
                Latest("StatsLastOpenedTime",Calendar(book.Field("OpenedTime")));
                Latest("StatsLastReleasedTime",Calendar(book.Field("ReleasedTime")));
                Latest("StatsLastPublishedTime",Published(book));
                int year=Integer(book.Year),declared=Integer(book.Field("Count"));
                minYear=Math.Min(minYear,year);maxYear=Math.Max(maxYear,year);
                minCount=Math.Min(minCount,declared);maxCount=Math.Max(maxCount,declared);
                decimal rating=Rating(book.Field("Rating")),community=Rating(book.Field("CommunityRating"));
                if(rating>0){ratings++;ratingSum+=rating;}
                if(community>0){communityRatings++;communitySum+=community;}
                string current=book.Field("SeriesComplete") is "Yes" or "No" ? book.Field("SeriesComplete")! : "Unknown";
                complete=complete==null?current:complete==current?complete:"Unknown";
            }
            void Put(string field,decimal value)=>values[field]=value.ToString(CultureInfo.InvariantCulture);
            Put("StatsCount",count);Put("StatsReadCount",read);Put("StatsReadPercentage",100L*read/count);
            Put("StatsPageCount",pages);Put("StatsRatingCount",ratings);Put("StatsCommunityRatingCount",communityRatings);
            Put("StatsAverageRating",ratings>0?ratingSum/ratings:0);Put("StatsAverageCommunityRating",communityRatings>0?communitySum/communityRatings:0);
            Put("StatsFirstYear",minYear);Put("StatsLastYear",maxYear);Put("StatsRunningTimeYears",maxYear>=0?(long)maxYear-minYear:0);
            Put("StatsMinCount",minCount);Put("StatsMaxCount",maxCount);
            Put("StatsFirstNumber",firstNumber);Put("StatsLastNumber",lastNumber);Put("StatsPageReadCount",pagesRead);
            var starts=new HashSet<decimal>();var ends=new HashSet<decimal>();
            decimal? previous=null;decimal maximumGap=0;
            foreach(var interval in intervals.OrderBy(x=>x.Start).ThenBy(x=>x.End))
            {
                if(previous is decimal prior&&interval.Start-prior>1){
                    starts.Add(prior);ends.Add(interval.Start);maximumGap=Math.Max(maximumGap,interval.Start-prior);
                }
                previous=previous==null?interval.End:Math.Max(previous.Value,interval.End);
            }
            Put("StatsGapCount",starts.Count);Put("StatsMaxGapSize",decimal.Truncate(maximumGap));
            gapEdges.Add(group.Key,(starts,ends));
            foreach(var date in dates)values[date.Key]=date.Value;
            values["StatsAllComplete"]=complete??"Unknown";
            groups.Add(group.Key,values);
        }
    }
    internal string Get(LibraryBook book,string field)
    {
        if(field is "StatsStartOfGap" or "StatsEndOfGap"){
            var edges=gapEdges[Key(book)];
            return (field=="StatsStartOfGap"?edges.Starts:edges.Ends).Contains(IssueNumber(book.Number))?"Yes":"No";
        }
        return groups.TryGetValue(Key(book),out var values)&&values.TryGetValue(field,out var value)?value:throw new InvalidOperationException("Series statistic unavailable: "+field);
    }
}
