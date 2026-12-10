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

    public static readonly string[] PageTypes=["FrontCover","InnerCover","Roundup","Story","Advertisement","Editorial","Letters","Preview","BackCover","Other","Deleted"];
    public IReadOnlyList<PageMetadata> GetPages()
    {
        var containers=Root.Elements("Pages").ToArray();
        if(containers.Length>1)throw new InvalidDataException("Duplicate Pages collections.");
        var result=new List<PageMetadata>();var seen=new HashSet<int>();
        foreach(var page in containers.SingleOrDefault()?.Elements("Page")??[])
        {
            if(!int.TryParse((string?)page.Attribute("Image"),out int index)||index<0||!seen.Add(index))
                throw new InvalidDataException("Missing or duplicate page image index.");
            result.Add(new(index,(string?)page.Attribute("Type")??"Story",(string?)page.Attribute("Bookmark")??"",
                (string?)page.Attribute("DoublePage")=="True"||(string?)page.Attribute("DoublePage")=="true"));
        }
        return result;
    }
    public void SetPage(PageMetadata value)
    {
        if(value.Image<0||!PageTypes.Contains(value.Type)||value.Bookmark.Length>2048)
            throw new ArgumentException("Invalid page metadata.");
        _=GetPages();
        var container=Root.Element("Pages");
        if(container==null){container=new XElement("Pages");Root.Add(container);}
        var page=container.Elements("Page").SingleOrDefault(p=>(int?)p.Attribute("Image")==value.Image);
        if(page==null){page=new XElement("Page",new XAttribute("Image",value.Image));container.Add(page);}
        page.SetAttributeValue("Type",value.Type);
        page.SetAttributeValue("Bookmark",string.IsNullOrWhiteSpace(value.Bookmark)?null:value.Bookmark);
        page.SetAttributeValue("DoublePage",value.DoublePage?"True":"False");
    }

    // Retain all attributes on selected page records while remapping their image indexes.
    public void RemapPages(IReadOnlyList<int> order,int originalCount)
    {
        if(order.Count==0||order.Distinct().Count()!=order.Count||order.Any(i=>i<0||i>=originalCount))
            throw new ArgumentException("Invalid page sequence.");
        _=GetPages();
        var container=Root.Element("Pages");
        if(container==null){container=new XElement("Pages");Root.Add(container);}
        var original=container.Elements("Page").ToDictionary(p=>(int)p.Attribute("Image")!);
        if(original.Keys.Any(i=>i>=originalCount))throw new InvalidDataException("Metadata page index exceeds source page count.");
        foreach(var p in container.Elements("Page").ToArray())p.Remove();
        for(int index=0;index<order.Count;index++)
        {
            var page=original.TryGetValue(order[index],out var previous)?new XElement(previous):new XElement("Page",new XAttribute("Type",order[index]==0?"FrontCover":"Story"));
            page.SetAttributeValue("Image",index);
            container.Add(page);
        }
        Set("PageCount",order.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        // A preferred cover index refers to the original image index.
        if(int.TryParse(Get("PreferredFrontCover"),out int cover))
        {
            int mapped=Array.IndexOf(order.ToArray(),cover);
            Set("PreferredFrontCover",mapped<0?null:mapped.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public void UpdateImageGeometry(int index,int width,int height,int size)
    {
        if(index<0||width<=0||height<=0||size<=0)throw new ArgumentException("Invalid transformed image geometry.");
        var page=Root.Element("Pages")?.Elements("Page").SingleOrDefault(p=>(int?)p.Attribute("Image")==index)
            ??throw new InvalidDataException("Missing remapped page record.");
        page.SetAttributeValue("ImageWidth",width);page.SetAttributeValue("ImageHeight",height);
        page.SetAttributeValue("ImageSize",size);page.SetAttributeValue("DoublePage",width>height?"True":"False");
        // Original image keys and rotation metadata do not describe the new pixels.
        page.SetAttributeValue("Key",null);page.SetAttributeValue("Rotation",null);
    }

    public void Write(Stream output) => document.Save(output, SaveOptions.DisableFormatting);
}

public sealed record PageMetadata(int Image,string Type,string Bookmark,bool DoublePage);
