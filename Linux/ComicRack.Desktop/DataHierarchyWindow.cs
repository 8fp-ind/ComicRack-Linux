using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

// Edit a detached clone. Nothing is persisted until the owner accepts the validated result.
internal sealed class DataHierarchyWindow : Window
{
    private readonly DataRuleSet root;
    private sealed record Node(DataRuleSet Rule,DataRuleSet? Parent,int Depth){
        public override string ToString()=>new string(' ',Depth*3)+Rule.Name+$" ({Rule.Conditions.Count} rules, {Rule.Actions.Count} actions)";
    }
    private readonly ListBox nodes=new(){MinWidth=230};
    private readonly StackPanel detail=new(){Spacing=8,Margin=new Thickness(12)};
    private readonly TextBlock note=new(){TextWrapping=TextWrapping.Wrap};
    public DataHierarchyWindow(DataRuleSet original)
    {
        root=DataPresetExchange.ParseEdited(DataPresetExchange.EditableJson(original));
        Title="Data Manager — profile hierarchy";Width=1100;Height=760;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var dock=new DockPanel{Margin=new Thickness(12)};
        note.Text="Select a group or rule set, then edit conditions and actions. Save creates a separate preset; the original stays unchanged.";
        DockPanel.SetDock(note,Dock.Top);dock.Children.Add(note);
        var footer=new WrapPanel();
        Add(footer,"Save edited copy",()=>{root.Validate();Close(root);return Task.CompletedTask;});
        Add(footer,"Cancel",()=>{Close(null);return Task.CompletedTask;});
        DockPanel.SetDock(footer,Dock.Bottom);dock.Children.Add(footer);
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("270,*")};
        var sidebar=new DockPanel();
        var bar=new WrapPanel();
        Add(bar,"Add child",()=>{if(nodes.SelectedItem is Node n){if(n.Depth>=15)throw new ArgumentException("Nesting limit reached.");n.Rule.Steps??=new();var child=new DataRuleSet{Name="New rule set",Actions=new(){new MetadataAction()}};n.Rule.Steps.Add(child);Reload(child);}return Task.CompletedTask;});
        Add(bar,"Remove",()=>{if(nodes.SelectedItem is Node n&&n.Parent!=null){n.Parent.Steps!.Remove(n.Rule);Reload(n.Parent);}return Task.CompletedTask;});
        Add(bar,"Up",()=>{Move(-1);return Task.CompletedTask;});Add(bar,"Down",()=>{Move(1);return Task.CompletedTask;});
        DockPanel.SetDock(bar,Dock.Bottom);sidebar.Children.Add(bar);sidebar.Children.Add(nodes);grid.Children.Add(sidebar);
        var scroll=new ScrollViewer{Content=detail};Grid.SetColumn(scroll,1);grid.Children.Add(scroll);dock.Children.Add(grid);Content=dock;
        nodes.SelectionChanged+=(_,_)=>ShowNode();Reload(root);
    }
    internal DataRuleSet SmokeCheck()
    {
        var original=root.Steps?.FirstOrDefault()??throw new InvalidOperationException("Expected a child rule.");
        Reload(original);
        if(nodes.SelectedItem is not Node selected||!ReferenceEquals(selected.Rule,original)||detail.Children.Count==0)
            throw new InvalidOperationException("Hierarchy did not render child details.");
        original.Actions.Single().Value="Edited fixture";
        var sibling=new DataRuleSet{Name="Second",Actions=new(){new MetadataAction{Field="Title",Value="Second title"}}};
        root.Steps!.Add(sibling);Reload(sibling);Move(-1);
        if(root.Steps[0]!=sibling)throw new InvalidOperationException("Hierarchy reorder failed.");
        root.Validate();return root;
    }
    private void Add(Panel panel,string text,Func<Task> action){
        var button=new Button{Content=text,Margin=new Thickness(3)};panel.Children.Add(button);
        button.Click+=async(_,_)=>{try{await action();}catch(Exception ex){note.Text=ex.Message;}};
    }
    private void Reload(DataRuleSet selected){
        var list=new List<Node>();
        void Walk(DataRuleSet n,DataRuleSet? parent,int depth){list.Add(new(n,parent,depth));foreach(var child in n.Steps??[])Walk(child,n,depth+1);}
        Walk(root,null,0);nodes.ItemsSource=list;nodes.SelectedItem=list.FirstOrDefault(n=>ReferenceEquals(n.Rule,selected));
    }
    private void Move(int delta){
        if(nodes.SelectedItem is not Node n||n.Parent?.Steps is not List<DataRuleSet> siblings)return;
        int i=siblings.IndexOf(n.Rule),j=i+delta;if(j<0||j>=siblings.Count)return;
        (siblings[i],siblings[j])=(siblings[j],siblings[i]);Reload(n.Rule);
    }
    private void ShowNode(){
        detail.Children.Clear();if(nodes.SelectedItem is not Node n)return;
        var rule=n.Rule;
        var name=new TextBox{Text=rule.Name};name.TextChanged+=(_,_)=>rule.Name=name.Text??"";
        var any=new CheckBox{Content="Match any condition (OR)",IsChecked=rule.MatchAny};any.IsCheckedChanged+=(_,_)=>rule.MatchAny=any.IsChecked==true;
        detail.Children.Add(new TextBlock{Text="Rule set name"});detail.Children.Add(name);detail.Children.Add(any);
        if(n.Parent==null){
            var sort=new CheckBox{Content="Sort legacy list metadata",IsChecked=root.LegacyPreferences?.SortLists==true};
            var ignore=new CheckBox{Content="Ignore case in legacy Replace",IsChecked=root.LegacyPreferences?.IgnoreCaseForReplace==true};
            var stop=new CheckBox{Content="Stop preview after first error",IsChecked=root.LegacyPreferences?.StopAfterFirstError==true};
            void Preferences()=>root.LegacyPreferences=new(sort.IsChecked==true,ignore.IsChecked==true,stop.IsChecked==true);
            sort.IsCheckedChanged+=(_,_)=>Preferences();ignore.IsCheckedChanged+=(_,_)=>Preferences();stop.IsCheckedChanged+=(_,_)=>Preferences();
            detail.Children.Add(sort);detail.Children.Add(ignore);detail.Children.Add(stop);
            Add(detail,"Import original user.ini preferences",async()=>{
                var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Choose original Data Manager user.ini",AllowMultiple=false,FileTypeFilter=new[]{new FilePickerFileType("INI settings"){Patterns=new[]{"*.ini"}}}});
                if(files.Count==0)return;
                string path=files[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
                root.LegacyPreferences=LegacyDataManagerImport.ImportPreferences(path);ShowNode();
            });
        }
        detail.Children.Add(new TextBlock{Text="Conditions",FontWeight=FontWeight.SemiBold});
        foreach(var condition in rule.Conditions.ToArray())ConditionRow(rule.Conditions,condition,detail,0);
        Add(detail,"Add condition",()=>{rule.Conditions.Add(new ComicRule());ShowNode();return Task.CompletedTask;});
        Add(detail,"Add condition group",()=>{rule.Conditions.Add(new ComicRule{Children=new(){new ComicRule()}});ShowNode();return Task.CompletedTask;});
        detail.Children.Add(new TextBlock{Text="Actions (in order)",FontWeight=FontWeight.SemiBold});
        foreach(var action in rule.Actions.ToArray())ActionRow(rule.Actions,action);
        Add(detail,"Add action",()=>{rule.Actions.Add(new MetadataAction());ShowNode();return Task.CompletedTask;});
    }
    private void ConditionRow(List<ComicRule> parent,ComicRule condition,Panel panel,int depth){
        var group=new StackPanel{Spacing=4,Margin=new Thickness(depth*10,4,0,4)};panel.Children.Add(group);
        var row=new WrapPanel();
        if(condition.Children!=null){
            var any=new CheckBox{Content="OR group",IsChecked=condition.MatchAny};any.IsCheckedChanged+=(_,_)=>condition.MatchAny=any.IsChecked==true;row.Children.Add(any);
        }else{
            var legacy=new CheckBox{Content="Legacy",IsChecked=condition.LegacyModifier!=null};
            var field=new ComboBox{Width=150,ItemsSource=ComicRule.Fields.Concat(LegacyDataOperations.ReadOnlyFields).Distinct().ToArray(),SelectedItem=condition.Field};
            var op=new ComboBox{Width=150,ItemsSource=condition.LegacyModifier==null?ComicRule.Operators:LegacyDataOperations.ConditionModifiers,SelectedItem=condition.LegacyModifier??condition.Operator};
            var a=new TextBox{Width=200,Text=condition.Value,Watermark="Value"};
            var b=new TextBox{Width=110,Text=condition.Value2,Watermark="Upper bound"};
            var custom=new TextBox{Width=110,Text=condition.CustomValueName,Watermark="Custom field"};
            legacy.IsCheckedChanged+=(_,_)=>{condition.LegacyModifier=legacy.IsChecked==true?"Is":null;op.ItemsSource=legacy.IsChecked==true?LegacyDataOperations.ConditionModifiers:ComicRule.Operators;op.SelectedItem=condition.LegacyModifier??condition.Operator;};
            field.SelectionChanged+=(_,_)=>{if(field.SelectedItem is string f)condition.Field=f;};
            op.SelectionChanged+=(_,_)=>{if(op.SelectedItem is string s){if(legacy.IsChecked==true)condition.LegacyModifier=s;else condition.Operator=s;}};
            a.TextChanged+=(_,_)=>condition.Value=a.Text??"";b.TextChanged+=(_,_)=>condition.Value2=b.Text??"";
            custom.TextChanged+=(_,_)=>condition.CustomValueName=string.IsNullOrWhiteSpace(custom.Text)?null:custom.Text;
            var exact=new CheckBox{Content="Case",IsChecked=!condition.IgnoreCase};exact.IsCheckedChanged+=(_,_)=>condition.IgnoreCase=exact.IsChecked!=true;
            foreach(var control in new Control[]{legacy,field,op,a,b,custom,exact})row.Children.Add(control);
        }
        var negate=new CheckBox{Content="Not",IsChecked=condition.Negate};negate.IsCheckedChanged+=(_,_)=>condition.Negate=negate.IsChecked==true;row.Children.Add(negate);
        Add(row,"Remove",()=>{parent.Remove(condition);ShowNode();return Task.CompletedTask;});group.Children.Add(row);
        if(condition.Children!=null){
            foreach(var child in condition.Children.ToArray())ConditionRow(condition.Children,child,group,depth+1);
            Add(group,"Add nested condition",()=>{condition.Children.Add(new ComicRule());ShowNode();return Task.CompletedTask;});
            if(depth<14)Add(group,"Add nested group",()=>{condition.Children.Add(new ComicRule{Children=new(){new ComicRule()}});ShowNode();return Task.CompletedTask;});
        }
    }
    private void ActionRow(List<MetadataAction> parent,MetadataAction action){
        var row=new WrapPanel();detail.Children.Add(row);
        var legacy=new CheckBox{Content="Legacy",IsChecked=action.LegacyModifier!=null};
        var field=new ComboBox{Width=150,ItemsSource=MetadataFields.All,SelectedItem=action.Field};
        var op=new ComboBox{Width=150,ItemsSource=action.LegacyModifier==null?MetadataAction.Operations:LegacyDataOperations.ActionModifiers,SelectedItem=action.LegacyModifier??action.Operation};
        var a=new TextBox{Width=200,Text=action.Value,Watermark="Value"};
        var b=new TextBox{Width=150,Text=action.Replacement,Watermark="Replacement"};
        var custom=new TextBox{Width=110,Text=action.CustomValueName,Watermark="Custom field"};
        legacy.IsCheckedChanged+=(_,_)=>{action.LegacyModifier=legacy.IsChecked==true?"SetValue":null;op.ItemsSource=legacy.IsChecked==true?LegacyDataOperations.ActionModifiers:MetadataAction.Operations;op.SelectedItem=action.LegacyModifier??action.Operation;};
        field.SelectionChanged+=(_,_)=>{if(field.SelectedItem is string f)action.Field=f;};
        op.SelectionChanged+=(_,_)=>{if(op.SelectedItem is string s){if(legacy.IsChecked==true)action.LegacyModifier=s;else action.Operation=s;}};
        a.TextChanged+=(_,_)=>action.Value=a.Text??"";b.TextChanged+=(_,_)=>action.Replacement=b.Text??"";
        custom.TextChanged+=(_,_)=>action.CustomValueName=string.IsNullOrWhiteSpace(custom.Text)?null:custom.Text;
        foreach(var control in new Control[]{legacy,field,op,a,b,custom})row.Children.Add(control);
        void MoveAction(int delta){int i=parent.IndexOf(action),j=i+delta;if(j<0||j>=parent.Count)return;(parent[i],parent[j])=(parent[j],parent[i]);ShowNode();}
        Add(row,"Up",()=>{MoveAction(-1);return Task.CompletedTask;});Add(row,"Down",()=>{MoveAction(1);return Task.CompletedTask;});
        Add(row,"Remove",()=>{parent.Remove(action);ShowNode();return Task.CompletedTask;});
    }
}
