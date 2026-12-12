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
    public string? LegacyModifier {get;set;}
    public string? CustomValueName {get;set;}
    public bool MissingNumericAsMinusOne {get;set;}
    public bool MissingNumericAsZero {get;set;}
    public bool LegacyDateSemantics {get;set;}
    public bool UseFieldReferences {get;set;}
    public List<ComicRule>? Children { get; set; }
    public bool MatchAny { get; set; }
    public static readonly string[] Fields = MetadataFields.All.Concat(new[] {"Read","Path","File","Directory","IsLinked","IsMissing","HasCustomValues","BookmarkCount","FileSizeMB","ReadPercentage","CustomValue","Published","CurrentPage","LastPageRead","OpenedCount","Week","Language","FileFormat","AllProperties"}).Concat(SeriesRuleStatistics.Fields).ToArray();
    public static readonly string[] Operators = ["Equals","Contains","Starts with","Ends with","Contains any","Contains all","List contains","Regex","Numeric equals","Greater than","Less than","Between","Is empty","Date is","Date before","Date after","Date between","Date in last days","Date older than days","Legacy date since days"];
    private static readonly HashSet<string> NumericReferenceFields=new(StringComparer.Ordinal){"Year","Volume","Count","PageCount","AlternateCount","Day","Month","CommunityRating","Number","AlternateNumber","Rating","BookPrice","PreferredFrontCover"};
    internal static bool ContainsReferenceExpression(string value)=>Regex.IsMatch(value,@"\{[a-zA-Z]+\}",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private static string? ReferenceField(string value)
    {
        if(value.Length>2&&value[0]=='{'&&value[^1]=='}'&&value[1..^1].All(char.IsAsciiLetter))return value[1..^1];
        return null;
    }
    private bool ValidateReference(string value,bool numeric)
    {
        if(!UseFieldReferences||!ContainsReferenceExpression(value))return false;
        string? field=ReferenceField(value);
        if(field==null||(!MetadataFields.All.Contains(field)&&!SeriesRuleStatistics.Fields.Contains(field))||field==CustomMetadata.Field||DateField(field)||
           (numeric&&!NumericReferenceFields.Contains(field)&&!SeriesRuleStatistics.NumericFields.Contains(field)))
            throw new NotSupportedException("Unsupported field reference: "+value);
        return true;
    }
    private string Expected(string value,LibraryBook book,bool numeric,Lazy<SeriesRuleStatistics>? statistics)
    {
        if(!UseFieldReferences||ReferenceField(value) is not string field)return value;
        string actual=SeriesRuleStatistics.Fields.Contains(field)?(statistics??throw new InvalidOperationException("Series rule requires library context.")).Value.Get(book,field):book.Field(field)??"";
        if(numeric&&(MissingNumericAsMinusOne||MissingNumericAsZero)&&!Numeric(actual,out _))
            return field=="Rating"?"0":"-1";
        return actual;
    }
    private static string LanguageName(string value)
    {
        if(string.IsNullOrWhiteSpace(value))return "";
        try{return CultureInfo.GetCultureInfo(value).EnglishName;}catch(CultureNotFoundException){return value;}
    }
    private static bool Numeric(string value,out decimal n) =>
        decimal.TryParse(value,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n);
    private static bool RelativeDateOperator(string op)=>op is "Date in last days" or "Date older than days" or "Legacy date since days";
    private static bool IsDateOperator(string op)=>RelativeDateOperator(op)||op is "Date is" or "Date before" or "Date after" or "Date between";
    private bool RuleDays(string value,out int days)=>int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out days)&&days>=(Operator=="Legacy date since days"?0:1)&&days<=365000;
    private static bool DateField(string field)=>(field is "AddedTime" or "ReleasedTime" or "OpenedTime" or "Published")||SeriesRuleStatistics.DateFields.Contains(field);
    private static bool RuleDate(string value,out DateOnly date)=>DateOnly.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date);
    private static bool BookDate(string value,out DateOnly date)
    {
        // Keep the stored calendar date; do not shift it through the host timezone.
        date=default;
        if(value.Length<10||!RuleDate(value[..10],out var parsed))return false;
        if(value.Length!=10&&!DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out _))return false;
        date=parsed;return true;
    }
    private string PublishedDate(LibraryBook book)
    {
        if(!int.TryParse(book.Year,out int y)||y<1||y>9999)return "";
        bool hasMonth=int.TryParse(book.Field("Month"),out int m),hasDay=int.TryParse(book.Field("Day"),out int d);
        if(LegacyDateSemantics){m=Math.Clamp(m,1,12);d=Math.Clamp(d,1,DateTime.DaysInMonth(y,m));}
        else if(!hasMonth||!hasDay||m<1||m>12||d<1||d>DateTime.DaysInMonth(y,m))return "";
        return new DateOnly(y,m,d).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
    public void Validate(int depth = 0)
    {
        if(depth > 16) throw new ArgumentException("Rule nesting is too deep.");
        if(Children != null)
        {
            if(Children.Count == 0) throw new ArgumentException("Rule group is empty.");
            foreach(var rule in Children) rule.Validate(depth+1);
            return;
        }
        if(LegacyModifier!=null){LegacyDataOperations.ValidateCondition(Field,LegacyModifier,Value);if(CustomValueName!=null&&Field!=CustomMetadata.Field)throw new ArgumentException("Invalid legacy custom condition.");return;}
        if(!Fields.Contains(Field) || !Operators.Contains(Operator)) throw new ArgumentException("Unknown rule field or operator.");
        if(Field=="CustomValue"&&string.IsNullOrWhiteSpace(CustomValueName))throw new ArgumentException("Custom rule requires a named custom field.");
        bool numeric=Operator is "Numeric equals" or "Greater than" or "Less than" or "Between";
        if(SeriesRuleStatistics.NumericFields.Contains(Field)&&!numeric)throw new ArgumentException("Series statistics require a numeric operator.");
        if(SeriesRuleStatistics.YesNoFields.Contains(Field)&&Operator!="Equals")throw new ArgumentException("Series status requires Equals.");
        if(UseFieldReferences)
        {
            if(Operator is not ("Equals" or "Contains" or "Starts with" or "Ends with" or "Numeric equals" or "Greater than" or "Less than" or "Between"))
                throw new NotSupportedException("Field references are supported only in simple text and numeric comparisons.");
            _=ValidateReference(Value,numeric);
            if(Operator=="Between")_=ValidateReference(Value2,true);
        }
        if(IsDateOperator(Operator))
        {
            if(!DateField(Field))throw new ArgumentException("Date rules require a supported comic or series date field.");
            if(RelativeDateOperator(Operator)){
                if(!RuleDays(Value,out _))throw new ArgumentException("Enter a whole number of days from 1 to 365000.");
            }else{
                if(!RuleDate(Value,out var start))throw new ArgumentException("Enter a YYYY-MM-DD date.");
                if(Operator=="Date between"&&(!RuleDate(Value2,out var end)||end<start))throw new ArgumentException("Enter an inclusive YYYY-MM-DD date range.");
            }
        }
        if(Operator=="Regex") _=new Regex(Value,IgnoreCase?RegexOptions.IgnoreCase:RegexOptions.None,TimeSpan.FromMilliseconds(100));
        if(Operator is "Numeric equals" or "Greater than" or "Less than" or "Between")
        {
            bool firstRef=ValidateReference(Value,true);
            decimal min=0,max=0;
            if(!firstRef&&!Numeric(Value,out min)) throw new ArgumentException("Numeric rule requires a number or supported field reference.");
            if(Operator=="Between"){
                bool secondRef=ValidateReference(Value2,true);
                if((!secondRef&&!Numeric(Value2,out max))||(!firstRef&&!secondRef&&max<min))throw new ArgumentException("Enter a valid numeric range.");
            }
        }
    }
    public bool Matches(LibraryBook b)=>Matches(b,DateOnly.FromDateTime(DateTime.Today));
    public bool Matches(LibraryBook b,DateOnly today)=>Matches(b,today,null);
    internal bool Matches(LibraryBook b,DateOnly today,Lazy<SeriesRuleStatistics>? statistics)
    {
        if(Children != null)
        {
            bool grouped = MatchAny ? Children.Any(r=>r.Matches(b,today,statistics)) : Children.All(r=>r.Matches(b,today,statistics));
            return Negate ? !grouped : grouped;
        }
        if(LegacyModifier!=null){bool legacy=LegacyDataOperations.Match(Field,LegacyModifier,Value,b,CustomValueName);return Negate?!legacy:legacy;}
        string path=b.Path.StartsWith("unlinked:",StringComparison.Ordinal)?"":b.Path;
        string actual = Field switch {
            "Read" => b.Read ? "Yes" : "No", "Path" => path,
            "File"=>System.IO.Path.GetFileName(path.Replace('\\','/')),
            "Directory"=>System.IO.Path.GetDirectoryName(path.Replace('\\','/'))??"",
            "IsLinked"=>path.Length>0?"Yes":"No",
            "IsMissing"=>path.Length>0&&!File.Exists(path)?"Yes":"No",
            "HasCustomValues"=>CustomMetadata.Parse(b.Field(CustomMetadata.Field)).Count>0?"Yes":"No",
            "CustomValue"=>CustomMetadata.Get(b.Field(CustomMetadata.Field),CustomValueName!)??"",
            "Published"=>PublishedDate(b),
            "Week"=>RuleDate(PublishedDate(b),out var published)?CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(published.ToDateTime(TimeOnly.MinValue),CalendarWeekRule.FirstDay,DayOfWeek.Monday).ToString(CultureInfo.InvariantCulture):"-1",
            "CurrentPage"=>b.LastPage.ToString(CultureInfo.InvariantCulture),
            "LastPageRead"=>(b.FurthestPageRead??b.LastPage).ToString(CultureInfo.InvariantCulture),
            "BookmarkCount"=>b.Bookmarks.Count.ToString(CultureInfo.InvariantCulture),
            "FileSizeMB"=>((b.ScannedLength??b.ImportedFileSize??-1)/1048576m).ToString(CultureInfo.InvariantCulture),
            "ReadPercentage"=>b.ReadingPercentage.ToString(CultureInfo.InvariantCulture),
            "OpenedCount"=>(b.OpenedCount??(b.HasRecordedOpen?1:0)).ToString(CultureInfo.InvariantCulture),
            "Language"=>LanguageName(b.Field("LanguageISO")??""),
            "FileFormat"=>b.Format,
            "AllProperties"=>string.Join("\n",MetadataFields.All.Select(f=>b.Field(f)??"")),
            "Checked"=>b.Field("Checked")=="Yes"?"Yes":"No",
            "BlackAndWhite" or "Manga" or "SeriesComplete"=>b.Field(Field)??"Unknown",
            _ when SeriesRuleStatistics.Fields.Contains(Field)=>(statistics??throw new InvalidOperationException("Series rule requires library context.")).Value.Get(b,Field),
            _ => Fields.Contains(Field) ? b.Field(Field) ?? "" : throw new NotSupportedException("Unknown rule field: " + Field)
        };
        if(IsDateOperator(Operator))
        {
            bool matched=false;
            if(LegacyDateSemantics&&!BookDate(actual,out _))actual="0001-01-01";
            if(BookDate(actual,out var date)&&RelativeDateOperator(Operator)&&RuleDays(Value,out int days)){
                int age=today.DayNumber-date.DayNumber;
                // Last N days includes today and the preceding N-1 dates, not future dates.
                matched=Operator switch {"Date in last days"=>age>=0&&age<days,"Legacy date since days"=>age<=days,_=>age>=days};
            }
            else if(BookDate(actual,out date)&&RuleDate(Value,out var start))matched=Operator switch {
                "Date is"=>date==start,"Date before"=>date<start,"Date after"=>date>start,
                "Date between"=>RuleDate(Value2,out var end)&&date>=start&&date<=end,_=>false};
            return Negate?!matched:matched;
        }
        if(MissingNumericAsZero&&!Numeric(actual,out _))actual="0";
        else if(MissingNumericAsMinusOne&&!Numeric(actual,out _))actual="-1";
        bool numeric=Operator is "Numeric equals" or "Greater than" or "Less than" or "Between";
        string expected=Expected(Value,b,numeric,statistics),expected2=Expected(Value2,b,numeric,statistics);
        if(Field=="Language"&&expected.Length==2)expected=LanguageName(expected);
        var comparison = IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string[] tokens = Value.Split(new[]{',',';'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        bool match = Operator switch {
            "Equals" => actual.Equals(expected, comparison),
            "Contains" => actual.Contains(expected, comparison),
            "Starts with" => actual.StartsWith(expected, comparison),
            "Ends with" => actual.EndsWith(expected, comparison),
            "Contains any" => tokens.Any(x=>actual.Contains(x,comparison)),
            "Contains all" => tokens.All(x=>actual.Contains(x,comparison)),
            "List contains" => actual.Split(new[]{',',';'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Any(x=>x.Equals(Value.Trim(),comparison)),
            "Regex" => Regex.IsMatch(actual,Value,IgnoreCase?RegexOptions.IgnoreCase:RegexOptions.None,TimeSpan.FromMilliseconds(100)),
            "Numeric equals" => Numeric(actual,out var equal) && Numeric(expected,out var target) && equal==target,
            "Greater than" => Numeric(actual,out var a) && Numeric(expected,out var x) && a>x,
            "Less than" => Numeric(actual,out var b1) && Numeric(expected,out var y) && b1<y,
            "Between" => Numeric(actual,out var c) && Numeric(expected,out var lo) && Numeric(expected2,out var hi) && c>=lo && c<=hi,
            "Is empty" => string.IsNullOrWhiteSpace(actual),
            _ => throw new NotSupportedException("Unknown rule operator: " + Operator)
        };
        return Negate ? !match : match;
    }
}
public sealed record ScriptListSource(ScriptCommand Command,string ParameterA,string ParameterB);

public sealed class SavedComicList
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public bool Smart { get; set; }
    public bool MatchAny { get; set; }
    public int MaxResults { get; set; }
    public bool LimitByPosition {get;set;}
    public string LimitUnit {get;set;}="Count";
    public bool LimitRandom {get;set;}
    public int LimitSeed {get;set;}
    public Guid BaseListId {get;set;}
    public bool NotInBaseList {get;set;}
    public List<Guid> FilteredIds {get;set;}=new();
    public bool ShowFiltered {get;set;}
    public string? FolderMode {get;set;}
    public List<Guid> ChildListIds {get;set;}=new();
    public bool IsLibraryAlias {get;set;}
    public ScriptListSource? ScriptSource {get;set;}
    public bool IsStatic=>!Smart&&FolderMode==null&&!IsLibraryAlias&&UnsupportedReason==null&&ScriptSource==null;
    public List<ComicRule> Rules { get; set; } = new();
    public List<Guid> BookIds { get; set; } = new();
    public string? UnsupportedReason { get; set; }
    public string? OriginalXml { get; set; }
    public override string ToString() => Name + (UnsupportedReason != null ? " [unsupported]" : FolderMode!=null?" [folder]":ScriptSource!=null?" [script snapshot]":Smart ? " [smart]" : "");
    public IEnumerable<LibraryBook> Resolve(IEnumerable<LibraryBook> books,IEnumerable<SavedComicList>? lists=null)
    {
        var today=DateOnly.FromDateTime(DateTime.Today);
        var all=books.ToArray();
        var statistics=new Lazy<SeriesRuleStatistics>(()=>new SeriesRuleStatistics(all));
        var index=(lists??[]).ToDictionary(l=>l.Id);
        var visiting=new HashSet<Guid>();
        var memo=new Dictionary<Guid,LibraryBook[]>();
        LibraryBook[] ResolveOne(SavedComicList list)
        {
            if(memo.TryGetValue(list.Id,out var cached))return cached;
            if(!visiting.Add(list.Id)||visiting.Count>64)throw new InvalidOperationException("Circular or excessively deep smart-list dependency.");
            try{
                if(list.UnsupportedReason!=null)throw new InvalidOperationException(list.Name+": "+list.UnsupportedReason);
                LibraryBook[] Dependency(Guid id)=>index.TryGetValue(id,out var dependency)?ResolveOne(dependency):throw new InvalidOperationException("Missing base or folder list: "+id);
                IEnumerable<LibraryBook> result;
                if(list.IsLibraryAlias)result=all;
                else if(list.FolderMode!=null)
                {
                    if(list.FolderMode=="Empty"||list.ChildListIds.Count==0)result=[];
                    else if(list.FolderMode is "And" or "Or"){
                        var children=list.ChildListIds.Select(Dependency).ToArray();
                        var ids=children[0].Select(b=>b.Id).ToHashSet();
                        foreach(var child in children.Skip(1))
                            if(list.FolderMode=="And")ids.IntersectWith(child.Select(b=>b.Id));else ids.UnionWith(child.Select(b=>b.Id));
                        result=all.Where(b=>ids.Contains(b.Id));
                    }else throw new InvalidOperationException("Unsupported folder combine mode.");
                }
                else if(list.Smart)
                {
                    IEnumerable<LibraryBook> candidates=all;
                    if(list.BaseListId!=Guid.Empty){
                        var dependency=Dependency(list.BaseListId);
                        if(list.NotInBaseList){var ids=dependency.Select(b=>b.Id).ToHashSet();candidates=all.Where(b=>!ids.Contains(b.Id));}
                        else candidates=dependency;
                    }else if(list.NotInBaseList)candidates=[];
                    result=candidates.Where(b=>list.MatchAny?list.Rules.Any(r=>r.Matches(b,today,statistics)):list.Rules.All(r=>r.Matches(b,today,statistics)));
                    if(list.MaxResults>0&&list.LimitRandom){
                        var randomized=result.OrderBy(b=>b.Id).ToArray();
                        // Match the original ListExtensions.Randomize algorithm, including its final-index behavior.
                        var random=new Random(list.LimitSeed==0?1:list.LimitSeed);
                        for(int i=0;i<randomized.Length;i++){
                            int a=random.Next(randomized.Length-1),b=random.Next(randomized.Length-1);
                            (randomized[a],randomized[b])=(randomized[b],randomized[a]);
                        }
                        result=randomized;
                    }else if(!list.LimitByPosition)result=result.OrderBy(b=>b.Series,StringComparer.OrdinalIgnoreCase).ThenBy(b=>b.Volume,NaturalNameComparer.Instance).ThenBy(b=>b.Number,NaturalNameComparer.Instance);
                    if(list.MaxResults>0){
                        if(list.LimitUnit=="Count")result=result.Take(list.MaxResults);
                        else if(list.LimitUnit is "MB" or "GB"){
                            long remaining=(long)list.MaxResults*(list.LimitUnit=="MB"?1024L*1024:1024L*1024*1024);
                            // The original uses a strict less-than cutoff, stopping at the first oversized book.
                            result=result.TakeWhile(book=>{
                                long size=book.ScannedLength??book.ImportedFileSize??(File.Exists(book.Path)?new FileInfo(book.Path).Length:throw new InvalidOperationException("Unknown size for "+book.Path));
                                if(size<0)throw new InvalidOperationException("Invalid book size.");
                                if(size>=remaining)return false;
                                remaining-=size;return true;
                            });
                        }else throw new InvalidOperationException("Unsupported smart-list limit unit.");
                    }
                    if(!list.ShowFiltered&&list.FilteredIds.Count>0){var excluded=list.FilteredIds.ToHashSet();result=result.Where(b=>!excluded.Contains(b.Id));}
                }
                else{
                    var byId=all.GroupBy(b=>b.Id).ToDictionary(g=>g.Key,g=>g.First());
                    result=list.BookIds.Where(byId.ContainsKey).Select(id=>byId[id]);
                }
                return memo[list.Id]=result.ToArray();
            }finally{visiting.Remove(list.Id);}
        }
        // An unsupported selected list still has an empty view, as in prior versions.
        return UnsupportedReason!=null?[]:ResolveOne(this);
    }
}
