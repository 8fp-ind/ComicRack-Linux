using System.Globalization;
using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public static class LegacyDataOperations
{
    internal static readonly HashSet<string> Numeric=new(StringComparer.Ordinal){"AlternateCount","CommunityRating","Count","Day","Month","PageCount","Volume","Year","PreferredFrontCover","Rating","BookPrice"};
    internal static readonly HashSet<string> Multi=new(StringComparer.Ordinal){"Characters","Colorist","CoverArtist","Editor","Genre","Inker","Letterer","Locations","Penciller","Tags","Teams","Translator","Writer"};
    private static readonly Regex Reference=new(@"\{([A-Za-z_][^},]{2,}?)\}",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private const StringComparison Compare=StringComparison.OrdinalIgnoreCase;
    public static readonly string[] ConditionModifiers=["Is","IsAnyOf","Not","NotIsAnyOf","Contains","NotContains","ContainsAnyOf","NotContainsAnyOf","ContainsAllOf","NotContainsAllOf","StartsWith","NotStartsWith","StartsWithAnyOf","NotStartsWithAnyOf","Greater","GreaterEq","Less","LessEq","Range","NotRange","RegEx","NotRegEx"];
    public static readonly string[] ActionModifiers=["SetValue","Calc","Add","Remove","Replace","RemoveLeading","RegexReplace","RegExVarReplace","RegExVarAppend"];
    public static readonly string[] ReadOnlyFields=["FileDirectory","FileName","FilePath","FileFormat","FileIsMissing","HasBeenRead","HasBeenOpened","ReadPercentage","FileSize","Published","CurrentPage","LastPageRead","BookmarkCount","IsLinked","FileNameWithExtension","OpenedCount"];
    private static bool DateField(string field)=>field is "AddedTime" or "ReleasedTime" or "OpenedTime" or "Published";
    private static bool HasRecordedOpen(LibraryBook book)=>DateTimeOffset.TryParse(book.Field("OpenedTime"),CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out var date)&&date.Date.Year>1;
    internal static bool IsConditionField(string field)=>MetadataFields.All.Contains(field)||ReadOnlyFields.Contains(field);
    internal static string? ReadField(LibraryBook book,string field){
        string path=book.Path.StartsWith("unlinked:",StringComparison.Ordinal)?"":book.Path;
        return field switch{
            "FileDirectory"=>Path.GetDirectoryName(path)??"",
            "FileName"=>Path.GetFileName(path),
            "FileNameWithExtension"=>Path.GetFileName(path),
            "IsLinked"=>path.Length>0?"True":"False",
            "CurrentPage"=>book.LastPage.ToString(CultureInfo.InvariantCulture),
            "LastPageRead"=>(book.FurthestPageRead??book.LastPage).ToString(CultureInfo.InvariantCulture),
            "BookmarkCount"=>book.Bookmarks.Count.ToString(CultureInfo.InvariantCulture),
            "FilePath"=>path,
            "FileFormat"=>Path.GetExtension(path).TrimStart('.').ToUpperInvariant(),
            "FileIsMissing"=>path.Length>0&&!File.Exists(path)?"True":"False",
            "HasBeenRead"=>book.Read?"True":"False",
            "HasBeenOpened"=>book.HasRecordedOpen?"True":"False",
            "OpenedCount"=>(book.OpenedCount??(book.HasRecordedOpen?1:0)).ToString(CultureInfo.InvariantCulture),
            "ReadPercentage"=>book.ReadingPercentage.ToString(CultureInfo.InvariantCulture),
            "FileSize"=>(book.ScannedLength??book.ImportedFileSize??-1).ToString(CultureInfo.InvariantCulture),
            "Published"=>int.TryParse(book.Year,out int year)&&int.TryParse(book.Field("Month"),out int month)&&int.TryParse(book.Field("Day"),out int day)&&year>=1&&year<=9999&&month>=1&&month<=12&&day>=1&&day<=DateTime.DaysInMonth(year,month)?new DateTime(year,month,day).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):null,
            _=>book.Field(field)
        };
    }
    internal static string? CustomName(string field)=>field.StartsWith("Custom(",StringComparison.Ordinal)&&field.EndsWith(")",StringComparison.Ordinal)&&field.Length>8?field[7..^1]:null;
    internal static void ValidateTemplate(string value)
    {
        foreach(Match match in Reference.Matches(value)){
            string name=match.Groups[1].Value;
            if(name is not ("newline" or "tab")&&!IsConditionField(name)&&CustomName(name)==null)
                throw new NotSupportedException("Unknown legacy field reference: "+name);
        }
    }
    internal static string Expand(string value,Func<string,string?> get)
    {
        ValidateTemplate(value);
        string expanded=Reference.Replace(value,m=>m.Groups[1].Value switch{"newline"=>Environment.NewLine,"tab"=>"    ",var field=>CustomName(field) is string name?CustomMetadata.Get(get(CustomMetadata.Field),name)??"":get(field)??""});
        if(expanded.Length>1024*1024)throw new ArgumentException("Expanded metadata exceeds limit.");
        return expanded;
    }
    private static string[] Items(string value)=>value.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
    private static string[] Params(string value)=>value.Split("||",StringSplitOptions.None);
    private static bool PseudoNumeric(string field)=>field is "Number" or "AlternateNumber";
    private static readonly Regex IssueParts=new(@"^([^0-9]*)([0-9]+)(.*)$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    private static int CompareIssue(string left,string right){
        var a=IssueParts.Match(left);var b=IssueParts.Match(right);
        if(!a.Success||!b.Success)return LocalLibrary.IssueNumberComparer.Compare(left,right);
        int prefix=string.CompareOrdinal(a.Groups[1].Value,b.Groups[1].Value);
        if(prefix!=0)return prefix;
        int number=System.Numerics.BigInteger.Parse(a.Groups[2].Value,CultureInfo.InvariantCulture).CompareTo(System.Numerics.BigInteger.Parse(b.Groups[2].Value,CultureInfo.InvariantCulture));
        return number!=0?number:string.CompareOrdinal(a.Groups[3].Value,b.Groups[3].Value);
    }
    private static decimal Number(string value)=>decimal.TryParse(value,NumberStyles.Number,CultureInfo.InvariantCulture,out var n)?n:throw new ArgumentException("Invalid legacy numeric value: "+value);
    internal static void ValidateCondition(string field,string modifier,string value)
    {
        if(!IsConditionField(field))throw new NotSupportedException("Unknown legacy field: "+field);
        ValidateTemplate(value);
        bool numeric=Numeric.Contains(field)||field is "ReadPercentage" or "FileSize" or "CurrentPage" or "LastPageRead" or "BookmarkCount" or "OpenedCount",multi=Multi.Contains(field);
        string op=modifier switch{"Not"=>"Is","NotIsAnyOf"=>"IsAnyOf","NotContains"=>"Contains","NotContainsAnyOf"=>"ContainsAnyOf","NotContainsAllOf"=>"ContainsAllOf","NotStartsWith"=>"StartsWith","NotStartsWithAnyOf"=>"StartsWithAnyOf","NotRange"=>"Range","NotRegEx"=>"RegEx",_=>modifier};
        bool valid=op switch{
            "Is" or "IsAnyOf"=>true,
            "Contains" or "ContainsAnyOf" or "ContainsAllOf" or "StartsWithAnyOf"=>!numeric,
            "StartsWith"=>!numeric&&!multi,
            "Greater" or "GreaterEq" or "Less" or "LessEq" or "Range"=>numeric||PseudoNumeric(field)||DateField(field),
            "RegEx"=>!multi,
            _=>false
        };
        if(!valid)throw new NotSupportedException("Unsupported legacy condition: "+field+"."+modifier);
        if(op=="Range"&&Params(value).Length!=2)throw new ArgumentException("Invalid legacy range.");
    }
    internal static bool Match(string field,string modifier,string value,LibraryBook book,string? customName=null)
    {
        ValidateCondition(field,modifier,value);
        string actual=(customName==null?ReadField(book,field):CustomMetadata.Get(book.Field(CustomMetadata.Field),customName))??"",expected=Expand(value,f=>ReadField(book,f));
        bool numeric=Numeric.Contains(field)||field is "ReadPercentage" or "FileSize" or "CurrentPage" or "LastPageRead" or "BookmarkCount" or "OpenedCount",multi=Multi.Contains(field);
        string[] items=multi?Items(actual):new[]{actual},parameters=Params(expected);
        DateTime Date(string input)=>DateTime.TryParse(input,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var dt)?dt:throw new ArgumentException("Invalid date: "+input);
        bool Equal(string left,string right)=>DateField(field)?Date(left)==Date(right):numeric?Number(left)==Number(right):field is "FileIsMissing" or "HasBeenRead" or "HasBeenOpened" or "IsLinked"?NormalizeBool(left)==NormalizeBool(right):left.Equals(right,Compare);
        static string NormalizeBool(string value)=>value.Trim().ToUpperInvariant() switch{"TRUE" or "YES" or "1"=>"true","FALSE" or "NO" or "0"=>"false",_=>value.Trim().ToUpperInvariant()};
        bool Is()
        {
            if(!multi)return Equal(actual,expected);
            var wanted=Items(expected);
            if(wanted.Length!=items.Length)return false;
            var counts=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            foreach(var item in items)counts[item]=counts.GetValueOrDefault(item)+1;
            foreach(var item in wanted){
                if(!counts.TryGetValue(item,out int count)||count==0)return false;
                counts[item]=count-1;
            }
            return true;
        }
        bool AnyEqual()=>parameters.Any(x=>items.Any(y=>Equal(y,x)));
        bool Contains(string x)=>items.Any(y=>y.Contains(x,Compare));
        bool Starts(string x)=>items.Any(y=>y.StartsWith(x,Compare));
        int Order(string expectedValue)=>DateField(field)?Date(actual).CompareTo(Date(expectedValue)):PseudoNumeric(field)?CompareIssue(actual,expectedValue):Number(actual).CompareTo(Number(expectedValue));
        bool Range()=>DateField(field)?Date(actual)>=Date(parameters[0])&&(parameters[1].Trim().Length<=10?Date(actual).Date<=Date(parameters[1]).Date:Date(actual)<=Date(parameters[1])):PseudoNumeric(field)?Number(actual)>=Number(parameters[0])&&Number(actual)<=Number(parameters[1]):Order(parameters[0])>=0&&Order(parameters[1])<=0;
        bool RegexMatch()=>Regex.IsMatch(actual,expected,RegexOptions.IgnoreCase|RegexOptions.Singleline|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        return modifier switch{
            "Is"=>Is(),"Not"=>!Is(),"IsAnyOf"=>AnyEqual(),"NotIsAnyOf"=>!AnyEqual(),
            "Contains"=>Contains(expected),"NotContains"=>!Contains(expected),
            "ContainsAnyOf"=>parameters.Any(Contains),"NotContainsAnyOf"=>!parameters.Any(Contains),
            // The legacy implementation requires every list entry to contain every requested value.
            "ContainsAllOf"=>parameters.All(x=>items.All(y=>y.Contains(x,Compare))),
            "NotContainsAllOf"=>!parameters.All(x=>items.All(y=>y.Contains(x,Compare))),
            "StartsWith"=>Starts(expected),"NotStartsWith"=>!Starts(expected),
            "StartsWithAnyOf"=>parameters.Any(Starts),"NotStartsWithAnyOf"=>!parameters.Any(Starts),
            "Greater"=>Order(expected)>0,"GreaterEq"=>Order(expected)>0||Equal(actual,expected),
            "Less"=>Order(expected)<0,"LessEq"=>Order(expected)<0||Equal(actual,expected),
            "Range"=>Range(),"NotRange"=>!Range(),"RegEx"=>RegexMatch(),"NotRegEx"=>!RegexMatch(),
            _=>throw new NotSupportedException(modifier)
        };
    }
    internal static void ValidateAction(string field,string modifier,string value)
    {
        if(!MetadataFields.All.Contains(field))throw new NotSupportedException("Unknown legacy field: "+field);
        ValidateTemplate(value);
        bool numeric=Numeric.Contains(field),multi=Multi.Contains(field);
        if(modifier switch{"SetValue"=>false,"Add" or "Remove"=>numeric,"RemoveLeading"=>numeric||multi,"RegexReplace"=>multi||numeric,"Replace"=>numeric,"Calc"=>!numeric&&field is not ("Number" or "AlternateNumber"),"RegExVarReplace" or "RegExVarAppend"=>multi||numeric,_=>true})
            throw new NotSupportedException("Unsupported legacy action: "+field+"."+modifier);
        if(modifier is "RegexReplace" or "Replace"&&Params(value).Length!=2)throw new ArgumentException("Legacy replacement requires two parameters.");
        if(modifier=="Calc"){
            string syntax=Reference.Replace(value,"1");
            syntax=Regex.Replace(syntax,@"\b(?:abs|int|trunc|float|floor|ceil|min|max|round)(?=\s*\()","",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
            if(!Regex.IsMatch(syntax,@"^[0-9.(),+*/%\s-]+$",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)))
                throw new NotSupportedException("Calc supports arithmetic and approved numeric functions only, not executable Python.");
        }
    }
    internal static Dictionary<string,string?> Capture(string field,string modifier,string value,Func<string,string?> get,string? customName,LegacyDataPreferences? preferences=null)
    {
        ValidateAction(field,modifier,value);
        var regex=new Regex(Expand(value,get),RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        var names=regex.GetGroupNames().Where(n=>!int.TryParse(n,out _)).ToArray();
        if(names.Length==0||names.Any(n=>!MetadataFields.All.Contains(n)||n==CustomMetadata.Field))throw new NotSupportedException("Named captures must target supported scalar metadata fields.");
        var match=regex.Match((customName==null?get(field):CustomMetadata.Get(get(CustomMetadata.Field),customName))??"");
        var result=new Dictionary<string,string?>();
        if(!match.Success)return result;
        foreach(var name in names){
            string captured=match.Groups[name].Value;
            if(modifier=="RegExVarAppend"){
                string before=get(name)??"";
                captured=Multi.Contains(name)?string.Join(", ",Items(before).Append(captured)):before+(name is "Summary" or "Notes" or "Review" or "BookNotes"?Environment.NewLine:" ")+captured;
            }
            result[name]=preferences?.SortLists==true&&Multi.Contains(name)?string.Join(", ",Items(captured).Order(StringComparer.Ordinal)):captured;
        }
        return MetadataFields.Validate(result);
    }
    internal static string? Apply(string field,string modifier,string value,string? previous,Func<string,string?> get,LegacyDataPreferences? preferences=null)
    {
        ValidateAction(field,modifier,value);
        string old=previous??"",expanded=Expand(value,get);var parts=Params(expanded);
        bool multi=Multi.Contains(field);
        string Join(IEnumerable<string> items)=>string.Join(", ",preferences?.SortLists==true?items.Order(StringComparer.Ordinal):items);
        // The original Replace implementation uses case-insensitive comparison when its CaseSensitive flag is true.
        var replaceComparison=preferences?.IgnoreCaseForReplace==true?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        return modifier switch{
            "Calc"=>LegacyArithmetic.Evaluate(expanded).ToString("G29",CultureInfo.InvariantCulture),
            "SetValue"=>multi?Join(Items(expanded)):expanded,
            "Add"=>multi?Join(Items(old).Concat(parts).Distinct(StringComparer.OrdinalIgnoreCase)):old+string.Concat(parts),
            "Remove" when multi=>Join(Items(old).Where(x=>!parts.Any(p=>x.Equals(p,Compare)))),
            // Original string Remove starts again from the initial string for each token.
            "Remove"=>parts[^1].Length==0?old:old.Replace(parts[^1],"",Compare),
            "RemoveLeading"=>old.StartsWith(expanded,Compare)?old[expanded.Length..]:old,
            "Replace" when multi=>Join(Items(old).Select(x=>x.Equals(parts[0],replaceComparison)?parts[1]:x)),
            "Replace"=>parts[0].Length==0?throw new ArgumentException("Empty replacement search."):old.Replace(parts[0],parts[1],replaceComparison),
            "RegexReplace"=>Regex.Replace(old,parts[0],parts[1],RegexOptions.IgnoreCase|RegexOptions.Singleline|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)),
            _=>throw new NotSupportedException(modifier)
        };
    }
}
