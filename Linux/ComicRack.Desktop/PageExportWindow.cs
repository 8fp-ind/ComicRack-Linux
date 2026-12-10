using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

internal sealed record PageExportRequest(int[] Order,bool SingleImage);

internal sealed class PageExportWindow : Window
{
    private readonly string source;
    private readonly IReadOnlyList<ComicPage> pages;
    private readonly List<int> order;
    private readonly ListBox list=new(){MinWidth=270};
    private readonly Image preview=new(){Stretch=Stretch.Uniform,MaxHeight=460};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private CancellationTokenSource? pending;
    private bool closed;
    public PageExportWindow(string source,IReadOnlyList<ComicPage> pages)
    {
        this.source=source;this.pages=pages;order=Enumerable.Range(0,pages.Count).ToList();
        Title="Reorder and export comic pages";Width=1000;Height=720;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("340,*"),Margin=new Thickness(12)};
        grid.Children.Add(list);
        var panel=new StackPanel{Spacing=8,Margin=new Thickness(12,0,0,0)};
        panel.Children.Add(new TextBlock{Text="Reorder or omit pages in a NEW CBZ. Original comic stays unchanged. Only selected page images and remapped ComicInfo metadata are included.",TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(preview);
        var buttons=new WrapPanel{Orientation=Orientation.Horizontal};
        void Button(string title,Action action){var b=new Button{Content=title,Margin=new Thickness(3)};b.Click+=(_,_)=>action();buttons.Children.Add(b);}
        Button("Move up",()=>Move(-1));Button("Move down",()=>Move(1));
        Button("Omit page",()=>{if(list.SelectedIndex<0||order.Count<=1)return;int index=list.SelectedIndex;order.RemoveAt(index);Refresh(Math.Min(index,order.Count-1));});
        Button("Reset order",()=>{order.Clear();order.AddRange(Enumerable.Range(0,pages.Count));Refresh(0);});
        panel.Children.Add(buttons);
        var export=new Button{Content="Export ordered pages as new CBZ"};
        export.Click+=(_,_)=>{if(order.Count>0)Close(new PageExportRequest(order.ToArray(),false));};
        panel.Children.Add(export);
        var single=new Button{Content="Export highlighted image"};
        single.Click+=(_,_)=>{if(list.SelectedIndex>=0)Close(new PageExportRequest(new[]{order[list.SelectedIndex]},true));};
        panel.Children.Add(single);panel.Children.Add(status);
        var scroll=new ScrollViewer{Content=panel};Grid.SetColumn(scroll,1);grid.Children.Add(scroll);Content=grid;
        list.SelectionChanged+=async(_,_)=>await Preview();
        Opened+=(_,_)=>Refresh(0);
        Closed+=(_,_)=>{closed=true;pending?.Cancel();Clear();};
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
    private void Clear(){var old=preview.Source as IDisposable;preview.Source=null;old?.Dispose();}
    private async Task Preview()
    {
        pending?.Cancel();Clear();
        int i=list.SelectedIndex;
        if(i<0||i>=order.Count)return;
        var page=pages[order[i]];
        var request=new CancellationTokenSource();pending=request;
        try{
            var bytes=await Task.Run(()=>ComicArchive.ReadPage(source,page,request.Token),request.Token);
            if(closed||request.IsCancellationRequested)return;
            using var stream=new MemoryStream(bytes);preview.Source=Bitmap.DecodeToWidth(stream,480);
        }catch(OperationCanceledException){}
        catch(Exception ex){if(!closed&&!request.IsCancellationRequested)status.Text="Preview unavailable: "+ex.Message;}
        finally{if(ReferenceEquals(pending,request))pending=null;request.Dispose();}
    }
}
