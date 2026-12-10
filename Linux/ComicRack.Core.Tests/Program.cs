using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ComicRack.Linux.Core;
using cYo.Projects.ComicRack.Engine;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAILED: " + name);
    Console.WriteLine("PASS: " + name);
}

static ComicInfoDocument Parse(string xml)
{
    using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
    return ComicInfoDocument.Read(input);
}

var parsed = ComicNameInfo.FromFilePath("/comics/Batman 001 (2011).cbz", false);
Check(parsed.Series == "Batman" && parsed.Number == "1" && parsed.Year == 2011, "Original parser: issue and year");
Check(ComicNameInfo.FromFilePath("/comics/Batman 002 (2011).cbz", false).Number == "2", "Original parser: consecutive issue");
Check(ArchiveDetector.Detect(new byte[] {0x52,0x61,0x72,0x21,0x1A,0x07,0x00}) == ArchiveFormat.Rar4, "RAR4 signature");
Check(ArchiveDetector.Detect(new byte[] {0x52,0x61,0x72,0x21,0x1A,0x07,0x01,0x00}) == ArchiveFormat.Rar5, "RAR5 signature");
Check(ArchiveDetector.Detect(new byte[] {0x37,0x7A,0xBC,0xAF,0x27,0x1C}) == ArchiveFormat.SevenZip, "7z signature");
Check(ArchiveDetector.Detect("%PDF-1.7"u8) == ArchiveFormat.Pdf, "PDF signature");
Check(ArchiveDetector.Detect("PK"u8) == ArchiveFormat.Unknown, "Truncated header");

var info = Parse("<ComicInfo><Series>Batman</Series><Number>1</Number><Custom flag='yes'>keep</Custom><Pages><Page Image='0' Type='FrontCover'/></Pages></ComicInfo>");
info.Set("Publisher", "DC");
info.Set("Number", "1.5");
info.Set("Series", null);
using var output = new MemoryStream();
info.Write(output);
output.Position = 0;
var xml = XDocument.Load(output);
Check(xml.Root!.Element("Number")?.Value == "1.5" && xml.Root.Element("Series") is null, "Metadata editing");
Check(xml.Root.Element("Custom")?.Attribute("flag")?.Value == "yes" &&
    xml.Root.Element("Pages")?.Element("Page")?.Attribute("Type")?.Value == "FrontCover", "Preserve unknown data and pages");

bool blocked = false;
try { info.Set("Pages", "bad"); } catch (InvalidOperationException) { blocked = true; }
Check(blocked, "Prevent destructive scalar page edit");
blocked = false;
try { Parse("<!DOCTYPE ComicInfo [<!ENTITY a 'bad'>]><ComicInfo><Title>&a;</Title></ComicInfo>"); }
catch (XmlException) { blocked = true; }
Check(blocked, "Reject DTDs");

string temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".cbr");
try
{
    using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
    using (var writer = new StreamWriter(zip.CreateEntry("ComicInfo.xml").Open()))
        writer.Write("<ComicInfo><Series>Batman</Series></ComicInfo>");
    Check(ArchiveDetector.DetectFile(temp) == ArchiveFormat.Zip, "ZIP mislabeled as CBR");
    Check(ComicInfoDocument.ReadZip(temp)?.Get("Series") == "Batman", "Read mislabeled archive metadata");
}
finally { File.Delete(temp); }
Console.WriteLine("Native core smoke tests passed.");
