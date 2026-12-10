using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace ComicRack.Linux.Core;

/// <summary>Loss-minimizing ComicInfo.xml adapter. Unknown nodes and page data are retained.</summary>
public sealed class ComicInfoDocument
{
    private readonly XDocument document;
    private XElement Root => document.Root!;
    private ComicInfoDocument(XDocument document)
    {
        if (document.Root?.Name != XName.Get("ComicInfo"))
            throw new InvalidDataException("Expected a ComicInfo XML root.");
        this.document = document;
    }

    public static ComicInfoDocument Empty() => new(new XDocument(new XElement("ComicInfo")));

    public static ComicInfoDocument Read(Stream stream)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = 8 * 1024 * 1024, CloseInput = false
        });
        return new(XDocument.Load(reader, LoadOptions.PreserveWhitespace));
    }

    public static ComicInfoDocument? ReadZip(string path)
    {
        if (ArchiveDetector.DetectFile(path) != ArchiveFormat.Zip)
            throw new NotSupportedException("Only ZIP-based archives are supported by this adapter.");
        using var archive = ZipFile.OpenRead(path);
        var matches = archive.Entries.Where(e =>
            string.Equals(e.FullName, "ComicInfo.xml", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) return null;
        if (matches.Length != 1) throw new InvalidDataException("Multiple root ComicInfo.xml entries.");
        if (matches[0].Length > 8 * 1024 * 1024)
            throw new InvalidDataException("ComicInfo.xml exceeds the metadata size limit.");
        using var stream = matches[0].Open();
        return Read(stream);
    }

    public string? Get(string field) => Root.Element(XName.Get(field))?.Value;

    // Null removes a field; an empty string is a deliberate blank value.
    // Structured values (such as Pages) must not be edited as scalar text.
    public void Set(string field, string? value)
    {
        XmlConvert.VerifyNCName(field);
        var elements = Root.Elements(XName.Get(field)).ToArray();
        if (elements.Length > 1 || elements.Any(e => e.HasElements || e.HasAttributes) || field == "Pages")
            throw new InvalidOperationException("Structured or duplicate metadata cannot be edited as text.");
        Root.SetElementValue(XName.Get(field), value);
    }

    public void Write(Stream output) => document.Save(output, SaveOptions.DisableFormatting);
}
