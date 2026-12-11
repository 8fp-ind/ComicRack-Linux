using System.Globalization;

namespace ComicRack.Linux.Core;

// A per-resolution snapshot shared by base lists, nested rules and field references.
// Use the original series/volume grouping, not publisher or the current filtered view.
internal sealed class SeriesRuleStatistics
{
    internal static readonly string[] NumericFields=["StatsCount","StatsReadCount","StatsReadPercentage","StatsPageCount","StatsRatingCount","StatsCommunityRatingCount","StatsAverageRating","StatsAverageCommunityRating","StatsFirstYear","StatsLastYear","StatsRunningTimeYears","StatsMinCount","StatsMaxCount"];
    internal static readonly string[] Fields=[..NumericFields,"StatsAllComplete"];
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
            long pages=0;
            decimal ratingSum=0,communitySum=0;
            string? complete=null;
            foreach(var book in group)
            {
                count++;if(book.Read)read++;
                pages+=Math.Max(0,Integer(book.Field("PageCount"),0));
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
            values["StatsAllComplete"]=complete??"Unknown";
            groups.Add(group.Key,values);
        }
    }
    internal string Get(LibraryBook book,string field)=>groups.TryGetValue(Key(book),out var values)&&values.TryGetValue(field,out var value)?value:throw new InvalidOperationException("Series statistic unavailable: "+field);
}
