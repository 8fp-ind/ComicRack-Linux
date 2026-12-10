using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

/// <summary>Paginated cover and series-stack browser; only the current page loads covers.</summary>
internal sealed class CoverBrowserWindow : Window
{
    private const int PerPage=36;
    private readonly LibraryBook[] books;
    private readonly ScriptCommand? overlay;
    private readonly ComboBox mode=new(){ItemsSource=new[]{"Individual covers","Series stacks"},SelectedIndex=0};
    private readonly WrapPanel tiles=new(){Orientation=Orientation.Horizontal};
    private readonly TextBlock caption=new(){VerticalAlignment=VerticalAlignment.Center};
    private readonly ScrollViewer scroll;
    private readonly SemaphoreSlim workers=new(3);
    private CancellationTokenSource? current;
    private IReadOnlyList<BrowserGroup> groups=[];
    private int page;
    private Task pending=Task.CompletedTask;
    private bool closed;
    public CoverBrowserWindow(IEnumerable<LibraryBook> source,ScriptCommand? overlay=null)
    {
        books=source.ToArray();this.overlay=overlay;
        Title=overlay==null?"Cover browser":"Cover browser — "+overlay.Name;Width=1100;Height=780;MinWidth=600;MinHeight=400;
        var bar=new WrapPanel{Orientation=Orientation.Horizontal};
        bar.Children.Add(mode);
        Button Button(string title,Action action){var b=new Button{Content=title,Margin=new Thickness(4)};b.Click+=(_,_)=>action();return b;}
        bar.Children.Add(Button("Previous",()=>{if(page>0){page--;Render();}}));
        bar.Children.Add(Button("Next",()=>{if((page+1)*PerPage<groups.Count){page++;Render();}}));
        bar.Children.Add(caption);
        scroll=new ScrollViewer{Content=tiles,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
        var root=new DockPanel{Margin=new Thickness(12)};
        DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);root.Children.Add(scroll);Content=root;
        mode.SelectionChanged+=(_,_)=>{if(!closed){page=0;Rebuild();}};
        Opened+=(_,_)=>Rebuild();
        Closed+=(_,_)=>{closed=true;CancelPage();};
    }
    private void Rebuild()
    {
        groups=BrowserGroups.Create(books,mode.SelectedIndex==1);
        Render();
    }
    private void CancelPage()
    {
        current?.Cancel();
        current?.Dispose();current=null;
        foreach(var button in tiles.Children.OfType<Button>())
            if(button.Content is StackPanel stack)
                foreach(var image in stack.Children.OfType<Image>())
                {var old=image.Source as IDisposable;image.Source=null;old?.Dispose();}
        tiles.Children.Clear();
    }
    private void Render()
    {
        CancelPage();if(closed)return;
        current=new CancellationTokenSource();var token=current.Token;
        var visible=groups.Skip(page*PerPage).Take(PerPage).ToArray();
        caption.Text=groups.Count==0?"No matching comics":$"{page*PerPage+1}–{page*PerPage+visible.Length} of {groups.Count:N0}";
        scroll.Offset=new Vector(0,0);
        var tasks=new List<Task>();
        var coverImages=new List<(LibraryBook Book,Image Image)>();
        foreach(var group in visible)
        {
            var image=new Image{Height=174,Width=120,Stretch=Stretch.Uniform};
            var title=new TextBlock{Text=group.Label,TextWrapping=TextWrapping.Wrap,MaxHeight=52,Width=130};
            var stack=new StackPanel{Width=140,Spacing=4};
            stack.Children.Add(image);stack.Children.Add(title);
            var button=new Button{Content=stack,Margin=new Thickness(4),Padding=new Thickness(5)};
            ToolTip.SetTip(button,group.Label+" — select "+group.Books.Count+" comic(s) in library");
            button.Click+=(_,_)=>Close(group);
            tiles.Children.Add(button);
            if(overlay==null)tasks.Add(LoadCover(group.Cover,image,token));
            else coverImages.Add((group.Cover,image));
        }
        pending=overlay==null?Task.WhenAll(tasks):LoadOverlays(coverImages,mode.SelectedIndex==1,token);
    }
    internal async Task SmokeCheck()
    {
        int CountLoaded()=>tiles.Children.OfType<Button>()
            .SelectMany(b=>((StackPanel)b.Content!).Children.OfType<Image>()).Count(i=>i.Source!=null);
        await pending;
        if(tiles.Children.Count!=2||CountLoaded()!=2)throw new InvalidOperationException("Individual cover loading failed.");
        if(overlay!=null&&caption.Text?.StartsWith("Overlay failed:")==true)throw new InvalidOperationException(caption.Text);
        mode.SelectedIndex=1;
        await pending;
        if(tiles.Children.Count!=1||CountLoaded()!=1)throw new InvalidOperationException("Series stack cover loading failed.");
        if(overlay!=null&&caption.Text?.StartsWith("Overlay failed:")==true)throw new InvalidOperationException(caption.Text);
        Console.WriteLine("Cover grid and series stack thumbnails loaded successfully.");
    }
    private async Task LoadOverlays(List<(LibraryBook Book,Image Image)> targets,bool stacked,CancellationToken token)
    {
        if(targets.Count==0||overlay==null)return;
        try{
            var request=ScriptPlans.Snapshot(overlay,targets.Select(t=>t.Book)) with{OverlayWidth=160,OverlayHeight=240,OverlayFlags=stacked?1:0};
            var rows=(await ScriptWorker.RunOverlayAsync(request,token)).ToDictionary(r=>r.BookId);
            if(closed||token.IsCancellationRequested)return;
            await Task.WhenAll(targets.Select(async target=>{
                await workers.WaitAsync(token);
                try{
                    byte[] bytes=await Task.Run(()=>{
                        var cover=CoverCache.Shared.Load(target.Book.Path,160,token);
                        return PluginVisualRenderer.Overlay(cover,rows[target.Book.Id].Marks,160,240);
                    },token);
                    if(closed||token.IsCancellationRequested)return;
                    using var stream=new MemoryStream(bytes);target.Image.Source=new Bitmap(stream);
                }finally{workers.Release();}
            }));
        }catch(OperationCanceledException){}
        catch(Exception ex){
            if(closed||token.IsCancellationRequested)return;
            caption.Text="Overlay failed: "+ex.Message;
            await Task.WhenAll(targets.Select(t=>t.Image.Source==null?LoadCover(t.Book,t.Image,token):Task.CompletedTask));
        }
    }
    private async Task LoadCover(LibraryBook book,Image image,CancellationToken token)
    {
        try{
            await workers.WaitAsync(token);
            try{
                byte[]? bytes=await Task.Run(()=>CoverCache.Shared.Load(book.Path,160,token),token);
                if(token.IsCancellationRequested||closed||bytes==null)return;
                using var stream=new MemoryStream(bytes);
                image.Source=Bitmap.DecodeToWidth(stream,160);
            }finally{workers.Release();}
        }catch(OperationCanceledException){}
        catch(Exception){/* Unreadable covers leave a placeholder and do not stop browsing. */}
    }
}
