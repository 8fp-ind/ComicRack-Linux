namespace ComicRack.Linux.Core;

public sealed record MissingComic(Guid Id,string Path,string Series,string Number);
public sealed record Relocation(Guid Id,string OldPath,string NewPath,string? Error);
public static class LibraryMaintenance
{
    public static Task<IReadOnlyList<MissingComic>> FindMissingAsync(IEnumerable<LibraryBook> books,CancellationToken token=default)
    {
        var snapshot=books.Select(b=>new MissingComic(b.Id,b.Path,b.Series,b.Number)).ToArray();
        return Task.Run<IReadOnlyList<MissingComic>>(()=>{
            var missing=new List<MissingComic>();
            foreach(var b in snapshot){token.ThrowIfCancellationRequested();if(!File.Exists(b.Path))missing.Add(b);}
            return missing;
        },token);
    }
    public static Task<IReadOnlyList<Relocation>> PlanRelocationAsync(IEnumerable<MissingComic> missing,string root,CancellationToken token=default)
    {
        var items=missing.ToArray();
        root=Path.GetFullPath(root);
        return Task.Run<IReadOnlyList<Relocation>>(()=>{
            var names=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
            var options=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
            foreach(string file in Directory.EnumerateFiles(root,"*",options)){
                token.ThrowIfCancellationRequested();
                if(!LocalLibrary.IsComicPath(file))continue;
                string name=Path.GetFileName(file);
                if(!names.TryGetValue(name,out var matches))names[name]=matches=new();
                matches.Add(file);
            }
            var plans=new List<Relocation>();
            foreach(var item in items){
                token.ThrowIfCancellationRequested();
                // Windows paths can survive original database import.
                string name=Path.GetFileName(item.Path.Replace('\\','/'));
                if(!names.TryGetValue(name,out var matches)||matches.Count==0)
                    plans.Add(new(item.Id,item.Path,"","No matching filename"));
                else if(matches.Count!=1)
                    plans.Add(new(item.Id,item.Path,"","Ambiguous filename ("+matches.Count+" candidates)"));
                else plans.Add(new(item.Id,item.Path,matches[0],null));
            }
            var duplicates=plans.Where(p=>p.Error==null).GroupBy(p=>p.NewPath,StringComparer.Ordinal)
                .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
            return plans.Select(p=>duplicates.Contains(p.NewPath)?p with{Error="Multiple records match this file"}:p).ToArray();
        },token);
    }
    public static void ApplyRelocation(LocalLibrary library,Relocation plan)
    {
        if(plan.Error!=null)throw new InvalidOperationException(plan.Error);
        var book=library.Books.SingleOrDefault(b=>b.Id==plan.Id&&b.Path==plan.OldPath)
            ??throw new InvalidOperationException("Record changed since preview.");
        if(File.Exists(book.Path))throw new InvalidOperationException("Original path is accessible again.");
        if(!File.Exists(plan.NewPath)||!LocalLibrary.IsComicPath(plan.NewPath))throw new IOException("Replacement file is missing or unsupported.");
        if(library.Books.Any(b=>b.Path==plan.NewPath))throw new InvalidOperationException("Replacement path is already registered.");
        book.Path=plan.NewPath;book.ScannedLength=null;book.ScannedWriteTicks=null;book.ScanError=null;
    }
    public static int RemoveRecords(LocalLibrary library,IEnumerable<Guid> ids)
    {
        var remove=ids.ToHashSet();
        int count=library.Books.RemoveAll(b=>remove.Contains(b.Id));
        foreach(var list in library.Lists)list.BookIds.RemoveAll(remove.Contains);
        library.LastDataEdits.RemoveAll(p=>remove.Contains(p.BookId));
        return count;
    }
}
