using System.Globalization;
using System.Text;
using cYo.Projects.ComicRack.Engine;

namespace ComicRack.Linux.Core;

/// <summary>Native alternatives to bundled Windows Forms scripts.</summary>
public static class BundledScriptActions
{
    public static IReadOnlyList<LibraryBook> NewFilelessSeries(IEnumerable<LibraryBook> current,string series,int volume,int first,int last)
    {
        series=series.Trim();
        if(series.Length==0||volume< -1||first<0||last<first||(long)last-first+1>101)
            throw new ArgumentException("Enter a series, valid volume and a range of at most 101 issues.");
        string v=volume<0?"":volume.ToString(CultureInfo.InvariantCulture);
        var existing=current.Where(b=>b.Series.Equals(series,StringComparison.OrdinalIgnoreCase)&&b.Volume==v).Select(b=>b.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result=new List<LibraryBook>();
        for(long n=first;n<=last;n++){
            string issue=n.ToString(CultureInfo.InvariantCulture);
            if(existing.Contains(issue))continue;
            var id=Guid.NewGuid();
            var book=new LibraryBook{Id=id,Path="unlinked:"+id,Series=series,Number=issue,Volume=v};
            book.ApplyFields(new Dictionary<string,string?>{{"Series",series},{"Number",issue},{"Volume",v}},true);
            result.Add(book);
        }
        return result;
    }
    public static IReadOnlyList<DataPlan> Proposed(IEnumerable<LibraryBook> books,bool overwrite)
    {
        var plans=new List<DataPlan>();
        foreach(var book in books.DistinctBy(b=>b.Id)){
            if(book.Path.StartsWith("unlinked:",StringComparison.Ordinal))continue;
            var parsed=ComicNameInfo.FromFilePath(book.Path);
            string? Num(int n)=>n>=0?n.ToString(CultureInfo.InvariantCulture):null;
            var fields=MetadataFields.Validate(new Dictionary<string,string?>{{"Series",parsed.Series},{"Number",parsed.Number},{"Title",parsed.Title},{"Volume",Num(parsed.Volume)},{"Year",Num(parsed.Year)},{"Count",Num(parsed.Count)},{"Format",parsed.Format}});
            var changes=fields.Where(p=>!string.IsNullOrWhiteSpace(p.Value)&&p.Value!=book.Field(p.Key)&&(overwrite||string.IsNullOrWhiteSpace(book.Field(p.Key))||book.Field(p.Key)=="-1"))
                .Select(p=>new FieldChange(p.Key,book.Field(p.Key),p.Value,book.LocalOverrides.ContainsKey(p.Key),book.LocalOverrides.GetValueOrDefault(p.Key))).ToArray();
            if(changes.Length>0)plans.Add(new(book.Id,book.Path,changes));
        }
        return plans;
    }
    public static void ExportCsv(string path,IEnumerable<LibraryBook> books,CancellationToken token=default)
    {
        // Quote every field and neutralize spreadsheet formula prefixes.
        static string Cell(string? value){
            string text=value??"";
            if(text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@'||text.StartsWith('\t')||text.StartsWith('\r'))text="'"+text;
            return "\""+text.Replace("\"","\"\"")+"\"";
        }
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(stream,new UTF8Encoding(true))){
                writer.WriteLine("Series,Title,Number,Volume,Year,Publisher,Path");
                foreach(var book in books){
                    token.ThrowIfCancellationRequested();
                    writer.WriteLine(string.Join(",",new[]{book.Series,book.Title,book.Number,book.Volume,book.Year,book.Publisher,book.Path}.Select(Cell)));
                }
            }
            token.ThrowIfCancellationRequested();File.Move(temp,path,false);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
