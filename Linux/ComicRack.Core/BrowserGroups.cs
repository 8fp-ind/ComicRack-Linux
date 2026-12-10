namespace ComicRack.Linux.Core;

public sealed record BrowserGroup(string Label,IReadOnlyList<LibraryBook> Books)
{
    public LibraryBook Cover => Books[0];
}

public static class BrowserGroups
{
    public static IReadOnlyList<BrowserGroup> Create(IEnumerable<LibraryBook> books,bool stack)
    {
        if(!stack)return books.Select(b=>new BrowserGroup(b.Series+" #"+b.Number,new[]{b})).ToArray();
        return books.GroupBy(b=>(b.Series.Trim().ToUpperInvariant(),b.Volume.Trim().ToUpperInvariant(),b.Publisher.Trim().ToUpperInvariant()))
            .Select(g=>{
                var members=g.OrderBy(b=>b.Number,NaturalNameComparer.Instance).ThenBy(b=>b.Year).ToArray();
                var first=members[0];
                return new BrowserGroup(first.Series+(string.IsNullOrWhiteSpace(first.Volume)?"":" · v"+first.Volume)+" ("+members.Length+")",members);
            }).ToArray();
    }
}
