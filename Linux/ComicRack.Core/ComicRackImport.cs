using System.Xml;
using System.Xml.Linq;

namespace ComicRack.Linux.Core;

public sealed record LibraryImportResult(List<LibraryBook> Books, List<SavedComicList> Lists, List<string> Warnings);

public static class ComicRackImport
{
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    private static XDocument Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 512L * 1024 * 1024 });
        return XDocument.Load(reader);
    }
    private static string Value(XElement element, string name) =>
        (string?)element.Element(name) ?? (string?)element.Attribute(name) ?? "";
    private static int Number(XElement e, string field) => int.TryParse(Value(e, field), out int n) ? n : 0;
    private static Guid Id(XElement e) => Guid.TryParse(Value(e, "Id"), out var id) && id != Guid.Empty ? id : Guid.NewGuid();

    public static string MapPath(string original, string windowsRoot, string linuxRoot)
    {
        if (string.IsNullOrWhiteSpace(original)) return "";
        if (string.IsNullOrWhiteSpace(windowsRoot) || string.IsNullOrWhiteSpace(linuxRoot))
            return original;
        string input = original.Replace('\\', '/');
        string prefix = windowsRoot.Replace('\\', '/').TrimEnd('/') + "/";
        if (!input.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return original;
        string root = Path.GetFullPath(linuxRoot);
        string mapped = Path.GetFullPath(Path.Combine(root, input[prefix.Length..]));
        if (!mapped.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal))
            throw new InvalidDataException("Mapped path escapes the selected Linux root.");
        return mapped;
    }

    public static LibraryImportResult ImportDatabase(string path, string windowsRoot, string linuxRoot,
        CancellationToken token = default)
    {
        var root = Read(path).Root ?? throw new InvalidDataException("Empty database.");
        if (root.Name.LocalName != "ComicDatabase" && root.Name.LocalName != "ComicLibrary")
            throw new InvalidDataException("Expected a ComicRack ComicDatabase or ComicLibrary.");
        var entries = root.Element("Books") ?? throw new InvalidDataException("Database has no Books collection.");
        var result = new LibraryImportResult(new(),new(),new());
        var ids = new HashSet<Guid>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in entries.Elements("Book"))
        {
            token.ThrowIfCancellationRequested();
            var id = Id(e);
            if (!ids.Add(id)) { result.Warnings.Add("Duplicate book ID skipped: " + id); continue; }
            string original = Value(e,"File"), mapped = MapPath(original, windowsRoot, linuxRoot);
            if (mapped.Length == 0) mapped = "unlinked:" + id;
            if (!paths.Add(mapped)) { result.Warnings.Add("Duplicate mapped path skipped: " + mapped); continue; }
            int pages = Number(e,"PageCount"), last = Number(e,"LastPageRead");
            result.Books.Add(new LibraryBook { Id = id, Path = mapped, Series = Value(e,"Series"), Number = Value(e,"Number"),
                Title = Value(e,"Title"), Publisher = Value(e,"Publisher"), Year = Value(e,"Year"), Volume = Value(e,"Volume"),
                Format = Value(e,"Format"), LastPage = Math.Max(0, Number(e,"CurrentPage")),
                Read = pages > 0 && last > 0 && (last + 1L) * 100 >= pages * 95L,
                ScanError = File.Exists(mapped) ? null : "Imported comic path not found",
                OriginalXml = e.ToString(SaveOptions.DisableFormatting),
                Metadata = MetadataFields.All.Where(field => e.Element(field) != null).ToDictionary(field => field, field => (string?)e.Element(field)) });
        }
        void ParseItems(XElement? container, string prefix)
        {
            if (container == null) return;
            foreach (var e in container.Elements("Item"))
            {
                token.ThrowIfCancellationRequested();
                var type = (string?)e.Attribute(Xsi + "type") ?? "";
                var name = Value(e,"Name");
                if (type == "ComicListItemFolder") { ParseItems(e.Element("Items"), prefix + name + " / "); continue; }
                if (type == "ComicLibraryListItem") continue;
                var list = new SavedComicList { Id = Id(e), Name = prefix + name, OriginalXml = e.ToString(SaveOptions.DisableFormatting) };
                if (type == "ComicIdListItem")
                    list.BookIds = e.Element("BookIds")?.Elements().Select(x => Guid.TryParse(x.Value,out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToList() ?? [];
                else if (type == "ComicSmartListItem")
                {
                    list.Smart = true;
                    if (Value(e,"BaseListId") is not ("" or "00000000-0000-0000-0000-000000000000") ||
                        Value(e,"Limit") is not ("" or "false" or "0") || e.Element("FilteredIds")?.HasElements == true || Value(e,"NotInBaseList") == "true")
                        list.UnsupportedReason = "Base lists or limits need migration.";
                    else ParseRules(e,list);
                }
                else list.UnsupportedReason = "Unknown upstream list type: " + type;
                if (list.UnsupportedReason != null) result.Warnings.Add(list.Name + ": " + list.UnsupportedReason);
                result.Lists.Add(list);
            }
        }
        ParseItems(root.Element("ComicLists"), "");
        return result;
    }

    private static void ParseRules(XElement e, SavedComicList list)
    {
        list.MatchAny = Value(e,"MatcherMode") == "Or";
        if (Value(e,"MatcherMode") is not ("" or "And" or "Or"))
        { list.UnsupportedReason = "Unsupported matcher mode"; return; }
        foreach (var matcher in e.Element("Matchers")?.Elements() ?? [])
        {
            var type = (string?)matcher.Attribute(Xsi + "type") ?? matcher.Name.LocalName;
            var field = type switch {
                "ComicBookSeriesMatcher" => "Series", "ComicBookTitleMatcher" => "Title",
                "ComicBookPublisherMatcher" => "Publisher", "ComicBookFormatMatcher" => "Format", _ => null };
            string? op = Value(matcher,"MatchOperator") switch {
                "" or "0" => "Equals", "1" => "Contains", "4" => "Starts with", "5" => "Ends with", _ => null };
            string value = Value(matcher,"MatchValue");
            if (field == null || op == null || value.Contains('{') || value.Contains('}'))
            { list.UnsupportedReason = "Unsupported upstream rule: " + type; return; }
            list.Rules.Add(new ComicRule { Field = field, Operator = op, Value = value,
                Negate = Value(matcher,"Not") == "true", IgnoreCase = Value(matcher,"IgnoreCase") != "false" });
        }
        if (list.Rules.Count == 0) list.UnsupportedReason = "Empty or unsupported rule collection";
    }

    public static (SavedComicList List, List<string> Warnings) ImportReadingList(string path, IEnumerable<LibraryBook> books)
    {
        var root = Read(path).Root ?? throw new InvalidDataException("Empty reading list.");
        if (root.Name.LocalName != "ReadingList") throw new InvalidDataException("Expected ComicRack ReadingList.");
        var list = new SavedComicList { Name = Value(root,"Name"), OriginalXml = root.ToString(SaveOptions.DisableFormatting) };
        var warnings = new List<string>();
        if (root.Element("Matchers")?.HasElements == true)
        { list.Smart = true; ParseRules(root,list); if (list.UnsupportedReason != null) warnings.Add(list.UnsupportedReason); return (list,warnings); }
        var index = books.GroupBy(b=>b.Id).ToDictionary(g=>g.Key,g=>g.First());
        var all = index.Values.ToArray();
        foreach (var e in root.Element("Books")?.Elements("Book") ?? [])
        {
            if (Guid.TryParse(Value(e,"Id"),out var id) && index.ContainsKey(id)) { list.BookIds.Add(id); continue; }
            var matches = all.Where(b => b.Series.Equals(Value(e,"Series"),StringComparison.OrdinalIgnoreCase)
                && ComicVineClient.NormalizeIssue(b.Number) == ComicVineClient.NormalizeIssue(Value(e,"Number"))
                && (Value(e,"Year") is "" or "-1" || b.Year == Value(e,"Year"))
                && (Value(e,"Volume") is "" or "-1" || b.Volume == Value(e,"Volume"))
                && (Value(e,"Format") == "" || b.Format.Equals(Value(e,"Format"),StringComparison.OrdinalIgnoreCase))).Take(2).ToArray();
            if (matches.Length == 1) list.BookIds.Add(matches[0].Id);
            else warnings.Add("Unmatched or ambiguous: " + Value(e,"Series") + " #" + Value(e,"Number"));
        }
        return (list,warnings);
    }
}
