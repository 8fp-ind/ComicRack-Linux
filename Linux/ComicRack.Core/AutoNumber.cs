using System.Globalization;

namespace ComicRack.Linux.Core;

public static class AutoNumber
{
    public static IReadOnlyList<DataPlan> Preview(IEnumerable<LibraryBook> orderedBooks,int start,bool alternate,int? total)
    {
        var books=orderedBooks.DistinctBy(b=>b.Id).ToArray();
        if(books.Length==0)throw new ArgumentException("Select at least one comic.");
        if(start<0||(long)start+books.Length-1>int.MaxValue)throw new ArgumentException("Invalid starting issue number.");
        if(total.HasValue&&(total<0||total<(long)start+books.Length-1))throw new ArgumentException("Total must cover the final issue number.");
        string numberField=alternate?"AlternateNumber":"Number",countField=alternate?"AlternateCount":"Count";
        var plans=new List<DataPlan>();
        for(int i=0;i<books.Length;i++){
            var book=books[i];
            var values=new Dictionary<string,string?>{{numberField,(start+i).ToString(CultureInfo.InvariantCulture)}};
            if(total.HasValue)values[countField]=total.Value.ToString(CultureInfo.InvariantCulture);
            var changes=MetadataFields.Validate(values).Where(p=>p.Value!=book.Field(p.Key))
                .Select(p=>new FieldChange(p.Key,book.Field(p.Key),p.Value,book.LocalOverrides.ContainsKey(p.Key),book.LocalOverrides.GetValueOrDefault(p.Key))).ToArray();
            if(changes.Length>0)plans.Add(new(book.Id,book.Path,changes));
        }
        return plans;
    }
}
