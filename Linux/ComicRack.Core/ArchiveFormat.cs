namespace ComicRack.Linux.Core;

public enum ArchiveFormat { Unknown, Zip, Rar4, Rar5, SevenZip, Pdf, Tar }

public static class ArchiveDetector
{
    public static ArchiveFormat Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 0x50, 0x4B, 0x03, 0x04 }) ||
            bytes.StartsWith(new byte[] { 0x50, 0x4B, 0x05, 0x06 }) ||
            bytes.StartsWith(new byte[] { 0x50, 0x4B, 0x07, 0x08 }))
            return ArchiveFormat.Zip;
        if (bytes.StartsWith(new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x01, 0x00 }))
            return ArchiveFormat.Rar5;
        if (bytes.StartsWith(new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00 }))
            return ArchiveFormat.Rar4;
        if (bytes.StartsWith(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }))
            return ArchiveFormat.SevenZip;
        if (bytes.StartsWith("%PDF-"u8)) return ArchiveFormat.Pdf;
        if(bytes.Length>=262&&bytes.Slice(257,5).SequenceEqual("ustar"u8))return ArchiveFormat.Tar;
        return ArchiveFormat.Unknown;
    }

    public static ArchiveFormat DetectFile(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[512];
        int count = stream.ReadAtLeast(header, header.Length, false);
        return Detect(header[..count]);
    }
}
