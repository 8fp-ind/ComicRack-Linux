using System.Text.RegularExpressions;

namespace ComicRack.Linux.Core;

public sealed class MetadataAction
{
    public string Field { get; set; } = "Publisher";
    public string Operation { get; set; } = "Set";
    public string Value { get; set; } = "";
    public string Replacement { get; set; } = "";
    public string? LegacyModifier {get;set;}
    public string? CustomValueName {get;set;}
    public static readonly string[] Operations = ["Set","Set if empty","Clear","Copy field","Replace text","Regex replace","Append","Remove list item","Trim","Concatenate","Legacy regex replace"];
    public void Validate()
    {
        if(LegacyModifier!=null){LegacyDataOperations.ValidateAction(Field,LegacyModifier,Value);if(CustomValueName!=null&&(Field!=CustomMetadata.Field||string.IsNullOrWhiteSpace(CustomValueName)))throw new ArgumentException("Invalid custom field action.");return;}
        if(!MetadataFields.All.Contains(Field)||!Operations.Contains(Operation))throw new ArgumentException("Unknown metadata field or operation.");
        if(Operation=="Copy field"&&!MetadataFields.All.Contains(Value))throw new ArgumentException("Copy field requires a valid source field name.");
        if(Operation=="Replace text"&&Value.Length==0)throw new ArgumentException("Replacement search cannot be empty.");
        if(Operation is "Regex replace" or "Legacy regex replace")_=new Regex(Value,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        if(Operation is "Set" or "Set if empty")MetadataFields.Validate(new Dictionary<string,string?>{{Field,Value}});
    }
    internal string? Evaluate(string? previous,Func<string,string?> get,LegacyDataPreferences? preferences=null)
    {
        if(LegacyModifier!=null){
            if(CustomValueName!=null)return CustomMetadata.Set(previous,CustomValueName,LegacyDataOperations.Apply(Field,LegacyModifier,Value,CustomMetadata.Get(previous,CustomValueName),get,preferences));
            return LegacyDataOperations.Apply(Field,LegacyModifier,Value,previous,get,preferences);
        }
        string old=previous??"";
        return Operation switch {
            "Set"=>Value,
            "Set if empty"=>string.IsNullOrWhiteSpace(old)?Value:previous,
            "Clear"=>null,
            "Copy field"=>get(Value),
            "Replace text"=>old.Replace(Value,Replacement,StringComparison.OrdinalIgnoreCase),
            "Regex replace"=>Regex.Replace(old,Value,Replacement,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)),
            "Append"=>Append(old,Value),
            "Remove list item"=>string.Join(", ",Split(old).Where(x=>!x.Equals(Value.Trim(),StringComparison.OrdinalIgnoreCase))),
            "Trim"=>old.Trim(),
            "Concatenate"=>old+Value,
            "Legacy regex replace"=>Regex.Replace(old,Value,Replacement,RegexOptions.IgnoreCase|RegexOptions.Singleline|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)),
            _=>throw new ArgumentException("Unknown metadata operation.")
        };
    }
    private static string[] Split(string value)=>value.Split(new[]{',',';'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
    private static string Append(string old,string value)=>string.Join(", ",Split(old).Concat(Split(value)).Distinct(StringComparer.OrdinalIgnoreCase));
}
public sealed class DataRuleSet
{
    public Guid Id { get; set; }=Guid.NewGuid();
    public string Name { get; set; }="";
    public bool MatchAny { get; set; }
    public List<ComicRule> Conditions { get; set; }=new();
    public List<MetadataAction> Actions { get; set; }=new();
    public List<DataRuleSet>? Steps {get;set;}
    public string? LegacySource {get;set;}
    public LegacyDataPreferences? LegacyPreferences {get;set;}
    public override string ToString()=>Name;
    public void Validate(int depth=0)
    {
        if(depth>16)throw new ArgumentException("Data Manager profile nesting exceeds limit.");
        if(Conditions==null||Actions==null||Conditions.Count>500||Actions.Count>500||Steps?.Count>500||Conditions.Any(c=>c==null)||Actions.Any(a=>a==null)||Steps?.Any(s=>s==null)==true)
            throw new ArgumentException("Invalid or oversized Data Manager rule collection.");
        if(string.IsNullOrWhiteSpace(Name)||(Actions.Count==0&&(Steps==null||Steps.Count==0)))throw new ArgumentException("Name and at least one action required.");
        foreach(var condition in Conditions)condition.Validate();
        foreach(var action in Actions)action.Validate();
        if(Steps!=null)foreach(var step in Steps)step.Validate(depth+1);
    }
}
public sealed record FieldChange(string Field,string? Before,string? After,bool HadOverride,string? PreviousOverride);
public sealed record DataPlan(Guid BookId,string Path,IReadOnlyList<FieldChange> Changes,string? Error=null);
public static class DataManager
{
    public static IReadOnlyList<DataPlan> Preview(IEnumerable<LibraryBook> books,DataRuleSet rule,CancellationToken token=default)
    {
        rule.Validate();
        var output=new List<DataPlan>();
        foreach(var book in books.DistinctBy(x=>x.Id))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var patch=new Dictionary<string,string?>();
                // A private working copy allows later rules to see earlier edits without modifying the live record.
                var working=new LibraryBook{Id=book.Id,Path=book.Path,Read=book.Read,LastPage=book.LastPage,FurthestPageRead=book.FurthestPageRead,OpenedCount=book.OpenedCount,Bookmarks=book.Bookmarks.ToList(),ScannedLength=book.ScannedLength,ImportedFileSize=book.ImportedFileSize};
                working.ApplyFields(MetadataFields.All.ToDictionary(k=>k,k=>book.Field(k)),local:false);
                string? Get(string field)=>patch.TryGetValue(field,out var val)?val:LegacyDataOperations.ReadField(working,field);
                void Evaluate(DataRuleSet node,LegacyDataPreferences? inherited=null){
                    var preferences=node.LegacyPreferences??inherited;
                    token.ThrowIfCancellationRequested();
                    if(node.Conditions.Count>0&&!(node.MatchAny?node.Conditions.Any(c=>c.Matches(working)):node.Conditions.All(c=>c.Matches(working))))return;
                    if(node.Steps!=null)foreach(var step in node.Steps)Evaluate(step,preferences);
                    foreach(var action in node.Actions){
                        token.ThrowIfCancellationRequested();
                        var update=action.LegacyModifier is "RegExVarReplace" or "RegExVarAppend"?LegacyDataOperations.Capture(action.Field,action.LegacyModifier,action.Value,Get,action.CustomValueName,preferences):MetadataFields.Validate(new Dictionary<string,string?>{{action.Field,action.Evaluate(Get(action.Field),Get,preferences)}});
                        foreach(var pair in update)patch[pair.Key]=pair.Value;
                        working.ApplyFields(update,false);
                    }
                }
                Evaluate(rule);
                var validated=MetadataFields.Validate(patch);
                var changes=validated.Where(x=>!string.Equals(book.Field(x.Key),x.Value,StringComparison.Ordinal))
                    .Select(x=>new FieldChange(x.Key,book.Field(x.Key),x.Value,book.LocalOverrides.ContainsKey(x.Key),book.LocalOverrides.GetValueOrDefault(x.Key))).ToArray();
                if(changes.Length>0)output.Add(new(book.Id,book.Path,changes));
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or NotSupportedException or RegexMatchTimeoutException or ArithmeticException)
            {
                output.Add(new(book.Id,book.Path,[],ex.Message));
                if(rule.LegacyPreferences?.StopAfterFirstError==true)break;
            }
        }
        return output;
    }
    public static void ExportPreviewCsv(string path,IEnumerable<DataPlan> plans,CancellationToken token=default)
    {
        static string Cell(string? value){
            string text=value??"";
            if(text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@'||text.StartsWith('\t')||text.StartsWith('\r'))text="'"+text;
            return "\""+text.Replace("\"","\"\"")+"\"";
        }
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(stream,new System.Text.UTF8Encoding(true))){
                writer.WriteLine("Book ID,Path,Field,Before,After,Error");
                foreach(var plan in plans){
                    token.ThrowIfCancellationRequested();
                    if(plan.Error!=null)
                        writer.WriteLine(string.Join(",",new[]{plan.BookId.ToString(),plan.Path,"","","",plan.Error}.Select(Cell)));
                    else foreach(var change in plan.Changes){
                        token.ThrowIfCancellationRequested();
                        writer.WriteLine(string.Join(",",new[]{plan.BookId.ToString(),plan.Path,change.Field,change.Before,change.After,""}.Select(Cell)));
                    }
                }
            }
            token.ThrowIfCancellationRequested();File.Move(temp,path,false);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }

    public static void ApplyLocal(LibraryBook book,DataPlan plan)
    {
        Verify(book,plan,false);
        book.ApplyFields(plan.Changes.ToDictionary(x=>x.Field,x=>x.After),local:true);
    }
    public static void UndoLocal(LibraryBook book,DataPlan plan)
    {
        Verify(book,plan,true);
        foreach(var change in plan.Changes)
        {
            book.ApplyFields(new Dictionary<string,string?>{{change.Field,change.Before}},local:false);
            if(change.HadOverride)book.LocalOverrides[change.Field]=change.PreviousOverride;
            else book.LocalOverrides.Remove(change.Field);
        }
    }
    // A failed persistence callback rolls back every applied field and the undo journal.
    public static (int Updated,int Skipped) CommitBatch(LocalLibrary library,IEnumerable<DataPlan> plans,Action save)
    {
        var index=library.Books.ToDictionary(b=>b.Id);
        var previous=library.LastDataEdits;
        var applied=new List<DataPlan>();int skipped=0;
        foreach(var plan in plans)
        {
            if(!index.TryGetValue(plan.BookId,out var book)||plan.Error!=null){skipped++;continue;}
            try{ApplyLocal(book,plan);applied.Add(plan);}catch(InvalidOperationException){skipped++;}
        }
        if(applied.Count==0)return(0,skipped);
        library.LastDataEdits=applied;
        try{save();}
        catch{
            foreach(var plan in applied.AsEnumerable().Reverse())UndoLocal(index[plan.BookId],plan);
            library.LastDataEdits=previous;
            throw;
        }
        return(applied.Count,skipped);
    }
    public static (int Updated,int Skipped) UndoBatch(LocalLibrary library,Action save)
    {
        var index=library.Books.ToDictionary(b=>b.Id);
        var previous=library.LastDataEdits;
        var undone=new List<DataPlan>();var remaining=new List<DataPlan>();
        foreach(var plan in previous)
        {
            if(!index.TryGetValue(plan.BookId,out var book)){remaining.Add(plan);continue;}
            try{UndoLocal(book,plan);undone.Add(plan);}catch(InvalidOperationException){remaining.Add(plan);}
        }
        if(undone.Count==0)return(0,remaining.Count);
        library.LastDataEdits=remaining;
        try{save();}
        catch{
            foreach(var plan in undone.AsEnumerable().Reverse())ApplyLocal(index[plan.BookId],plan);
            library.LastDataEdits=previous;
            throw;
        }
        return(undone.Count,remaining.Count);
    }
    private static void Verify(LibraryBook book,DataPlan plan,bool undo)
    {
        if(plan.Error!=null||book.Id!=plan.BookId||book.Path!=plan.Path)throw new InvalidOperationException("Plan is invalid or book changed.");
        foreach(var change in plan.Changes)
        {
            string? expected=undo?change.After:change.Before;
            if(!string.Equals(book.Field(change.Field),expected,StringComparison.Ordinal)&&
                !(string.IsNullOrEmpty(book.Field(change.Field))&&string.IsNullOrEmpty(expected)))
                throw new InvalidOperationException("Metadata changed since preview. Generate a new plan.");
            bool had=book.LocalOverrides.TryGetValue(change.Field,out var prior);
            if(undo?(!had||prior!=change.After):(had!=change.HadOverride||prior!=change.PreviousOverride))
                throw new InvalidOperationException("Local override changed since preview.");
        }
    }
}
