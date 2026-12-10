using System.Globalization;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed class ComicRule
{
    public string Field { get; set; } = "Series";
    public string Operator { get; set; } = "Contains";
    public string Value { get; set; } = "";
    public string Value2 { get; set; } = "";
    public bool Negate { get; set; }
    public bool IgnoreCase { get; set; } = true;
    public List<ComicRule>? Children { get; set; }
    public bool MatchAny { get; set; }
    public static readonly string[] Fields = MetadataFields.All.Concat(new[] {"Read","Path"}).ToArray();
    public static readonly string[] Operators = ["Equals","Contains","Starts with","Ends with","Contains any","Contains all","List contains","Regex","Numeric equals","Greater than","Less than","Between","Is empty"];
    private static bool Numeric(string value,out decimal n) =>
        decimal.TryParse(value,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n);
    public void Validate(int depth = 0)
    {
        if(depth > 16) throw new ArgumentException("Rule nesting is too deep.");
        if(Children != null)
        {
            if(Children.Count == 0) throw new ArgumentException("Rule group is empty.");
            foreach(var rule in Children) rule.Validate(depth+1);
            return;
        }
        if(!Fields.Contains(Field) || !Operators.Contains(Operator)) throw new ArgumentException("Unknown rule field or operator.");
        if(Operator=="Regex") _=new Regex(Value,IgnoreCase?RegexOptions.IgnoreCase:RegexOptions.None,TimeSpan.FromMilliseconds(100));
        if(Operator is "Numeric equals" or "Greater than" or "Less than" or "Between")
        {
            if(!Numeric(Value,out var min)) throw new ArgumentException("Numeric rule requires a number.");
            if(Operator=="Between" && (!Numeric(Value2,out var max)||max<min)) throw new ArgumentException("Enter a valid numeric range.");
        }
    }
    public bool Matches(LibraryBook b)
    {
        if(Children != null)
        {
            bool grouped = MatchAny ? Children.Any(r=>r.Matches(b)) : Children.All(r=>r.Matches(b));
            return Negate ? !grouped : grouped;
        }
        string actual = Field switch {
            "Read" => b.Read ? "Yes" : "No", "Path" => b.Path,
            _ => Fields.Contains(Field) ? b.Field(Field) ?? "" : throw new NotSupportedException("Unknown rule field: " + Field)
        };
        var comparison = IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string[] tokens = Value.Split(new[]{',',';'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        bool match = Operator switch {
            "Equals" => actual.Equals(Value, comparison),
            "Contains" => actual.Contains(Value, comparison),
            "Starts with" => actual.StartsWith(Value, comparison),
            "Ends with" => actual.EndsWith(Value, comparison),
            "Contains any" => tokens.Any(x=>actual.Contains(x,comparison)),
            "Contains all" => tokens.All(x=>actual.Contains(x,comparison)),
            "List contains" => actual.Split(new[]{',',';'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Any(x=>x.Equals(Value.Trim(),comparison)),
            "Regex" => Regex.IsMatch(actual,Value,IgnoreCase?RegexOptions.IgnoreCase:RegexOptions.None,TimeSpan.FromMilliseconds(100)),
            "Numeric equals" => Numeric(actual,out var equal) && Numeric(Value,out var target) && equal==target,
            "Greater than" => Numeric(actual,out var a) && Numeric(Value,out var x) && a>x,
            "Less than" => Numeric(actual,out var b1) && Numeric(Value,out var y) && b1<y,
            "Between" => Numeric(actual,out var c) && Numeric(Value,out var lo) && Numeric(Value2,out var hi) && c>=lo && c<=hi,
            "Is empty" => string.IsNullOrWhiteSpace(actual),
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
    public int MaxResults { get; set; }
    public List<ComicRule> Rules { get; set; } = new();
    public List<Guid> BookIds { get; set; } = new();
    public string? UnsupportedReason { get; set; }
    public string? OriginalXml { get; set; }
    public override string ToString() => Name + (UnsupportedReason != null ? " [unsupported]" : Smart ? " [smart]" : "");
    public IEnumerable<LibraryBook> Resolve(IEnumerable<LibraryBook> books)
    {
        if (UnsupportedReason != null) return [];
        if (Smart)
        {
            var matched=books.Where(b => MatchAny ? Rules.Any(r => r.Matches(b)) : Rules.All(r => r.Matches(b)))
                .OrderBy(b=>b.Series,StringComparer.OrdinalIgnoreCase).ThenBy(b=>b.Volume,NaturalNameComparer.Instance).ThenBy(b=>b.Number,NaturalNameComparer.Instance);
            return MaxResults>0?matched.Take(MaxResults):matched;
        }
        var index = books.GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First());
        return BookIds.Where(index.ContainsKey).Select(id => index[id]);
    }
}
