namespace ComicRack.Linux.Core;

public sealed class ComicRule
{
    public string Field { get; set; } = "Series";
    public string Operator { get; set; } = "Contains";
    public string Value { get; set; } = "";
    public bool Negate { get; set; }
    public bool IgnoreCase { get; set; } = true;
    public bool Matches(LibraryBook b)
    {
        string actual = Field switch {
            "Series" => b.Series, "Title" => b.Title, "Publisher" => b.Publisher,
            "Number" => b.Number, "Year" => b.Year, "Volume" => b.Volume, "Format" => b.Format,
            "Read" => b.Read ? "Yes" : "No", "Path" => b.Path,
            _ => throw new NotSupportedException("Unknown rule field: " + Field)
        };
        var comparison = IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        bool match = Operator switch {
            "Equals" => actual.Equals(Value, comparison),
            "Contains" => actual.Contains(Value, comparison),
            "Starts with" => actual.StartsWith(Value, comparison),
            "Ends with" => actual.EndsWith(Value, comparison),
            _ => throw new NotSupportedException("Unknown rule operator: " + Operator)
        };
        return Negate ? !match : match;
    }
}
public sealed class SavedComicList
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public bool Smart { get; set; }
    public bool MatchAny { get; set; }
    public List<ComicRule> Rules { get; set; } = new();
    public List<Guid> BookIds { get; set; } = new();
    public string? UnsupportedReason { get; set; }
    public string? OriginalXml { get; set; }
    public override string ToString() => Name + (UnsupportedReason != null ? " [unsupported]" : Smart ? " [smart]" : "");
    public IEnumerable<LibraryBook> Resolve(IEnumerable<LibraryBook> books)
    {
        if (UnsupportedReason != null) return [];
        if (Smart) return books.Where(b => MatchAny ? Rules.Any(r => r.Matches(b)) : Rules.All(r => r.Matches(b)));
        var index = books.GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First());
        return BookIds.Where(index.ContainsKey).Select(id => index[id]);
    }
}
