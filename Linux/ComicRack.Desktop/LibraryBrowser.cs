using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

public sealed partial class MainWindow
{
    private readonly ListBox shelf=new(){SelectionMode=SelectionMode.Multiple,
        ItemsPanel=new FuncTemplate<Panel?>(()=>new WrapPanel())};
    private readonly StackPanel pager=new(){Orientation=Orientation.Horizontal};
    private readonly TextBlock range=new(){VerticalAlignment=VerticalAlignment.Center};
    private readonly StackPanel welcome=new(){VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Spacing=10};
    private readonly TextBlock hint=new(){FontSize=19,FontWeight=FontWeight.SemiBold};
    private readonly ComboBox viewChoice=new(){ItemsSource=new[]{"Covers","Details"},SelectedIndex=0};
    private readonly SemaphoreSlim loaders=new(3);
    private Button previous=null!,next=null!,reset=null!;
    private int page;
    private bool syncing;
    private const int Batch=48;
    private LibraryBook[] Results=>list.ItemsSource as LibraryBook[]??[];

    private void SetupBrowser()
    {
        var bar=new WrapPanel{Margin=new Thickness(0,4)};
        bar.Children.Add(viewChoice);
        bar.Children.Add(ActionButton("Series stacks",BrowseCovers));
        previous=ActionButton("‹ Previous",()=>Turn(-1));
        next=ActionButton("Next ›",()=>Turn(1));
        pager.Children.Add(previous);pager.Children.Add(range);pager.Children.Add(next);
        bar.Children.Add(pager);
        DockPanel.SetDock(bar,Dock.Top);browserMain.Children.Insert(0,bar);
        var body=new Grid();
        body.Children.Add(list);body.Children.Add(shelf);
        welcome.Children.Add(hint);
        reset=ActionButton("Add folders…",()=>library.Books.Count==0?Scan():ClearAll());
        reset.HorizontalAlignment=HorizontalAlignment.Center;
        welcome.Children.Add(reset);body.Children.Add(welcome);
        browserMain.Children.Add(body);
        shelf.ItemTemplate=new FuncDataTemplate<LibraryBook>((b,_)=>Tile(b));
        shelf.DoubleTapped+=async(_,_)=>{if(shelf.SelectedItem!=null)await Guard(Read);};
        foreach(var box in new[]{shelf,list})
            box.KeyDown+=async(_,e)=>{if(e.Key==Key.Enter&&box.SelectedItem!=null){e.Handled=true;await Guard(Read);}};
        shelf.SelectionChanged+=(_,_)=>{
            if(syncing||!shelf.IsVisible)return;
            syncing=true;
            try{
                list.SelectedItems!.Clear();
                foreach(var b in shelf.SelectedItems!)list.SelectedItems.Add(b);
            }finally{syncing=false;}
        };
        list.SelectionChanged+=(_,_)=>{
            if(!syncing&&!restoringSelection&&shelf.IsVisible)SyncShelf();
        };
        viewChoice.SelectionChanged+=(_,_)=>RenderBrowser();
    }
    private Task ClearAll(){savedLists.SelectedIndex=0;return ClearBrowserFilters();}
    private Task Turn(int delta){
        list.SelectedItems!.Clear();page+=delta;RenderBrowser();
        if(shelf.ItemCount>0)shelf.ScrollIntoView(0);
        return Task.CompletedTask;
    }
    private void SyncShelf(){
        syncing=true;
        try{
            shelf.SelectedItems!.Clear();
            foreach(var b in shelf.Items.OfType<LibraryBook>())
                if(list.SelectedItems!.Contains(b))shelf.SelectedItems.Add(b);
        }finally{syncing=false;}
    }
    private void RenderBrowser(){
        var books=Results;
        bool grid=viewChoice.SelectedIndex==0;
        var chosen=Selected();
        int index=chosen.Length==0?-1:Array.IndexOf(books,chosen[0]);
        if(index>=0)page=index/Batch;
        page=Math.Clamp(page,0,Math.Max(0,(books.Length-1)/Batch));
        int start=page*Batch;
        if(grid&&(chosen.Length>Batch||chosen.Any(b=>!books.Skip(start).Take(Batch).Contains(b)))){
            viewChoice.SelectedIndex=1;return;
        }
        list.IsVisible=columnHeader.IsVisible=!grid;
        shelf.IsVisible=grid;
        pager.IsVisible=grid&&books.Length>Batch;
        previous.IsEnabled=page>0;next.IsEnabled=start+Batch<books.Length;
        range.Text=$"  {start+1}–{Math.Min(start+Batch,books.Length)} of {books.Length:N0}  ";
        welcome.IsVisible=books.Length==0&&!loadFailed&&!lockFailed;
        hint.Text=library.Books.Count==0?"Start your comic library":"No matching comics";
        reset.Content=library.Books.Count==0?"Add folders…":"Show all comics";
        syncing=true;
        try{shelf.ItemsSource=grid?books.Skip(start).Take(Batch).ToArray():null;}
        finally{syncing=false;}
        if(grid)SyncShelf();
        if(index>=0)(grid?shelf:list).ScrollIntoView(chosen[0]);
    }
    private Control Tile(LibraryBook book){
        var stack=new StackPanel{Width=132,Spacing=4,Margin=new Thickness(2,6)};
        var frame=new Grid{Height=184,Background=Brush.Parse("#202D40")};
        frame.Children.Add(new TextBlock{Text="No cover",Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
        var art=new Image{Stretch=Stretch.Uniform};
        frame.Children.Add(art);stack.Children.Add(frame);
        string title=string.IsNullOrWhiteSpace(book.Series)?Path.GetFileNameWithoutExtension(book.Path):book.Series;
        if(!string.IsNullOrWhiteSpace(book.Number))title+="  #"+book.Number;
        stack.Children.Add(new TextBlock{Text=title,FontWeight=FontWeight.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
        stack.Children.Add(new TextBlock{Text=book.ScanError!=null?"File error":book.Read?"Read":book.ReadingPercentage>0?$"{book.ReadingPercentage}% read":"Unread",FontSize=12,Opacity=.78});
        ToolTip.SetTip(stack,title+"\n"+book.Title);
        CancellationTokenSource? request=null;
        art.AttachedToVisualTree+=async(_,_)=>{
            var source=request=new CancellationTokenSource();
            var token=source.Token;
            try{
                await loaders.WaitAsync(token);
                try{
                    var bytes=await Task.Run(()=>CoverCache.Shared.Load(book.Path,264,token),token);
                    if(!token.IsCancellationRequested&&bytes!=null)
                        art.Source=new Bitmap(new MemoryStream(bytes));
                }finally{loaders.Release();}
            }catch(Exception ex) when(ex is not OutOfMemoryException){/* Keep the fileless or unavailable cover placeholder. */}
            finally{if(request==source)request=null;source.Dispose();}
        };
        art.DetachedFromVisualTree+=(_,_)=>{request?.Cancel();var old=art.Source as IDisposable;art.Source=null;old?.Dispose();};
        return stack;
    }
}
