using System.Globalization;

namespace ComicRack.Linux.Core;

public static class MetadataFields
{
    public static readonly string[] CollectionFields=["BookNotes","BookOwner","BookPrice","BookStore","BookAge","BookCondition","BookCollectionStatus","BookLocation","ISBN","Rating","SeriesComplete","AddedTime","ReleasedTime","OpenedTime","Checked"];
    public static readonly string[] All = [
        "Series", "Number", "Title", "Volume", "Count", "Year", "Month", "Day", "Publisher", "Imprint",
        "Format", "SeriesGroup", "StoryArc", "AlternateSeries", "AlternateNumber", "AlternateCount",
        "Writer", "Penciller", "Inker", "Colorist", "Letterer", "CoverArtist", "Editor", "Translator",
        "Genre", "Tags", "Characters", "Teams", "MainCharacterOrTeam", "Locations",
        "Summary", "Notes", "Review", "Web", "LanguageISO", "AgeRating", "BlackAndWhite", "Manga",
        "PageCount", "PreferredFrontCover", "CommunityRating", "ScanInformation", CustomMetadata.Field,
        ..CollectionFields
    ];
    public static bool IsArchiveField(string field)=>All.Contains(field)&&field!=CustomMetadata.Field&&!CollectionFields.Contains(field);
    public static bool IsLocalOnlyField(string field)=>CollectionFields.Contains(field)||field==CustomMetadata.Field;
    private static readonly HashSet<string> Integers = new(StringComparer.Ordinal) {
        "Volume", "Count", "AlternateCount", "Year", "Month", "Day", "PageCount", "PreferredFrontCover" };
    public static Dictionary<string,string?> Validate(IReadOnlyDictionary<string,string?> input)
    {
        var result = new Dictionary<string,string?>(StringComparer.Ordinal);
        foreach (var (key,value) in input)
        {
            if (!All.Contains(key)) throw new ArgumentException("Unknown metadata field: " + key);
            if(key==CustomMetadata.Field){result[key]=value==null?null:CustomMetadata.Encode(CustomMetadata.Parse(value));continue;}
            if (string.IsNullOrWhiteSpace(value) && (Integers.Contains(key) || key is "CommunityRating" or "Rating" or "BookPrice" or "BlackAndWhite" or "Manga" or "SeriesComplete" or "AddedTime" or "ReleasedTime" or "OpenedTime"))
            { result[key] = null; continue; }
            if (value != null && Integers.Contains(key))
            {
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                    throw new ArgumentException(key + " requires an integer.");
                int min = key is "PageCount" or "PreferredFrontCover" ? 0 : -1;
                int max = key switch { "Month" => 12, "Day" => 31, "Year" => 9999, _ => int.MaxValue };
                if (n < min || n > max || ((key is "Month" or "Day") && n == 0))
                    throw new ArgumentException(key + " is outside its allowed range.");
                result[key] = n.ToString(CultureInfo.InvariantCulture); continue;
            }
            if (value != null && key is ("CommunityRating" or "Rating"))
            {
                if (!decimal.TryParse(value,NumberStyles.Number,CultureInfo.InvariantCulture,out var rating) || rating < 0 || rating > 5)
                    throw new ArgumentException(key+" must be between 0 and 5.");
                result[key] = rating.ToString(CultureInfo.InvariantCulture); continue;
            }
            if(value!=null&&key=="BookPrice"){
                if(!decimal.TryParse(value,NumberStyles.Number,CultureInfo.InvariantCulture,out var price)||price<0)
                    throw new ArgumentException("BookPrice must be a nonnegative decimal.");
                result[key]=price.ToString(CultureInfo.InvariantCulture);continue;
            }
            if(value!=null&&key is ("AddedTime" or "ReleasedTime" or "OpenedTime")){
                if(System.Text.RegularExpressions.Regex.IsMatch(value.Trim(),@"(?:Z|[+-]\d{2}:?\d{2})$",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100))&&DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out var offsetDate)){
                    result[key]=offsetDate.ToString("O",CultureInfo.InvariantCulture);continue;
                }
                if(!DateTime.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var date))
                    throw new ArgumentException(key+" must be a valid date or ISO date/time.");
                result[key]=date.ToString("O",CultureInfo.InvariantCulture);continue;
            }
            if (value != null && key is ("BlackAndWhite" or "SeriesComplete") && value is not ("Yes" or "No" or "Unknown"))
                throw new ArgumentException("BlackAndWhite must be Yes, No or Unknown.");
            if (value != null && key == "Checked" && value is not ("Yes" or "No")) throw new ArgumentException("Checked must be Yes or No.");
            if (value != null && key == "Manga" && value is not ("Yes" or "No" or "Unknown" or "YesAndRightToLeft"))
                throw new ArgumentException("Manga must be Yes, No, Unknown or YesAndRightToLeft.");
            result[key] = value;
        }
        return result;
    }
}
