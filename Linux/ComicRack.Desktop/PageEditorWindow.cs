using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

internal sealed class PageEditorWindow : Window
{
    private readonly string path;
    private readonly IReadOnlyList<ComicPage> pages;
    private readonly Dictionary<int,PageMetadata> original;
    private readonly Dictionary<int,PageMetadata> changes=new();
    private readonly ListBox list=new(){MinWidth=250};
    private readonly Image preview=new(){Stretch=Stretch.Uniform,MaxHeight=470};
    private readonly ComboBox type=new(){ItemsSource=ComicInfoDocument.PageTypes};
    private readonly TextBox bookmark=new(){Watermark="Optional bookmark label"};
    private readonly CheckBox doublePage=new(){Content="Double-page image"};
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    private CancellationTokenSource? pending;
    private bool closed;
    public PageEditorWindow(string path,IReadOnlyList<ComicPage> pages,IEnumerable<PageMetadata> metadata)
    {
        this.path=path;this.pages=pages;original=metadata.ToDictionary(p=>p.Image);
        Title="Edit comic page information";Width=950;Height=780;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("300,*"),Margin=new Thickness(12)};
        list.ItemsSource=pages.Select((p,i)=>$"{i+1}: {p.Name}").ToArray();
        grid.Children.Add(list);
        var form=new StackPanel{Spacing=8,Margin=new Thickness(12,0,0,0)};
        form.Children.Add(new TextBlock{Text="Page numbering follows natural archive image order. Image files are not changed. Save creates a backup.",TextWrapping=TextWrapping.Wrap});
        form.Children.Add(preview);form.Children.Add(type);form.Children.Add(bookmark);form.Children.Add(doublePage);
        var stage=new Button{Content="Stage selected page attributes"};stage.Click+=(_,_)=>Stage();form.Children.Add(stage);
        var save=new Button{Content="Save staged page information"};save.Click+=(_,_)=>Close(changes.Values.ToArray());form.Children.Add(save);
        form.Children.Add(status);
        var scroll=new ScrollViewer{Content=form};Grid.SetColumn(scroll,1);grid.Children.Add(scroll);Content=grid;
        list.SelectionChanged+=async(_,_)=>await SelectPage();
        Opened+=(_,_)=>{if(pages.Count>0)list.SelectedIndex=0;};
        Closed+=(_,_)=>{closed=true;pending?.Cancel();ClearPreview();};
    }
    private void ClearPreview(){var old=preview.Source as IDisposable;preview.Source=null;old?.Dispose();}
    private void Stage()
    {
        int index=list.SelectedIndex;
        if(index<0||type.SelectedItem is not string value)return;
        changes[index]=new(index,value,bookmark.Text??"",doublePage.IsChecked==true);
        status.Text=$"{changes.Count} page(s) staged. Save to write changes.";
    }
    private async Task SelectPage()
    {
        pending?.Cancel();ClearPreview();int index=list.SelectedIndex;
        if(index<0||index>=pages.Count)return;
        var meta=changes.GetValueOrDefault(index)??original.GetValueOrDefault(index)??new(index,index==0?"FrontCover":"Story","",false);
        type.SelectedItem=ComicInfoDocument.PageTypes.Contains(meta.Type)?meta.Type:null;
        bookmark.Text=meta.Bookmark;doublePage.IsChecked=meta.DoublePage;
        var request=new CancellationTokenSource();pending=request;
        try{
            var bytes=await Task.Run(()=>ComicArchive.ReadPage(path,pages[index],request.Token),request.Token);
            if(closed||request.IsCancellationRequested)return;
            using var stream=new MemoryStream(bytes);preview.Source=Bitmap.DecodeToWidth(stream,480);
        }catch(OperationCanceledException){}
        catch(Exception ex){if(!closed&&!request.IsCancellationRequested)status.Text="Preview unavailable: "+ex.Message;}
        finally{if(ReferenceEquals(pending,request))pending=null;request.Dispose();}
    }
}
