using System.IO.Compression;

namespace ComicRack.Linux.Core;

public sealed record MetadataEditResult(string Path, bool Success, string? BackupPath, string? Error);

public static class ZipMetadataWriter
{
    /// <summary>
    /// Edit a sibling temporary copy, then replace the original. Never edit the original ZIP in place.
    /// Non-ZIP archives and symbolic links are rejected. Backups are retained by default.
    /// </summary>
    public static string? Edit(string path, IReadOnlyDictionary<string, string?> changes,
        bool keepBackup = true, CancellationToken cancellationToken = default)
    {
        if(changes.Keys.Any(MetadataFields.IsLocalOnlyField))throw new ArgumentException("Collection metadata cannot be embedded.");
        if(changes.Count==0)return null;
        return EditDocument(path,info=>{foreach(var change in changes)info.Set(change.Key,change.Value);},keepBackup,cancellationToken);
    }

    public static string? EditPages(string path,IReadOnlyList<PageMetadata> changes,CancellationToken token=default)
    {
        if(changes.Count==0)return null;
        return EditDocument(path,info=>{foreach(var page in changes)info.SetPage(page);},true,token);
    }

    private static string? EditDocument(string path,Action<ComicInfoDocument> edit,bool keepBackup,CancellationToken cancellationToken)
    {
        path = Path.GetFullPath(path);
        var original = new FileInfo(path);
        if (original.LinkTarget != null) throw new IOException("Symbolic links cannot be edited.");
        if (ArchiveDetector.DetectFile(path) != ArchiveFormat.Zip)
            throw new NotSupportedException("Only ZIP-based archives can be edited in place.");
        cancellationToken.ThrowIfCancellationRequested();
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string? backup = keepBackup ? path + "." + Guid.NewGuid().ToString("N") + ".bak" : null;
        bool replaced = false;
        try
        {
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            long length = source.Length;
            DateTime modified = File.GetLastWriteTimeUtc(path);
            using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Copy(source, target, cancellationToken);
                target.Flush(flushToDisk: true);
            }
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Update))
            {
                var entries = archive.Entries.Where(e => string.Equals(e.FullName, "ComicInfo.xml", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (entries.Length > 1) throw new InvalidDataException("Multiple root ComicInfo.xml entries.");
                var info = ComicInfoDocument.Empty();
                if (entries.Length == 1)
                {
                    if (entries[0].Length > 8 * 1024 * 1024) throw new InvalidDataException("Metadata exceeds size limit.");
                    using (var input = entries[0].Open()) info = ComicInfoDocument.Read(input);
                }
                edit(info);
                cancellationToken.ThrowIfCancellationRequested();
                using var metadata = new MemoryStream();
                info.Write(metadata);
                if (metadata.Length > 8 * 1024 * 1024) throw new InvalidDataException("Updated metadata exceeds size limit.");
                foreach (var entry in entries) entry.Delete();
                using var output = archive.CreateEntry("ComicInfo.xml").Open();
                metadata.Position = 0;
                metadata.CopyTo(output);
            }
            using (var flush = new FileStream(temporary, FileMode.Open, FileAccess.Write, FileShare.None))
                flush.Flush(flushToDisk: true);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(path));
            if (backup != null)
            {
                source.Position = 0;
                using var saved = new FileStream(backup, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                Copy(source, saved, cancellationToken);
                saved.Flush(flushToDisk: true);
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(backup, File.GetUnixFileMode(path));
            }
            cancellationToken.ThrowIfCancellationRequested();
            original.Refresh();
            if (original.LinkTarget != null || original.Length != length || original.LastWriteTimeUtc != modified)
                throw new IOException("Original archive changed while editing.");
            source.Dispose();
            File.Move(temporary, path, overwrite: true);
            replaced = true;
            return backup;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
            if (!replaced && backup != null && File.Exists(backup)) File.Delete(backup);
        }
    }

    public static async Task<IReadOnlyList<MetadataEditResult>> EditBatchAsync(IEnumerable<string> paths,
        IReadOnlyDictionary<string, string?> changes, bool keepBackup = true,
        IProgress<MetadataEditResult>? progress = null, CancellationToken cancellationToken = default)
    {
        var files = paths.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToArray();
        var patch = new Dictionary<string, string?>(changes);
        return await Task.Run(() =>
        {
            var results = new List<MetadataEditResult>();
            foreach (string path in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                MetadataEditResult result;
                try { result = new(path, true, Edit(path, patch, keepBackup, cancellationToken), null); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                    or ArgumentException or InvalidOperationException or InvalidDataException or System.Xml.XmlException)
                { result = new(path, false, null, ex.Message); }
                results.Add(result);
                progress?.Report(result);
            }
            return (IReadOnlyList<MetadataEditResult>)results;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static void Copy(Stream input, Stream output, CancellationToken token)
    {
        byte[] buffer = new byte[128 * 1024];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int read = input.Read(buffer, 0, buffer.Length);
            if (read == 0) return;
            output.Write(buffer, 0, read);
        }
    }
}
