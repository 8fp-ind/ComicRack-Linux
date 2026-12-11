using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

internal sealed class DataManagerWindow : Window
{
    private readonly LocalLibrary library;
    private readonly LibraryBook[] books;
    private readonly Action saveLibrary;
    private readonly ComboBox presets=new();
    private readonly TextBox name=new(){Watermark="Preset name"};
    private readonly CheckBox matchAny=new(){Content="Match any condition (OR)"};
    private readonly StackPanel conditions=new(){Spacing=5};
    private readonly StackPanel actions=new(){Spacing=5};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly ListBox preview=new(){Height=200};
    private readonly List<ConditionEditor> conditionRows=new();
    private sealed record ConditionEditor(Control View,Func<ComicRule> Read);
    private readonly List<(ComboBox Field,ComboBox Op,TextBox A,TextBox B,Grid Row)> actionRows=new();
    private readonly List<Button> buttons=new();
    private IReadOnlyList<DataPlan> plan=[];
    private bool busy,changed;
    private DataRuleSet? loadedProfile;
    private readonly TextBlock profileSummary=new(){TextWrapping=TextWrapping.Wrap};
    private CancellationTokenSource? cancellation;
    public DataManagerWindow(LocalLibrary library,IEnumerable<LibraryBook> books,Action saveLibrary)
    {
        this.library=library;this.books=books.DistinctBy(b=>b.Id).ToArray();this.saveLibrary=saveLibrary;
        Width=1050;Height=800;MinWidth=720;MinHeight=500;Title="Data Manager — metadata rules";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var body=new StackPanel{Spacing=10,Margin=new Thickness(16)};
        body.Children.Add(new TextBlock{Text=$"{this.books.Length:N0} selected comics. Rules run only on these comics. Changes stay in the local library; comic archives are not modified.",TextWrapping=TextWrapping.Wrap});
        var bar=new WrapPanel{Orientation=Orientation.Horizontal};
        bar.Children.Add(presets);
        AddButton(bar,"New preset",()=>{presets.SelectedItem=null;Load(null);return Task.CompletedTask;});
        AddButton(bar,"Save preset",SavePreset);
        AddButton(bar,"Delete preset",DeletePreset);
        AddButton(bar,"Import presets",ImportPresets);
        AddButton(bar,"Import original Data Manager profile",ImportLegacy);
        AddButton(bar,"Export saved presets",ExportPresets);
        AddButton(bar,"Edit profile hierarchy",EditHierarchy);
        AddButton(bar,"Edit full profile (advanced)",EditFullProfile);
        body.Children.Add(bar);body.Children.Add(name);body.Children.Add(matchAny);body.Children.Add(profileSummary);
        body.Children.Add(new TextBlock{Text="Conditions (none = all selected comics)",FontWeight=FontWeight.SemiBold});
        body.Children.Add(conditions);
        AddButton(body,"Add condition",()=>{AddCondition(new());return Task.CompletedTask;});
        AddButton(body,"Add condition group",()=>{AddCondition(new ComicRule{Children=new(){new ComicRule()}});return Task.CompletedTask;});
        body.Children.Add(new TextBlock{Text="Actions — evaluated in order",FontWeight=FontWeight.SemiBold});
        body.Children.Add(new TextBlock{Text="For replacement, enter search text and replacement. For Copy field, enter the source field name in Value.",TextWrapping=TextWrapping.Wrap});
        body.Children.Add(actions);
        AddButton(body,"Add action",()=>{AddAction(new());return Task.CompletedTask;});
        var run=new WrapPanel{Orientation=Orientation.Horizontal};
        AddButton(run,"Preview changes",BuildPreview);
        AddButton(run,"Export preview CSV",ExportPreview);
        AddButton(run,"Apply preview to library",Apply);
        AddButton(run,"Undo last Data Manager batch",Undo);
        var cancel=new Button{Content="Cancel preview",Margin=new Thickness(3)};
        cancel.Click+=(_,_)=>cancellation?.Cancel();run.Children.Add(cancel);
        body.Children.Add(run);body.Children.Add(status);body.Children.Add(preview);
        Content=new ScrollViewer{Content=body};
        presets.SelectionChanged+=(_,_)=>{if(!busy&&presets.SelectedItem is DataRuleSet rule)Load(rule);};
        Closing+=(_,e)=>{if(busy){e.Cancel=true;cancellation?.Cancel();}};
        Closed+=(_,_)=>cancellation?.Cancel();
        ReloadPresets(null);Load(null);
    }
    private void AddButton(Panel panel,string label,Func<Task> action)
    {
        var button=new Button{Content=label,Margin=new Thickness(3)};
        buttons.Add(button);panel.Children.Add(button);
        button.Click+=async(_,_)=>{
            if(busy)return;
            try{await action();}
            catch(OperationCanceledException){status.Text="Preview cancelled.";}
            catch(Exception ex){status.Text=ex.Message;}
        };
    }
    private void Invalidate()
    {
        changed=true;plan=[];preview.ItemsSource=null;
        status.Text="Rules changed. Generate a new preview before applying.";
    }
    private void ReloadPresets(DataRuleSet? selected)
    {
        presets.ItemsSource=library.DataRules.ToArray();presets.SelectedItem=selected;
    }
    private void Load(DataRuleSet? rule)
    {
        static bool LegacyCondition(ComicRule c)=>c.LegacyModifier!=null||c.Children?.Any(LegacyCondition)==true;
        loadedProfile=rule!=null&&(rule.Steps!=null||rule.LegacyPreferences!=null||rule.Conditions.Any(LegacyCondition)||rule.Actions.Any(a=>a.LegacyModifier!=null))?rule:null;
        name.Text=rule?.Name??"";matchAny.IsChecked=rule?.MatchAny==true;
        conditions.Children.Clear();actions.Children.Clear();conditionRows.Clear();actionRows.Clear();
        if(loadedProfile==null){
            foreach(var c in rule?.Conditions??[])AddCondition(c);
            foreach(var a in rule?.Actions??new List<MetadataAction>{new()})AddAction(a);
            profileSummary.Text="";
        }else{
            IEnumerable<string> Describe(DataRuleSet node,int depth){
                yield return new string(' ',depth*2)+node.Name+$" — {node.Conditions.Count} conditions, {node.Actions.Count} actions";
                foreach(var step in node.Steps??[])foreach(var line in Describe(step,depth+1))yield return line;
            }
            profileSummary.Text="Imported ordered profile. Use Edit profile hierarchy for graphical editing or Edit full profile (advanced) for structured text.\n"+string.Join("\n",Describe(loadedProfile,0));
        }
        name.IsEnabled=loadedProfile==null;matchAny.IsEnabled=loadedProfile==null;
        Invalidate();
        name.TextChanged-=NameChanged;name.TextChanged+=NameChanged;
        matchAny.IsCheckedChanged-=NameChanged;matchAny.IsCheckedChanged+=NameChanged;
    }
    private void NameChanged(object? sender,Avalonia.Interactivity.RoutedEventArgs e)=>Invalidate();
    private static Grid MakeRow(params Control[] controls)
    {
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions(string.Join(",",controls.Select((_,i)=>i==0?"150":i==1?"145":i>=controls.Length-1?"80":i==controls.Length-2&&controls.Length==6?"65":"*")))};
        for(int i=0;i<controls.Length;i++){Grid.SetColumn(controls[i],i);row.Children.Add(controls[i]);}
        return row;
    }
    private void AddCondition(ComicRule rule)
    {
        if(loadedProfile!=null)throw new InvalidOperationException("Imported profile structure is read-only. Choose New preset to edit native rules.");
        var editor=BuildCondition(rule,0);
        var row=new DockPanel();
        var remove=new Button{Content="Remove",Margin=new Thickness(3)};
        DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);row.Children.Add(editor.View);
        conditionRows.Add(editor);conditions.Children.Add(row);
        remove.Click+=(_,_)=>{conditionRows.Remove(editor);conditions.Children.Remove(row);Invalidate();};
        Invalidate();
    }
    private ConditionEditor BuildCondition(ComicRule rule,int depth)
    {
        if(rule.Children!=null){
            var panel=new StackPanel{Spacing=5,Margin=new Thickness(14,3,0,3)};
            var header=new WrapPanel{Orientation=Orientation.Horizontal};
            var any=new CheckBox{Content="Match any (OR)",IsChecked=rule.MatchAny};
            var negate=new CheckBox{Content="Not group",IsChecked=rule.Negate};
            header.Children.Add(any);header.Children.Add(negate);panel.Children.Add(header);
            var items=new StackPanel{Spacing=4};panel.Children.Add(items);
            var editors=new List<ConditionEditor>();
            void Add(ComicRule child){
                var editor=BuildCondition(child,depth+1);var row=new DockPanel();
                var remove=new Button{Content="Remove",Margin=new Thickness(3)};
                DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);row.Children.Add(editor.View);
                items.Children.Add(row);editors.Add(editor);
                remove.Click+=(_,_)=>{items.Children.Remove(row);editors.Remove(editor);Invalidate();};
            }
            foreach(var child in rule.Children)Add(child);
            var bar=new WrapPanel{Orientation=Orientation.Horizontal};
            var leaf=new Button{Content="+ Condition",Margin=new Thickness(3)};
            leaf.Click+=(_,_)=>{Add(new ComicRule());Invalidate();};bar.Children.Add(leaf);
            var group=new Button{Content="+ Group",IsEnabled=depth<15,Margin=new Thickness(3)};
            group.Click+=(_,_)=>{Add(new ComicRule{Children=new(){new ComicRule()}});Invalidate();};bar.Children.Add(group);
            panel.Children.Add(bar);
            any.IsCheckedChanged+=(_,_)=>Invalidate();negate.IsCheckedChanged+=(_,_)=>Invalidate();
            return new(panel,()=>new ComicRule{Children=editors.Select(e=>e.Read()).ToList(),MatchAny=any.IsChecked==true,Negate=negate.IsChecked==true});
        }
        var field=new ComboBox{ItemsSource=ComicRule.Fields,SelectedItem=rule.Field};
        var op=new ComboBox{ItemsSource=ComicRule.Operators,SelectedItem=rule.Operator};
        var a=new TextBox{Text=rule.Value,Watermark="Value"};
        var b=new TextBox{Text=rule.Value2,Watermark="Upper bound"};
        var not=new CheckBox{Content="Not",IsChecked=rule.Negate};
        var cs=new CheckBox{Content="Case",IsChecked=!rule.IgnoreCase};
        var custom=new TextBox{Text=rule.CustomValueName,Watermark="Custom field name",IsVisible=rule.Field=="CustomValue"};
        var row=MakeRow(field,op,a,b,custom,not,cs);
        field.SelectionChanged+=(_,_)=>custom.IsVisible=(string?)field.SelectedItem=="CustomValue";custom.TextChanged+=(_,_)=>Invalidate();
        field.SelectionChanged+=(_,_)=>Invalidate();op.SelectionChanged+=(_,_)=>Invalidate();
        a.TextChanged+=(_,_)=>Invalidate();b.TextChanged+=(_,_)=>Invalidate();
        not.IsCheckedChanged+=(_,_)=>Invalidate();cs.IsCheckedChanged+=(_,_)=>Invalidate();
        return new(row,()=>new ComicRule{Field=(string)field.SelectedItem!,Operator=(string)op.SelectedItem!,Value=a.Text??"",Value2=b.Text??"",CustomValueName=(string?)field.SelectedItem=="CustomValue"?custom.Text:null,MissingNumericAsMinusOne=(string?)field.SelectedItem==rule.Field&&rule.MissingNumericAsMinusOne,Negate=not.IsChecked==true,IgnoreCase=cs.IsChecked!=true});
    }
    private void AddAction(MetadataAction action)
    {
        if(loadedProfile!=null)throw new InvalidOperationException("Imported profile structure is read-only. Choose New preset to edit native rules.");
        var field=new ComboBox{ItemsSource=MetadataFields.All,SelectedItem=action.Field};
        var op=new ComboBox{ItemsSource=MetadataAction.Operations,SelectedItem=action.Operation};
        var a=new TextBox{Text=action.Value,Watermark="Value / search"};
        var b=new TextBox{Text=action.Replacement,Watermark="Replacement"};
        var remove=new Button{Content="Remove"};
        var row=MakeRow(field,op,a,b,remove);
        var entry=(field,op,a,b,row);actionRows.Add(entry);actions.Children.Add(row);
        field.SelectionChanged+=(_,_)=>Invalidate();op.SelectionChanged+=(_,_)=>Invalidate();
        a.TextChanged+=(_,_)=>Invalidate();b.TextChanged+=(_,_)=>Invalidate();
        remove.Click+=(_,_)=>{actionRows.Remove(entry);actions.Children.Remove(row);Invalidate();};Invalidate();
    }
    private DataRuleSet ReadRules()
    {
        if(loadedProfile!=null){loadedProfile.Validate();return loadedProfile;}
        var result=new DataRuleSet{Name=string.IsNullOrWhiteSpace(name.Text)?"Untitled preset":name.Text,MatchAny=matchAny.IsChecked==true};
        foreach(var r in conditionRows)result.Conditions.Add(r.Read());
        foreach(var r in actionRows)result.Actions.Add(new MetadataAction{Field=(string)r.Field.SelectedItem!,Operation=(string)r.Op.SelectedItem!,Value=r.A.Text??"",Replacement=r.B.Text??""});
        result.Validate();return result;
    }
    private async Task EditHierarchy()
    {
        var current=ReadRules();
        var editor=new DataHierarchyWindow(current);
        var edited=await editor.ShowDialog<DataRuleSet?>(this);
        if(edited==null)return;
        edited.Name+=" (edited)";edited.Validate();
        library.DataRules.Add(edited);
        try{saveLibrary();}catch{library.DataRules.Remove(edited);throw;}
        ReloadPresets(edited);Load(edited);status.Text="Edited profile copy saved. Generate a new preview.";
    }
    private async Task EditFullProfile()
    {
        var current=ReadRules();
        var editor=new TextBox{Text=DataPresetExchange.EditableJson(current),AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.NoWrap,FontFamily=FontFamily.Parse("monospace")};
        var dialog=new Window{Title="Edit full Data Manager profile",Width=1000,Height=750,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var message=new TextBlock{Text="Advanced structured editor: change nested Steps, Conditions and Actions. Validation runs before saving an edited copy. The original preset and comic metadata remain untouched.",TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(message,Dock.Top);dock.Children.Add(message);
        var save=new Button{Content="Validate and save as new preset"};
        DockPanel.SetDock(save,Dock.Bottom);dock.Children.Add(save);dock.Children.Add(editor);
        DataRuleSet? edited=null;
        save.Click+=(_,_)=>{
            try{edited=DataPresetExchange.ParseEdited(editor.Text??"");dialog.Close(true);}
            catch(Exception ex){message.Text=ex.Message;}
        };
        dialog.Content=dock;
        if(!await dialog.ShowDialog<bool>(this)||edited==null)return;
        edited.Name+=" (edited)";
        library.DataRules.Add(edited);
        try{saveLibrary();}catch{library.DataRules.Remove(edited);throw;}
        ReloadPresets(edited);Load(edited);status.Text="Edited copy saved. Review a fresh preview before applying.";
    }
    private async Task ImportLegacy()
    {
        var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Import original Data Manager XML or text profile",AllowMultiple=false,FileTypeFilter=new[]{new FilePickerFileType("Original Data Manager profile"){Patterns=new[]{"*.dat","*.xml"}}}});
        if(files.Count==0)return;
        string path=files[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
        var profile=await Task.Run(()=>LegacyDataManagerImport.Import(path));
        library.DataRules.Add(profile);
        try{saveLibrary();}catch{library.DataRules.Remove(profile);throw;}
        ReloadPresets(profile);Load(profile);
        status.Text="Imported full supported profile. No metadata has been changed. Generate and review a preview.";
    }
    private async Task ImportPresets()
    {
        var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Import native Data Manager presets",AllowMultiple=false,FileTypeFilter=new[]{new FilePickerFileType("Data Manager presets"){Patterns=new[]{"*.json"}}}});
        if(files.Count==0)return;
        string path=files[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
        var imported=await Task.Run(()=>DataPresetExchange.Import(path));
        library.DataRules.AddRange(imported);
        try{saveLibrary();}catch{foreach(var rule in imported)library.DataRules.Remove(rule);throw;}
        ReloadPresets(imported.FirstOrDefault());
        status.Text=$"Imported {imported.Count} new presets. Existing presets retained.";
    }
    private async Task ExportPresets()
    {
        var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{Title="Export all saved Data Manager presets",SuggestedFileName="data-manager-presets.json",DefaultExtension="json",FileTypeChoices=new[]{new FilePickerFileType("Data Manager presets"){Patterns=new[]{"*.json"}}}});
        if(file==null)return;
        string path=file.TryGetLocalPath()??throw new IOException("Choose a local file.");
        DataPresetExchange.Export(path,library.DataRules);
        status.Text="Exported saved presets.";
    }
    private Task SavePreset()
    {
        if(loadedProfile!=null)throw new InvalidOperationException("Imported profile structure is read-only; it is already saved.");
        var rule=ReadRules();
        if(string.IsNullOrWhiteSpace(name.Text))throw new ArgumentException("Enter a preset name.");
        var before=library.DataRules.ToList();
        if(presets.SelectedItem is DataRuleSet old){rule.Id=old.Id;library.DataRules.Remove(old);}
        library.DataRules.Add(rule);
        try{saveLibrary();}catch{library.DataRules=before;throw;}
        ReloadPresets(rule);status.Text="Preset saved.";return Task.CompletedTask;
    }
    private Task DeletePreset()
    {
        if(presets.SelectedItem is not DataRuleSet rule)throw new InvalidOperationException("Select a preset.");
        var before=library.DataRules.ToList();library.DataRules.Remove(rule);
        try{saveLibrary();}catch{library.DataRules=before;throw;}
        ReloadPresets(null);Load(null);status.Text="Preset deleted.";return Task.CompletedTask;
    }
    private async Task BuildPreview()
    {
        var rule=ReadRules();busy=true;changed=true;plan=[];preview.ItemsSource=null;cancellation=new();
        foreach(var button in buttons)button.IsEnabled=false;
        conditions.IsEnabled=false;actions.IsEnabled=false;name.IsEnabled=false;matchAny.IsEnabled=false;presets.IsEnabled=false;
        try{
            plan=await Task.Run(()=>DataManager.Preview(books,rule,cancellation.Token),cancellation.Token);
            changed=false;
            preview.ItemsSource=plan.SelectMany(p=>p.Error!=null?new[]{p.Path+": "+p.Error}:p.Changes.Select(c=>Path.GetFileName(p.Path)+" | "+c.Field+": "+(c.Before??"(empty)")+" → "+(c.After??"(clear)"))).ToArray();
            status.Text=$"{plan.Count(p=>p.Error==null)} comics with changes; {plan.Count(p=>p.Error!=null)} errors. Review before applying."+(rule.LegacyPreferences?.StopAfterFirstError==true&&plan.Any(p=>p.Error!=null)?" Preview stopped at the first error; later records were not processed.":"");
        }finally{
            busy=false;cancellation.Dispose();cancellation=null;
            foreach(var button in buttons)button.IsEnabled=true;
            conditions.IsEnabled=true;actions.IsEnabled=true;name.IsEnabled=loadedProfile==null;matchAny.IsEnabled=loadedProfile==null;presets.IsEnabled=true;
        }
    }
    internal async Task SmokeCheck()
    {
        Load(new DataRuleSet{Name="Smoke preset",Conditions=new(){new ComicRule{Children=new(){new ComicRule{Field="Series",Operator="Equals",Value="Fixture",IgnoreCase=false},new ComicRule{Field="Publisher",Operator="Equals",Value="Not the publisher"}},MatchAny=true}},Actions=new(){new MetadataAction{Field="Publisher",Operation="Set",Value="Test Publisher"}}});
        await BuildPreview();
        if(plan.Count!=books.Length||plan.Any(p=>p.Error!=null))throw new InvalidOperationException("Data Manager preview failed.");
        await Apply();
        if(books.Any(b=>b.Publisher!="Test Publisher"))throw new InvalidOperationException("Data Manager apply failed.");
        await Undo();
        if(books.Any(b=>b.Publisher!="Original"))throw new InvalidOperationException("Data Manager undo failed.");
        var hierarchySource=new DataRuleSet{Name="Parent",Steps=new(){new DataRuleSet{Name="Child",Actions=new(){new MetadataAction{Field="Publisher",Value="Original fixture"}}}}};
        var hierarchy=new DataHierarchyWindow(hierarchySource);
        Exception? failure=null;
        hierarchy.Opened+=(_,_)=>Avalonia.Threading.Dispatcher.UIThread.Post(()=>{
            try{hierarchy.Close(hierarchy.SmokeCheck());}
            catch(Exception ex){failure=ex;hierarchy.Close(null);}
        });
        var edited=await hierarchy.ShowDialog<DataRuleSet?>(this);
        if(failure!=null)throw failure;
        if(edited==null||hierarchySource.Steps[0].Actions[0].Value!="Original fixture"||DataManager.Preview(books,edited).Single().Changes.Count!=2)
            throw new InvalidOperationException("Graphical hierarchy edit or detached copy failed.");
        Console.WriteLine("Data Manager preview, apply, undo and graphical hierarchy edit succeeded.");
    }
    private async Task ExportPreview()
    {
        if(changed||plan.Count==0)throw new InvalidOperationException("Generate a preview first.");
        var snapshot=plan.ToArray();
        var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{Title="Export Data Manager preview",SuggestedFileName="data-manager-preview.csv",DefaultExtension="csv",FileTypeChoices=new[]{new FilePickerFileType("CSV"){Patterns=new[]{"*.csv"}}}});
        if(file==null)return;
        string path=file.TryGetLocalPath()??throw new IOException("Choose a local file.");
        await Task.Run(()=>DataManager.ExportPreviewCsv(path,snapshot));
        status.Text="Preview report exported. No metadata changed.";
    }
    private Task Apply()
    {
        if(changed||plan.Count==0)throw new InvalidOperationException("Generate and review a preview first.");
        var result=DataManager.CommitBatch(library,plan,saveLibrary);
        plan=[];changed=true;preview.ItemsSource=null;
        status.Text=$"{result.Updated} updated; {result.Skipped} invalid or stale plans skipped. Use Undo last batch to restore.";
        return Task.CompletedTask;
    }
    private Task Undo()
    {
        if(library.LastDataEdits.Count==0)throw new InvalidOperationException("No Data Manager batch to undo.");
        var result=DataManager.UndoBatch(library,saveLibrary);
        Invalidate();status.Text=$"{result.Updated} restored; {result.Skipped} changed or missing records were left untouched.";
        return Task.CompletedTask;
    }
}
