using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

internal sealed record PageExportRequest(int[] Order,bool SingleImage,Dictionary<int,PixelEdit> Edits);

internal sealed class PageExportWindow : Window
{
    private readonly string source;
    private readonly IReadOnlyList<ComicPage> pages;
    private readonly List<int> order;
    private readonly Dictionary<int,PixelEdit> edits=new();
    private readonly ComboBox rotation=new(){ItemsSource=new[]{0,90,180,270},SelectedIndex=0};
    private readonly TextBox[] margins=Enumerable.Range(0,4).Select(_=>new TextBox{Text="0",Width=70}).ToArray();
    private readonly ListBox list=new(){MinWidth=270};
    private readonly Image preview=new(){Stretch=Stretch.Uniform,MaxHeight=460};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private CancellationTokenSource? pending;
    private bool closed;
    private readonly HashSet<int> invalidEdits=new();
    public PageExportWindow(string source,IReadOnlyList<ComicPage> pages)
    {
        this.source=source;this.pages=pages;order=Enumerable.Range(0,pages.Count).ToList();
        Title="Edit and export comic pages";Width=1100;Height=840;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("340,*"),Margin=new Thickness(12)};
        grid.Children.Add(list);
        var panel=new StackPanel{Spacing=8,Margin=new Thickness(12,0,0,0)};
        panel.Children.Add(new TextBlock{Text="Reorder or omit pages in a NEW CBZ. Original comic stays unchanged. Only selected page images and remapped ComicInfo metadata are included. Crop margins are pixels measured from the original image before rotation. Edited pages become PNGs.",TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(preview);
        var buttons=new WrapPanel{Orientation=Orientation.Horizontal};
        void Button(string title,Action action){var b=new Button{Content=title,Margin=new Thickness(3)};b.Click+=(_,_)=>action();buttons.Children.Add(b);}
        Button("Move up",()=>Move(-1));Button("Move down",()=>Move(1));
        Button("Omit page",()=>{if(list.SelectedIndex<0||order.Count<=1)return;int index=list.SelectedIndex;order.RemoveAt(index);Refresh(Math.Min(index,order.Count-1));});
        Button("Reset order",()=>{order.Clear();order.AddRange(Enumerable.Range(0,pages.Count));Refresh(0);});
        panel.Children.Add(buttons);
        var geometry=new WrapPanel{Orientation=Orientation.Horizontal};
        geometry.Children.Add(new TextBlock{Text="Rotate clockwise",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4)});
        geometry.Children.Add(rotation);
        string[] labels=["Left","Top","Right","Bottom"];
        for(int i=0;i<4;i++){
            geometry.Children.Add(new TextBlock{Text=labels[i],VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4)});
            geometry.Children.Add(margins[i]);
        }
        panel.Children.Add(geometry);
        var stage=new Button{Content="Stage crop / rotation and preview"};
        stage.Click+=async(_,_)=>{
            if(list.SelectedIndex<0)return;
            if(margins.Any(m=>!int.TryParse(m.Text,out int n)||n<0)){status.Text="Crop margins must be nonnegative integer pixels.";return;}
            int[] values=margins.Select(m=>int.Parse(m.Text!)).ToArray();
            var edit=new PixelEdit((int)(rotation.SelectedItem??0),values[0],values[1],values[2],values[3]);
            int sourceIndex=order[list.SelectedIndex];
            if(edit.IsIdentity){edits.Remove(sourceIndex);invalidEdits.Remove(sourceIndex);}
            else{edits[sourceIndex]=edit;invalidEdits.Add(sourceIndex);}
            await Preview();
        };
        panel.Children.Add(stage);
        var clear=new Button{Content="Reset highlighted image edits"};
        clear.Click+=async(_,_)=>{
            if(list.SelectedIndex<0)return;
            edits.Remove(order[list.SelectedIndex]);invalidEdits.Remove(order[list.SelectedIndex]);LoadControls();await Preview();
        };
        panel.Children.Add(clear);
        var export=new Button{Content="Export ordered pages as new CBZ"};
        export.Click+=(_,_)=>{if(order.Any(invalidEdits.Contains)){status.Text="Fix or reset invalid or unverified staged image edits before exporting.";return;}if(order.Count>0)Close(new PageExportRequest(order.ToArray(),false,new(edits)));};
        panel.Children.Add(export);
        var single=new Button{Content="Export highlighted image"};
        single.Click+=(_,_)=>{if(list.SelectedIndex<0)return;
            if(invalidEdits.Contains(order[list.SelectedIndex])){status.Text="Fix or reset the staged edit before exporting.";return;}
            Close(new PageExportRequest(new[]{order[list.SelectedIndex]},true,new(edits)));};
        panel.Children.Add(single);panel.Children.Add(status);
        var scroll=new ScrollViewer{Content=panel};Grid.SetColumn(scroll,1);grid.Children.Add(scroll);Content=grid;
        list.SelectionChanged+=async(_,_)=>{LoadControls();await Preview();};
        Opened+=(_,_)=>Refresh(0);
        Closed+=(_,_)=>{closed=true;pending?.Cancel();Clear();};
    }
    internal async Task SmokeCheck()
    {
        for(int i=0;i<200&&pending!=null;i++)await Task.Delay(20);
        if(list.SelectedIndex!=0||preview.Source==null)throw new InvalidOperationException("Initial page preview failed.");
        edits[0]=new PixelEdit(90,1,0,1,0);invalidEdits.Add(0);
        LoadControls();await Preview();
        if(preview.Source==null||invalidEdits.Contains(0)||rotation.SelectedItem is not int degrees||degrees!=90||margins[0].Text!="1")
            throw new InvalidOperationException("Edited page preview or controls failed.");
        Move(1);
        for(int i=0;i<200&&pending!=null;i++)await Task.Delay(20);
        if(order[1]!=0||list.SelectedIndex!=1||!edits.ContainsKey(0))throw new InvalidOperationException("Page order lost staged image edit.");
        edits[0]=new PixelEdit(0,9999,0,0,0);invalidEdits.Add(0);
        await Preview();
        if(!invalidEdits.Contains(0)||preview.Source!=null)throw new InvalidOperationException("Invalid crop preview was accepted.");
        edits.Remove(0);invalidEdits.Remove(0);LoadControls();await Preview();
        if(preview.Source==null)throw new InvalidOperationException("Reset image preview failed.");
        Console.WriteLine("Page export dialog preview, staged edit, reorder and invalid crop handling passed.");
    }
    private void Refresh(int index)
    {
        list.ItemsSource=order.Select((p,i)=>$"{i+1}: {pages[p].Name} (source {p+1})").ToArray();
        list.SelectedIndex=index;
        status.Text=$"{order.Count} of {pages.Count} original pages included.";
    }
    private void Move(int delta)
    {
        int i=list.SelectedIndex,j=i+delta;
        if(i<0||j<0||j>=order.Count)return;
        (order[i],order[j])=(order[j],order[i]);Refresh(j);
    }
    private void LoadControls()
    {
        if(list.SelectedIndex<0||list.SelectedIndex>=order.Count)return;
        var edit=edits.GetValueOrDefault(order[list.SelectedIndex])??new PixelEdit(0,0,0,0,0);
        rotation.SelectedItem=edit.Rotation;
        int[] values=[edit.Left,edit.Top,edit.Right,edit.Bottom];
        for(int i=0;i<4;i++)margins[i].Text=values[i].ToString();
    }
    private void Clear(){var old=preview.Source as IDisposable;preview.Source=null;old?.Dispose();}
    private async Task Preview()
    {
        pending?.Cancel();Clear();
        int i=list.SelectedIndex;
        if(i<0||i>=order.Count)return;
        int sourceIndex=order[i];var page=pages[sourceIndex];
        var edit=edits.GetValueOrDefault(sourceIndex);
        var request=new CancellationTokenSource();pending=request;
        try{
            var bytes=await Task.Run(()=>{
                var original=ComicArchive.ReadPage(source,page,request.Token);
                return edit==null?original:PagePixels.Transform(original,edit).Bytes;
            },request.Token);
            if(closed||request.IsCancellationRequested)return;
            using var stream=new MemoryStream(bytes);preview.Source=Bitmap.DecodeToWidth(stream,480);
            invalidEdits.Remove(sourceIndex);
            status.Text=$"{order.Count} pages included; {edits.Count} staged pixel edit(s).";
        }catch(OperationCanceledException){}
        catch(Exception ex){if(!closed&&!request.IsCancellationRequested)status.Text="Preview unavailable: "+ex.Message;}
        finally{if(ReferenceEquals(pending,request))pending=null;request.Dispose();}
    }
}
