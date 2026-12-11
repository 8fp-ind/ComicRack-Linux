using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

public sealed class MainWindow : Window
{
    private readonly ListBox list = new() { SelectionMode = SelectionMode.Multiple,HorizontalContentAlignment=HorizontalAlignment.Stretch };
    private readonly ContentControl columnHeader=new();
    private readonly ComboBox classicMode=new(){ItemsSource=new[]{"Thumbnails","Details","Series stacks"},SelectedIndex=0,MinWidth=120};
    private readonly WrapPanel classicTiles=new(){Orientation=Orientation.Horizontal};
    private readonly DockPanel classicCoverPane=new();
    private readonly TextBlock classicPageLabel=new(){VerticalAlignment=VerticalAlignment.Center};
    private readonly Button classicPrevious=new(){Content="‹ Previous"};
    private readonly Button classicNext=new(){Content="Next ›"};
    private readonly SemaphoreSlim classicWorkers=new(3);
    private readonly List<(BrowserGroup Group,CheckBox Check,Image Image)> classicVisible=new();
    private readonly TextBlock classicSelection=new(){VerticalAlignment=VerticalAlignment.Center};
    private CancellationTokenSource? classicRequest;
    private Task classicPending=Task.CompletedTask;
    private IReadOnlyList<BrowserGroup> classicGroups=[];
    private int classicPage;
    private bool classicSync,classicClosed;
    private const int ClassicPageSize=48;
    private readonly ComboBox workspaceChoice=new(){MinWidth=150,PlaceholderText="Saved workspace"};
    private bool switchingWorkspace;
    private readonly TextBox search = new() { Watermark = "Search titles, creators, characters, tags…" };
    private readonly ListBox savedLists = new(){MinHeight=110};
    private readonly HashSet<Guid> collapsedFolders=new();
    private readonly Dictionary<Guid,int> listDepths=new();
    private readonly DispatcherTimer searchDelay=new(){Interval=TimeSpan.FromMilliseconds(220)};
    private bool restoringSelection;
    private bool detailsDeferred;
    private readonly ComboBox sort = new() { ItemsSource = new[] { "Series / issue", "Publisher", "Year", "Title", "File path", "Writer", "Genre", "Page count", "Issue number", "Volume", "Read progress", "File size" }, SelectedIndex = 0 };
    private readonly CheckBox descendingSort=new(){Content="Descending"};
    private readonly ComboBox seriesFilter = new();
    private readonly ComboBox publisherFilter = new();
    private readonly Image cover = new() { Height = 240, Stretch = Stretch.Uniform };
    private CancellationTokenSource? coverRequest;
    private bool rebuildingFacets;
    private readonly ComboBox filter = new() { ItemsSource = new[] { "All", "Unread", "Read", "Errors" }, SelectedIndex = 0 };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock details = new() { TextWrapping = TextWrapping.Wrap };
    private readonly string libraryPath;
    private LocalLibrary library = new();
    private CancellationTokenSource? active;
    private bool loadFailed;
    private LibrarySession? session;
    private bool lockFailed;
    private bool closingApproved,closingEvents;
    private string EventTrustPath=>Path.Combine(Path.GetDirectoryName(libraryPath)!,"plugin-event-approvals.json");

    public MainWindow(bool smoke = false,IEnumerable<string>? launchPaths=null)
    {
        Title = "ComicRack Linux — League of Comic Geeks · Classic interface";
        Width = 1200; Height = 800; MinWidth = 760; MinHeight = 450;
        var config = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(config)) config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        libraryPath = Path.Combine(config, "comicrack-linux-locg-prototype", "library.json");
        if (!smoke)
        {
            try{session=LibrarySession.Open(libraryPath);}
            catch(Exception ex){lockFailed=true;status.Text=ex.Message;}
            try { library = File.Exists(libraryPath) ? LibraryRecovery.ReadValidated(libraryPath) : new LocalLibrary(); }
            catch (Exception ex) { loadFailed = true; status.Text = "Library load failed; writes disabled: " + ex.Message; }
        }
        var menu = new Menu();
        MenuItem Item(string label,Func<Task> action)
        {
            var item=new MenuItem{Header=label};
            item.Click+=async(_,_)=>await Guard(action);
            return item;
        }
        void Group(string title,params MenuItem[] entries)=>menu.Items.Add(new MenuItem{Header=title,ItemsSource=entries});
        Group("_File",Item("Open comic file…",OpenComicFiles),Item("New fileless book series…",CreateFilelessSeries),Item("Link fileless comic…",LinkFilelessComic),Item("Export comic list to CSV…",ExportCsv),Item("Add library folders…",Scan),Item("Rescan library",()=>Rescan(false)),Item("Full rescan",()=>Rescan(true)),Item("Manage scan folders…",ManageScanFolders),
            Item("Import ComicRack database…",ImportDatabase),Item("Import reading list…",ImportList),Item("Export reading list…",ExportList),Item("Backup library…",BackupLibrary),Item("Restore library…",RestoreLibrary),Item("Exit without plugin hooks",()=>{closingApproved=true;Close();return Task.CompletedTask;}));
        Group("_Edit",Item("Edit metadata…",Edit),Item("Edit custom metadata…",EditCustomMetadata),Item("Autonumber wizard…",Renumber),Item("Commit proposed filename metadata…",CommitProposed),Item("Search and replace metadata…",ManageData),Item("Edit comic pages…",EditPages),Item("Reorder / export pages…",ExportPages),Item("Mark read",()=>Mark(true)),Item("Mark unread",()=>Mark(false)),
            Item("Select all visible",SelectAllVisible),Item("Remove selected records…",RemoveSelectedRecords));
        Group("_View",Item("Refresh view",()=>{RebuildFacets();Refresh();return Task.CompletedTask;}),Item("Clear browser filters",ClearBrowserFilters),Item("Customize library columns…",CustomizeColumns),Item("Save current workspace…",SaveWorkspace),Item("Manage workspaces…",ManageWorkspaces),Item("Browse covers / stacks…",BrowseCovers),Item("Read comic…",Read),Item("Library statistics…",ShowStatistics));
        Group("_Lists",Item("New reading list…",()=>NewList(false)),Item("New smart list…",()=>NewList(true)),Item("Refresh script reading list…",RefreshScriptList),Item("New list folder…",()=>EditListFolder(null)),Item("Edit list folder…",()=>EditListFolder(savedLists.SelectedItem as SavedComicList??throw new InvalidOperationException("Select a list folder."))),
            Item("Hide selected from smart list",()=>SetSmartExclusions(true)),Item("Clear smart-list exclusions",()=>SetSmartExclusions(false)),
            Item("Edit smart list…",()=>EditSmartList(savedLists.SelectedItem as SavedComicList??throw new InvalidOperationException("Select a smart list."))),
            Item("Add selected to list…",AddToList),Item("Remove from list",RemoveFromList),Item("Delete saved list…",DeleteList));
        Group("_Tools",Item("Fetch League of Comic Geeks metadata…",ScrapeLeague),Item("Fetch Comic Vine metadata…",Scrape),Item("Test Comic Vine connection…",TestComicVineConnection),Item("Data Manager…",ManageData),Item("Run Python script…",RunScript),Item("Run native C# script…",RunCSharpScript),Item("Install plugin package…",InstallPlugin),Item("Run installed plugin…",RunInstalledPlugin),Item("Manage installed plugins…",ManagePlugins),Item("Authorize automatic plugin events…",ManageEventTrust),
            Item("Write local metadata to files…",SyncMetadata),Item("Import Organizer naming profile…",ImportOrganizerProfile),Item("Manage Organizer profiles…",ManageOrganizerProfiles),Item("Organize copies…",Organize),Item("Relocate verified originals to recovery files…",ParkOrganizerOriginals),Item("Finalize verified moves / reclaim disk space…",FinalizeOrganizerMoves),Item("Undo last Organizer relinks…",UndoOrganizer),Item("Convert to CBZ…",ConvertArchives),
            Item("Verify archive integrity…",VerifyArchives),Item("Find exact duplicates…",Duplicates),Item("Find / relocate missing comics…",FindMissing),Item("Cancel operation",()=>{active?.Cancel();return Task.CompletedTask;}));
        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal,Margin=new Thickness(3,1) };
        Button Tool(string label,string help,Func<Task> action){
            var b=ActionButton(label,action);b.Padding=new Thickness(8,3);b.FontSize=12;ToolTip.SetTip(b,help);return b;
        }
        toolbar.Children.Add(Tool("＋ Add","Add library folders",Scan));
        toolbar.Children.Add(Tool("↻ Refresh","Rescan library (F5)",()=>Rescan(false)));
        toolbar.Children.Add(Tool("▸ Read","Open selected comic",Read));
        toolbar.Children.Add(Tool("Info","Edit selected comics (F2)",Edit));
        toolbar.Children.Add(Tool("Comic Geeks","Fetch League of Comic Geeks metadata",ScrapeLeague));
        toolbar.Children.Add(Tool("Comic Vine","Fetch Comic Vine metadata",Scrape));
        toolbar.Children.Add(Tool("Data Manager","Apply metadata rules",ManageData));
        toolbar.Children.Add(Tool("Organizer","Organize comic files",Organize));
        toolbar.Children.Add(Tool("Cancel","Cancel active operation",()=>{active?.Cancel();return Task.CompletedTask;}));
        toolbar.Children.Add(workspaceChoice);ReloadWorkspaces(null);
        workspaceChoice.SelectionChanged+=async(_,_)=>{
            if(!switchingWorkspace&&workspaceChoice.SelectedItem is BrowserWorkspace selected)
                await Guard(()=>ActivateWorkspace(selected));
        };
        Border Section(string label)=>new(){Padding=new Thickness(7,4),Background=new SolidColorBrush(Color.FromArgb(35,110,130,155)),Child=new TextBlock{Text=label,FontSize=12,FontWeight=FontWeight.SemiBold}};
        Border Frame(Control child)=>new(){BorderBrush=new SolidColorBrush(Color.FromArgb(100,120,130,145)),BorderThickness=new Thickness(1),Child=child};
        var sidebar=new DockPanel{Margin=new Thickness(2)};
        void SidebarTop(Control child){DockPanel.SetDock(child,Dock.Top);sidebar.Children.Add(child);}
        SidebarTop(Section("LIBRARY / LISTS"));
        filter.Margin=new Thickness(3);SidebarTop(filter);
        var listBar=new WrapPanel();
        listBar.Children.Add(Tool("＋ List","Create reading list",()=>NewList(false)));
        listBar.Children.Add(Tool("＋ Smart","Create smart list",()=>NewList(true)));
        listBar.Children.Add(Tool("▸","Expand / collapse selected folder",ToggleListFolder));
        SidebarTop(listBar);
        savedLists.ItemTemplate=new FuncDataTemplate<object>((item,_)=>{
            if(item is not SavedComicList saved)return new TextBlock{Text="▤  "+(item?.ToString()??""),FontSize=12};
            int depth=listDepths.GetValueOrDefault(saved.Id);
            string prefix=saved.FolderMode!=null?(collapsedFolders.Contains(saved.Id)?"▸  ":"▾  "):saved.IsStatic?"▤  ":"◇  ";
            return new TextBlock{Text=prefix+saved.ToString(),TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12,Margin=new Thickness(depth*12,0,0,0)};
        });
        var listMenu=new ContextMenu();
        listMenu.Items.Add(Item("Expand / collapse folder",ToggleListFolder));
        listMenu.Items.Add(Item("Add selected comics",AddToList));
        listMenu.Items.Add(Item("Remove selected comics",RemoveFromList));
        listMenu.Items.Add(Item("Move issue up",()=>MoveInList(-1)));
        listMenu.Items.Add(Item("Move issue down",()=>MoveInList(1)));
        listMenu.Items.Add(Item("Delete selected list",DeleteList));
        savedLists.ContextMenu=listMenu;
        sidebar.Children.Add(savedLists);
        ReloadLists();
        savedLists.SelectionChanged += (_, _) => {if(!switchingWorkspace)Refresh();};
        var center = new Grid { ColumnDefinitions = new ColumnDefinitions("230,5,*") };
        center.ColumnDefinitions[0].MinWidth=150;center.ColumnDefinitions[2].MinWidth=300;
        center.Children.Add(Frame(sidebar));
        var splitter=new GridSplitter{Width=5,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,Background=new SolidColorBrush(Color.FromArgb(70,120,130,145))};
        Grid.SetColumn(splitter,1);center.Children.Add(splitter);
        var right=new Grid{RowDefinitions=new RowDefinitions("*,5,180")};
        right.RowDefinitions[0].MinHeight=150;right.RowDefinitions[2].MinHeight=100;
        var browser = new DockPanel();
        var facets = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,Auto") };
        seriesFilter.PlaceholderText = "All series"; publisherFilter.PlaceholderText = "All publishers";
        facets.Children.Add(seriesFilter);
        Grid.SetColumn(publisherFilter,1); facets.Children.Add(publisherFilter);
        Grid.SetColumn(sort,2); facets.Children.Add(sort);
        Grid.SetColumn(descendingSort,3);facets.Children.Add(descendingSort);
        var browserBar=new DockPanel{Margin=new Thickness(4,2)};
        var modeBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
        modeBar.Children.Add(new TextBlock{Text="View:",VerticalAlignment=VerticalAlignment.Center});
        modeBar.Children.Add(classicMode);
        modeBar.Children.Add(Tool("Clear","Clear search and filters",ClearBrowserFilters));
        DockPanel.SetDock(modeBar,Dock.Right);browserBar.Children.Add(modeBar);
        search.Margin=new Thickness(0,0,6,0);browserBar.Children.Add(search);
        DockPanel.SetDock(browserBar,Dock.Top);browser.Children.Add(browserBar);
        DockPanel.SetDock(facets,Dock.Top);browser.Children.Add(facets);
        var body=new Grid();
        var detailPane=new DockPanel();
        DockPanel.SetDock(columnHeader,Dock.Top);detailPane.Children.Add(columnHeader);
        RebuildBrowserColumns();
        detailPane.Children.Add(list);body.Children.Add(detailPane);
        var pageBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Margin=new Thickness(5)};
        pageBar.Children.Add(classicPrevious);pageBar.Children.Add(classicNext);pageBar.Children.Add(classicPageLabel);pageBar.Children.Add(classicSelection);
        DockPanel.SetDock(pageBar,Dock.Top);classicCoverPane.Children.Add(pageBar);
        classicCoverPane.Children.Add(new ScrollViewer{Content=classicTiles,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled});
        body.Children.Add(classicCoverPane);browser.Children.Add(body);
        void SwitchView(){
            detailPane.IsVisible=classicMode.SelectedIndex==1;classicCoverPane.IsVisible=!detailPane.IsVisible;
            RebuildClassicGroups();
        }
        classicMode.SelectionChanged+=(_,_)=>SwitchView();
        classicPrevious.Click+=(_,_)=>{if(classicPage>0){classicPage--;RenderClassicPage();}};
        classicNext.Click+=(_,_)=>{if((classicPage+1)*ClassicPageSize<classicGroups.Count){classicPage++;RenderClassicPage();}};
        SwitchView();
        right.Children.Add(Frame(browser));
        var rowSplitter=new GridSplitter{Height=5,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,ResizeDirection=GridResizeDirection.Rows,Background=new SolidColorBrush(Color.FromArgb(70,120,130,145))};
        Grid.SetRow(rowSplitter,1);right.Children.Add(rowSplitter);
        var infoDock=new DockPanel();
        var infoHeader=Section("COMIC INFORMATION");
        DockPanel.SetDock(infoHeader,Dock.Top);infoDock.Children.Add(infoHeader);
        cover.Height=138;cover.Width=105;cover.Margin=new Thickness(8,4);
        DockPanel.SetDock(cover,Dock.Left);infoDock.Children.Add(cover);
        var infoContent=new DockPanel{Margin=new Thickness(5)};
        var infoActions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4};
        infoActions.Children.Add(Tool("Edit info","Edit comic metadata",Edit));infoActions.Children.Add(Tool("Read","Read selected comic",Read));
        DockPanel.SetDock(infoActions,Dock.Bottom);infoContent.Children.Add(infoActions);
        infoContent.Children.Add(new ScrollViewer{Content=details});infoDock.Children.Add(infoContent);
        var infoFrame=Frame(infoDock);Grid.SetRow(infoFrame,2);right.Children.Add(infoFrame);
        Grid.SetColumn(right,2);center.Children.Add(right);
        seriesFilter.SelectionChanged += (_,_) => { if (!rebuildingFacets) Refresh(); };
        publisherFilter.SelectionChanged += (_,_) => { if (!rebuildingFacets) Refresh(); };
        sort.SelectionChanged += (_,_) => {if(!switchingWorkspace)Refresh();};
        descendingSort.IsCheckedChanged+=(_,_)=>{if(!switchingWorkspace)Refresh();};
        Closing+=async(_,e)=>{
            if(active!=null){e.Cancel=true;active.Cancel();status.Text="Cancelling current operation; close again when it finishes.";return;}
            if(smoke||closingApproved||loadFailed||lockFailed||!File.Exists(EventTrustPath))return;
            e.Cancel=true;if(closingEvents)return;closingEvents=true;
            try{
                if(await RunPluginEvents("Shutdown",null)){closingApproved=true;Close();}
                else status.Text="A shutdown plugin declined closing. Use File > Exit without plugin hooks to override.";
            }catch(Exception ex){status.Text="Shutdown hook failed: "+ex.Message+". Use Exit without plugin hooks to override.";}
            finally{closingEvents=false;}
        };
        if(!smoke)Opened+=async(_,_)=>{
            if(!loadFailed&&!lockFailed)await Guard(async()=>{await RunPluginEvents("Startup",null);});
            if(launchPaths!=null)foreach(string path in launchPaths.Take(100))await Guard(()=>OpenExternal(path));
        };
        Closed += (_,_) => { classicClosed=true;CancelClassicPage();coverRequest?.Cancel(); (cover.Source as IDisposable)?.Dispose(); session?.Dispose(); };
        var root = new DockPanel { Margin = new Thickness(3), LastChildFill = true };
        DockPanel.SetDock(menu, Dock.Top); root.Children.Add(menu);
        DockPanel.SetDock(toolbar, Dock.Top); root.Children.Add(toolbar);
        status.FontSize=12;status.Margin=new Thickness(5,3);DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);
        root.Children.Add(center); Content = root;
        searchDelay.Tick+=(_,_)=>{searchDelay.Stop();Refresh();};
        search.TextChanged+=(_,_)=>{searchDelay.Stop();searchDelay.Start();};
        Closed+=(_,_)=>searchDelay.Stop();
        filter.SelectionChanged += (_, _) => {if(!switchingWorkspace)Refresh();};
        list.SelectionChanged += (_, _) => {if(!restoringSelection&&!detailsDeferred){detailsDeferred=true;Dispatcher.UIThread.Post(()=>{detailsDeferred=false;ShowDetails();},DispatcherPriority.Background);}};
        list.DoubleTapped += async (_, _) => await Guard(Read);
        var bookMenu=new ContextMenu();
        bookMenu.Items.Add(Item("Read comic",Read));
        bookMenu.Items.Add(Item("Edit metadata",Edit));
        bookMenu.Items.Add(Item("Fetch League of Comic Geeks metadata",ScrapeLeague));
        bookMenu.Items.Add(Item("Fetch Comic Vine metadata",Scrape));
        bookMenu.Items.Add(Item("Add selected to list",AddToList));
        bookMenu.Items.Add(Item("Mark read",()=>Mark(true)));
        bookMenu.Items.Add(Item("Mark unread",()=>Mark(false)));
        bookMenu.Items.Add(Item("Remove records…",RemoveSelectedRecords));
        list.ContextMenu=bookMenu;
        KeyDown += async (_,e)=>{if(e.KeyModifiers.HasFlag(KeyModifiers.Control)&&e.Key==Key.F){search.Focus();e.Handled=true;}else if(e.Key==Key.F2){e.Handled=true;await Guard(Edit);}else if(e.Key==Key.F5){e.Handled=true;await Guard(()=>Rescan(false));}};
        RebuildFacets(); Refresh();
    }

    private static string ColumnLabel(string field)=>field switch{"Number"=>"Issue","PageCount"=>"Pages","FileName"=>"Filename","FileSize"=>"Size","ReadingProgress"=>"Progress","CoverArtist"=>"Cover artist",_=>field};
    private static string ColumnValue(LibraryBook book,string field)=>field switch{
        "Status"=>book.ScanError!=null?"Error":book.Read?"Read":"Unread",
        "FileName"=>Path.GetFileName(book.Path),
        "FileSize"=>(book.ScannedLength??book.ImportedFileSize) is long bytes?$"{bytes/1048576d:0.0} MB":"",
        "ReadingProgress"=>(book.Read?100:book.LastPage>0&&int.TryParse(book.Field("PageCount"),out int pages)&&pages>0?Math.Min(99,100L*(book.LastPage+1)/pages):0)+"%",
        _=>book.Field(field)??""
    };
    private static Grid MakeBrowserRow(string[] columns,LibraryBook? book)
    {
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions(string.Join(",",columns.Select(c=>c is "Series" or "Title"?"2*":c is "Number" or "Volume" or "Year" or "PageCount"?"65":c is "Status" or "FileSize" or "ReadingProgress"?"85":"*"))),Margin=new Thickness(3,1)};
        for(int i=0;i<columns.Length;i++){
            string value=book==null?ColumnLabel(columns[i]):ColumnValue(book,columns[i]);
            var cell=new TextBlock{Text=value,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(3,1),FontSize=12,FontWeight=book==null?FontWeight.SemiBold:FontWeight.Normal};
            ToolTip.SetTip(cell,value);Grid.SetColumn(cell,i);row.Children.Add(cell);
        }
        return row;
    }
    private void RebuildBrowserColumns(){
        var columns=library.BrowserColumns.ToArray();
        columnHeader.Content=new Border{Background=new SolidColorBrush(Color.FromArgb(35,110,130,155)),Padding=new Thickness(0,2),Child=MakeBrowserRow(columns,null)};
        list.ItemTemplate=new FuncDataTemplate<LibraryBook>((book,_)=>MakeBrowserRow(columns,book));
    }
    private async Task CustomizeColumns(){
        RequireWritable();
        var working=library.BrowserColumns.ToList();
        var visible=new ListBox{Height=220,ItemsSource=working.ToArray()};
        var available=new ComboBox{ItemsSource=LocalLibrary.AvailableBrowserColumns,SelectedIndex=0};
        void Reload(int selected){visible.ItemsSource=working.ToArray();visible.SelectedIndex=selected;}
        var add=new Button{Content="Add column"};add.Click+=(_,_)=>{if(available.SelectedItem is string c&&!working.Contains(c)&&working.Count<10){working.Add(c);Reload(working.Count-1);}};
        var remove=new Button{Content="Remove"};remove.Click+=(_,_)=>{int i=visible.SelectedIndex;if(i>=0&&working.Count>1){working.RemoveAt(i);Reload(Math.Min(i,working.Count-1));}};
        void Move(int delta){int i=visible.SelectedIndex,j=i+delta;if(i<0||j<0||j>=working.Count)return;(working[i],working[j])=(working[j],working[i]);Reload(j);}
        var up=new Button{Content="Up"};up.Click+=(_,_)=>Move(-1);
        var down=new Button{Content="Down"};down.Click+=(_,_)=>Move(1);
        var reset=new Button{Content="Defaults"};reset.Click+=(_,_)=>{working=LocalLibrary.DefaultBrowserColumns.ToList();Reload(0);};
        var dialog=new Window{Title="Customize library columns",Width=620,Height=470,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new StackPanel{Margin=new Thickness(16),Spacing=10};
        panel.Children.Add(new TextBlock{Text="Choose and reorder up to ten columns. Settings are saved with the library.",TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(visible);panel.Children.Add(available);
        var controls=new WrapPanel();foreach(var button in new[]{add,remove,up,down,reset})controls.Children.Add(button);panel.Children.Add(controls);
        var done=new Button{Content="Apply columns"};done.Click+=(_,_)=>dialog.Close(true);panel.Children.Add(done);
        dialog.Content=panel;
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();var prior=library.BrowserColumns;library.BrowserColumns=working;
        try{Persist();}catch{library.BrowserColumns=prior;throw;}
        RebuildBrowserColumns();Refresh();
    }

    private void ReloadWorkspaces(BrowserWorkspace? selected){
        bool was=switchingWorkspace;switchingWorkspace=true;
        try{workspaceChoice.ItemsSource=library.BrowserWorkspaces.OrderBy(w=>w.Name,StringComparer.OrdinalIgnoreCase).ToArray();workspaceChoice.SelectedItem=selected;}
        finally{switchingWorkspace=was;}
    }
    private BrowserWorkspace CaptureWorkspace(string name)=>new(name,library.BrowserColumns.ToArray(),search.Text??"",filter.SelectedItem as string??"All",seriesFilter.SelectedIndex>0?seriesFilter.SelectedItem as string:null,publisherFilter.SelectedIndex>0?publisherFilter.SelectedItem as string:null,Math.Max(0,sort.SelectedIndex),descendingSort.IsChecked==true,(savedLists.SelectedItem as SavedComicList)?.Id);
    private async Task SaveWorkspace(){
        RequireWritable();
        var dialog=new Window{Title="Save current workspace",Width=580,Height=230,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var form=new StackPanel{Margin=new Thickness(16),Spacing=10};
        var name=new TextBox{Text=(workspaceChoice.SelectedItem as BrowserWorkspace)?.Name??"",Watermark="Workspace name"};
        var replace=new CheckBox{Content="Replace an existing workspace with this name"};
        form.Children.Add(new TextBlock{Text="Save columns, search, filters, sort order and selected reading list.",TextWrapping=TextWrapping.Wrap});
        form.Children.Add(name);form.Children.Add(replace);
        var save=new Button{Content="Save workspace"};save.Click+=(_,_)=>dialog.Close(true);form.Children.Add(save);dialog.Content=form;
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();var workspace=CaptureWorkspace((name.Text??"").Trim());
        if(library.BrowserWorkspaces.Any(w=>w.Name.Equals(workspace.Name,StringComparison.OrdinalIgnoreCase))&&replace.IsChecked!=true)
            throw new InvalidOperationException("Workspace already exists. Check Replace to overwrite its saved settings.");
        var old=library.BrowserWorkspaces;library.BrowserWorkspaces=BrowserWorkspace.Upsert(old,workspace);
        try{Persist();}catch{library.BrowserWorkspaces=old;throw;}
        ReloadWorkspaces(workspace);status.Text="Workspace saved: "+workspace.Name;
    }
    private Task ActivateWorkspace(BrowserWorkspace workspace){
        RequireWritable();workspace.Validate();
        var old=library.BrowserColumns;
        library.BrowserColumns=workspace.Columns.ToList();
        try{Persist();}catch{library.BrowserColumns=old;throw;}
        switchingWorkspace=true;rebuildingFacets=true;
        try{
            RebuildBrowserColumns();
            search.Text=workspace.Search;filter.SelectedItem=workspace.Filter;
            string? Find(ComboBox box,string? value)=>value==null?null:box.ItemsSource?.OfType<string>().FirstOrDefault(s=>s.Equals(value,StringComparison.OrdinalIgnoreCase));
            seriesFilter.SelectedItem=Find(seriesFilter,workspace.Series)??"All series";
            publisherFilter.SelectedItem=Find(publisherFilter,workspace.Publisher)??"All publishers";
            sort.SelectedIndex=workspace.SortIndex;descendingSort.IsChecked=workspace.Descending;
            if(workspace.ListId!=null){
                // Expand folders so the saved list can be selected; missing/deleted lists fall back to the library.
                collapsedFolders.Clear();ReloadLists();
            }
            savedLists.SelectedItem=savedLists.ItemsSource?.OfType<SavedComicList>().FirstOrDefault(l=>l.Id==workspace.ListId)??(object)"All library books";
        }finally{switchingWorkspace=false;rebuildingFacets=false;searchDelay.Stop();}
        Refresh();status.Text="Workspace loaded: "+workspace.Name;return Task.CompletedTask;
    }
    private async Task ManageWorkspaces(){
        RequireWritable();
        var working=library.BrowserWorkspaces.ToList();
        var dialog=new Window{Title="Manage workspaces",Width=580,Height=440,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new DockPanel{Margin=new Thickness(16)};
        var items=new ListBox{ItemsSource=working.ToArray()};
        var buttons=new WrapPanel();
        var remove=new Button{Content="Remove selected workspace"};remove.Click+=(_,_)=>{if(items.SelectedItem is BrowserWorkspace w){working.Remove(w);items.ItemsSource=working.ToArray();}};
        var done=new Button{Content="Save changes"};done.Click+=(_,_)=>dialog.Close(true);
        buttons.Children.Add(remove);buttons.Children.Add(done);DockPanel.SetDock(buttons,Dock.Bottom);panel.Children.Add(buttons);panel.Children.Add(items);dialog.Content=panel;
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();var old=library.BrowserWorkspaces;library.BrowserWorkspaces=working;
        try{Persist();}catch{library.BrowserWorkspaces=old;throw;}
        ReloadWorkspaces(null);status.Text="Workspace collection saved.";
    }

    private void RebuildFacets()
    {
        rebuildingFacets = true;
        try
        {
            void Populate(ComboBox box, IEnumerable<string> values, string all)
            {
                string? current = box.SelectedItem as string;
                var options = new[] { all }.Concat(values.Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)).ToArray();
                box.ItemsSource = options; box.SelectedItem = options.Contains(current) ? current : all;
            }
            Populate(seriesFilter,library.Books.Select(x=>x.Series),"All series");
            Populate(publisherFilter,library.Books.Select(x=>x.Publisher),"All publishers");
        }
        finally { rebuildingFacets = false; }
    }

    private Button ActionButton(string label, Func<Task> action)
    {
        var button = new Button { Content = label, Margin = new Thickness(2) };
        button.Click += async (_, _) => await Guard(action);
        return button;
    }
    private async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { status.Text = "Cancelled. Completed file edits are retained."; }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private LibraryBook[] Selected() => list.SelectedItems?.OfType<LibraryBook>().ToArray() ?? [];
    private void Refresh()
    {
        try{RefreshCore();}catch(System.Text.RegularExpressions.RegexMatchTimeoutException){list.ItemsSource=null;status.Text="Smart-list regular expression timed out. Edit the rule to simplify it.";}catch(InvalidOperationException ex){list.ItemsSource=null;status.Text=ex.Message;}
    }
    private void RefreshCore()
    {
        var items = library.Filter(search.Text ?? "", filter.SelectedItem as string ?? "All");
        if (savedLists.SelectedItem is SavedComicList selected)
        {
            var allowed = items.Select(x => x.Id).ToHashSet();
            items = selected.Resolve(library.Books,library.Lists).Where(x => allowed.Contains(x.Id));
        }
        if (seriesFilter.SelectedIndex > 0 && seriesFilter.SelectedItem is string series)
            items = items.Where(x=>x.Series.Equals(series,StringComparison.OrdinalIgnoreCase));
        if (publisherFilter.SelectedIndex > 0 && publisherFilter.SelectedItem is string publisher)
            items = items.Where(x=>x.Publisher.Equals(publisher,StringComparison.OrdinalIgnoreCase));
        bool customOrder=savedLists.SelectedItem is SavedComicList {IsStatic:true} or SavedComicList {ScriptSource:not null};
        if (!customOrder){
            items = sort.SelectedIndex switch {
                1 => items.OrderBy(x=>x.Publisher,StringComparer.OrdinalIgnoreCase).ThenBy(x=>x.Series),
                2 => items.OrderBy(x=>x.Year).ThenBy(x=>x.Series),
                3 => items.OrderBy(x=>x.Title,StringComparer.OrdinalIgnoreCase),
                4 => items.OrderBy(x=>x.Path,StringComparer.Ordinal),
                5 => items.OrderBy(x=>x.Field("Writer"),StringComparer.OrdinalIgnoreCase).ThenBy(x=>x.Series),
                6 => items.OrderBy(x=>x.Field("Genre"),StringComparer.OrdinalIgnoreCase).ThenBy(x=>x.Series),
                7 => items.OrderBy(x=>int.TryParse(x.Field("PageCount"),out var count)?count:0).ThenBy(x=>x.Series),
                8 => items.OrderBy(x=>x.Number,LocalLibrary.IssueNumberComparer).ThenBy(x=>x.Series),
                9 => items.OrderBy(x=>int.TryParse(x.Volume,out var volume)?volume:-1).ThenBy(x=>x.Series).ThenBy(x=>x.Number,LocalLibrary.IssueNumberComparer),
                10 => items.OrderBy(x=>x.Read?100:x.LastPage>0&&int.TryParse(x.Field("PageCount"),out int pages)&&pages>0?Math.Min(99,100L*(x.LastPage+1)/pages):0).ThenBy(x=>x.Series),
                11 => items.OrderBy(x=>x.ScannedLength??x.ImportedFileSize??-1).ThenBy(x=>x.Series),
                _ => LocalLibrary.SortDefault(items)
            };
            if(descendingSort.IsChecked==true)items=items.Reverse();
        }
        descendingSort.IsEnabled=!customOrder;sort.IsEnabled=!customOrder;
        var selectedIds = Selected().Select(x=>x.Id).ToHashSet();
        var displayed = items.ToArray();
        restoringSelection=true;
        try{
            list.ItemsSource=displayed;
            if(selectedIds.Count>0&&list.SelectedItems!=null)
                foreach(var item in displayed.Where(x=>selectedIds.Contains(x.Id)))list.SelectedItems.Add(item);
        }finally{restoringSelection=false;}
        if(lockFailed)status.Text="Library is read-only: another session or lock error. Close other instances and restart.";
        else if (!loadFailed && active == null) status.Text = $"{displayed.Length:N0} shown / {library.Books.Count:N0} comics in library";
        RebuildClassicGroups();ShowDetails();
        if (savedLists.SelectedItem is SavedComicList { UnsupportedReason: not null } unsupported)
            status.Text = unsupported.UnsupportedReason;
    }
    private Task ClearBrowserFilters()
    {
        rebuildingFacets=true;
        try{search.Text="";filter.SelectedIndex=0;seriesFilter.SelectedIndex=0;publisherFilter.SelectedIndex=0;}
        finally{rebuildingFacets=false;}
        Refresh();return Task.CompletedTask;
    }
    private Task ToggleListFolder()
    {
        if(savedLists.SelectedItem is not SavedComicList {FolderMode:not null} folder)
            throw new InvalidOperationException("Select a reading-list folder.");
        if(!collapsedFolders.Add(folder.Id))collapsedFolders.Remove(folder.Id);
        ReloadLists();
        return Task.CompletedTask;
    }
    private void ReloadLists()
    {
        var previous=(savedLists.SelectedItem as SavedComicList)?.Id;
        var index=library.Lists.ToDictionary(l=>l.Id);
        var children=library.Lists.SelectMany(l=>l.ChildListIds).ToHashSet();
        var visited=new HashSet<Guid>();
        var visible=new List<object>{"All library books"};
        listDepths.Clear();
        void Add(SavedComicList item,int depth,bool hidden)
        {
            if(depth>64||!visited.Add(item.Id))return;
            if(!hidden){listDepths[item.Id]=depth;visible.Add(item);}
            bool descendantsHidden=hidden||collapsedFolders.Contains(item.Id);
            foreach(var id in item.ChildListIds)
                if(index.TryGetValue(id,out var child))Add(child,depth+1,descendantsHidden);
        }
        foreach(var root in library.Lists.Where(l=>!children.Contains(l.Id)))Add(root,0,false);
        // Preserve access to malformed orphan/cyclic records rather than losing them from the sidebar.
        foreach(var orphan in library.Lists.Where(l=>!visited.Contains(l.Id)))Add(orphan,0,false);
        savedLists.ItemsSource=visible;
        savedLists.SelectedItem=visible.OfType<SavedComicList>().FirstOrDefault(l=>l.Id==previous)??(object)"All library books";
    }
    private void ShowDetails()
    {
        var selected = Selected();
        if(selected.Length==1){
            var book=selected[0];
            var facts=new[]{"Publisher","Year","Volume","Writer","Penciller","CoverArtist","Genre"}.Select(k=>(Key:k,Value:book.Field(k))).Where(p=>!string.IsNullOrWhiteSpace(p.Value)&&p.Value!="-1").Select(p=>p.Key+": "+p.Value);
            details.Text=book.Series+" #"+book.Number+(string.IsNullOrWhiteSpace(book.Title)?"":" — "+book.Title)+"\n"+string.Join("  •  ",facts)+"\n"+(book.Field("Summary")??"")+"\n"+book.Path+(book.ScanError==null?"":"\n"+book.ScanError);
        }else details.Text=selected.Length==0?"Select a comic to preview its information.":$"{selected.Length:N0} comics selected — use Info or a metadata provider for batch edits.";
        SyncClassicSelection();
        _ = ShowCover(selected.Length == 1 ? selected[0] : null);
    }
    private void CancelClassicPage()
    {
        classicRequest?.Cancel();classicRequest?.Dispose();classicRequest=null;
        foreach(var tile in classicVisible){var old=tile.Image.Source as IDisposable;tile.Image.Source=null;old?.Dispose();}
        classicVisible.Clear();classicTiles.Children.Clear();
    }
    private void RebuildClassicGroups()
    {
        if(classicClosed)return;
        if(classicMode.SelectedIndex==1){CancelClassicPage();return;}
        classicGroups=BrowserGroups.Create(list.ItemsSource?.OfType<LibraryBook>()??Enumerable.Empty<LibraryBook>(),classicMode.SelectedIndex==2);
        classicPage=0;RenderClassicPage();
    }
    private void RenderClassicPage()
    {
        CancelClassicPage();if(classicClosed)return;
        classicRequest=new CancellationTokenSource();var token=classicRequest.Token;
        var visible=classicGroups.Skip(classicPage*ClassicPageSize).Take(ClassicPageSize).ToArray();
        classicPageLabel.Text=classicGroups.Count==0?"No matching comics":$"{classicPage*ClassicPageSize+1}–{classicPage*ClassicPageSize+visible.Length} of {classicGroups.Count:N0}";
        classicPrevious.IsEnabled=classicPage>0;classicNext.IsEnabled=(classicPage+1)*ClassicPageSize<classicGroups.Count;
        var tasks=new List<Task>();
        foreach(var group in visible){
            var img=new Image{Height=155,Width=108,Stretch=Stretch.Uniform};
            var caption=new TextBlock{Text=group.Label,Width=116,MaxHeight=42,TextWrapping=TextWrapping.Wrap,FontSize=12};
            var tileContent=new StackPanel{Spacing=3,Width=120};tileContent.Children.Add(img);tileContent.Children.Add(caption);
            var button=new Button{Content=tileContent,Padding=new Thickness(4),HorizontalAlignment=HorizontalAlignment.Stretch};
            ToolTip.SetTip(button,group.Label+" — click to select; checkbox adds to selection.");
            var check=new CheckBox{Content=group.Books.Count==1?"Select":$"Select {group.Books.Count}",FontSize=11,IsThreeState=false};
            var panel=new StackPanel{Width=132,Margin=new Thickness(3),Spacing=1};panel.Children.Add(button);panel.Children.Add(check);
            classicTiles.Children.Add(panel);classicVisible.Add((group,check,img));
            button.Click+=(_,_)=>SelectClassicGroup(group,true,true);
            button.DoubleTapped+=async(_,_)=>{if(group.Books.Count==1){SelectClassicGroup(group,true,true);await Guard(Read);}};
            check.IsCheckedChanged+=(_,_)=>{if(!classicSync)SelectClassicGroup(group,false,check.IsChecked==true);};
            var context=new ContextMenu();
            void Add(string label,Func<Task> action){var item=new MenuItem{Header=label};item.Click+=async(_,_)=>{if(!group.Books.Any(b=>Selected().Any(s=>s.Id==b.Id)))SelectClassicGroup(group,true,true);await Guard(action);};context.Items.Add(item);}
            Add("Read comic",Read);Add("Edit metadata",Edit);Add("Fetch League of Comic Geeks metadata",ScrapeLeague);Add("Fetch Comic Vine metadata",Scrape);Add("Add to list",AddToList);Add("Mark read",()=>Mark(true));panel.ContextMenu=context;
            tasks.Add(LoadClassicCover(group.Cover,img,token));
        }
        classicPending=Task.WhenAll(tasks);SyncClassicSelection();
    }
    private void SelectClassicGroup(BrowserGroup group,bool exclusive,bool include)
    {
        if(list.SelectedItems==null)return;
        restoringSelection=true;
        try{
            if(exclusive)list.SelectedItems.Clear();
            foreach(var book in group.Books){
                if(include){if(!list.SelectedItems.Contains(book))list.SelectedItems.Add(book);}
                else list.SelectedItems.Remove(book);
            }
        }finally{restoringSelection=false;}
        ShowDetails();
    }
    private void SyncClassicSelection()
    {
        var ids=Selected().Select(b=>b.Id).ToHashSet();
        classicSelection.Text=$"{ids.Count:N0} selected";classicSync=true;
        try{foreach(var tile in classicVisible)tile.Check.IsChecked=tile.Group.Books.All(b=>ids.Contains(b.Id));}
        finally{classicSync=false;}
    }
    private async Task LoadClassicCover(LibraryBook book,Image img,CancellationToken token)
    {
        try{
            await classicWorkers.WaitAsync(token);
            try{
                var bytes=await Task.Run(()=>CoverCache.Shared.Load(book.Path,160,token),token);
                if(bytes==null||token.IsCancellationRequested||classicClosed)return;
                using var stream=new MemoryStream(bytes);img.Source=Bitmap.DecodeToWidth(stream,160);
            }finally{classicWorkers.Release();}
        }catch(OperationCanceledException){}catch(Exception){/* Unreadable covers remain placeholders. */}
    }
    internal async Task SmokeClassic(string archive)
    {
        library.Books=new(){new LibraryBook{Path=archive,Series="Fixture",Volume="1",Number="1"},new LibraryBook{Path=archive,Series="Fixture",Volume="1",Number="2"}};
        RebuildFacets();Refresh();
        await classicPending;
        if(classicVisible.Count!=2||classicVisible.Any(t=>t.Image.Source==null))throw new InvalidOperationException("Classic thumbnail view did not load.");
        SelectClassicGroup(classicVisible[0].Group,true,true);
        classicVisible[1].Check.IsChecked=true;
        if(Selected().Length!=2)throw new InvalidOperationException("Classic cover multi-select failed.");
        classicMode.SelectedIndex=1;
        if(!list.IsVisible||Selected().Length!=2)throw new InvalidOperationException("Classic detail mode lost selection.");
        classicMode.SelectedIndex=2;await classicPending;
        if(classicVisible.Count!=1||classicVisible[0].Group.Books.Count!=2||classicVisible[0].Check.IsChecked!=true)throw new InvalidOperationException("Classic series stacks lost selection.");
        Console.WriteLine("Classic thumbnail, detail, stack and multi-selection tests passed.");
    }

    private async Task ShowCover(LibraryBook? book)
    {
        coverRequest?.Cancel();
        var old = cover.Source as IDisposable; cover.Source = null; old?.Dispose();
        if (book == null) return;
        var request = new CancellationTokenSource();
        coverRequest = request;
        try
        {
            byte[]? bytes=await Task.Run(()=>CoverCache.Shared.Load(book.Path,260,request.Token),request.Token);
            if (request.IsCancellationRequested || bytes == null || !IsVisible) return;
            using var stream = new MemoryStream(bytes);
            cover.Source = Bitmap.DecodeToWidth(stream, 260);
        }
        catch (Exception) { /* Missing or undecodable covers do not block browsing. */ }
        finally { if (ReferenceEquals(coverRequest,request)) coverRequest = null; request.Dispose(); }
    }

    private void RequireWritable()
    {
        if(lockFailed)throw new InvalidOperationException("Library is locked; restart after closing the other instance.");
        if (loadFailed) throw new InvalidOperationException("Library could not be loaded; refusing to overwrite it.");
        if (active != null) throw new InvalidOperationException("Another library operation is running.");
    }
    private void Save(){Persist();RebuildFacets();}
    private void Persist()
    {
        if(lockFailed||loadFailed)throw new InvalidOperationException("Library writes are disabled.");
        LibraryRecovery.CreateDailyBackup(libraryPath,Path.Combine(Path.GetDirectoryName(libraryPath)!,"automatic-backups"));
        library.Save(libraryPath);
    }
    private async Task BackupLibrary()
    {
        RequireWritable();
        var folders=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{Title="Choose library backup folder",AllowMultiple=false});
        if(folders.Count==0)return;
        string folder=folders[0].TryGetLocalPath()??throw new IOException("Choose a local folder.");
        RequireWritable();active=new CancellationTokenSource();
        try{
            string path=await Task.Run(()=>LibraryRecovery.CreateBackup(library,folder));
            status.Text="Library backup saved: "+path;
        }finally{active.Dispose();active=null;}
    }
    private async Task RestoreLibrary()
    {
        if(lockFailed)throw new InvalidOperationException("Close the other application instance before restoring.");
        if(active!=null)throw new InvalidOperationException("Another operation is running.");
        string? path=await PickXml("Select library backup",new[]{"*.json"});
        if(path==null)return;
        if(active!=null)throw new InvalidOperationException("Another operation is running.");
        active=new CancellationTokenSource();
        try{
            var candidate=await Task.Run(()=>LibraryRecovery.ReadValidated(path));
            var confirm=new Window{Title="Restore library snapshot",Width=620,Height=240,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var panel=new StackPanel{Margin=new Thickness(16),Spacing=12};
            panel.Children.Add(new TextBlock{Text=$"Replace the current library with {candidate.Books.Count:N0} comics, {candidate.Lists.Count} lists and {candidate.DataRules.Count} presets? The current database file will be backed up first. Comic archives are not modified.",TextWrapping=TextWrapping.Wrap});
            var go=new Button{Content="Restore library and preserve current database"};go.Click+=(_,_)=>confirm.Close(true);
            panel.Children.Add(go);confirm.Content=panel;
            if(!await confirm.ShowDialog<bool>(this))return;
            library=await Task.Run(()=>LibraryRecovery.Restore(candidate,libraryPath,Path.Combine(Path.GetDirectoryName(libraryPath)!,"recovery")));
            loadFailed=false;ReloadLists();ReloadWorkspaces(null);RebuildBrowserColumns();RebuildFacets();Refresh();
            status.Text=$"Restored {library.Books.Count:N0} comics. Previous database preserved in recovery folder.";
        }finally{active.Dispose();active=null;}
    }

    private async Task<string?> PickXml(string title, string[] patterns)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = title, AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType("ComicRack files") { Patterns = patterns } } });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private async Task ImportDatabase()
    {
        RequireWritable();
        string? source = await PickXml("Select ComicRack database XML or ZIP backup", new[] { "*.xml", "*.zip", "*.bak" });
        if (source == null) return;
        var windows = new TextBox { Watermark = @"Original Windows library root, e.g. D:\Comics" };
        var linux = new TextBox { Watermark = "Linux library root, e.g. /home/user/Comics" };
        var go = new Button { Content = "Import into local library" };
        var dialog = new Window { Title = "Map existing ComicRack paths", Width = 620, Height = 250, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = "The original database is read-only. Enter both roots to remap files, or leave both blank to preserve paths.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(windows); panel.Children.Add(linux); panel.Children.Add(go); dialog.Content = panel;
        go.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(this)) return;
        if (string.IsNullOrWhiteSpace(windows.Text) != string.IsNullOrWhiteSpace(linux.Text))
            throw new ArgumentException("Provide both roots or neither.");
        if (!string.IsNullOrWhiteSpace(linux.Text) && !Path.IsPathFullyQualified(linux.Text))
            throw new ArgumentException("Linux root must be an absolute path.");
        RequireWritable(); active = new CancellationTokenSource();
        try
        {
            var imported = await Task.Run(() => ComicRackImport.ImportDatabase(source, windows.Text ?? "", linux.Text ?? "", active.Token), active.Token);
            var paths = library.Books.ToDictionary(x => x.Path, StringComparer.Ordinal);
            var ids = library.Books.ToDictionary(x => x.Id);
            var remap = new Dictionary<Guid,Guid>();
            int added = 0;
            foreach (var book in imported.Books)
            {
                if (paths.TryGetValue(book.Path, out var old)) { remap[book.Id] = old.Id; old.OriginalXml ??= book.OriginalXml; continue; }
                if (ids.TryGetValue(book.Id, out var existing)) { remap[book.Id] = existing.Id; continue; }
                library.Books.Add(book); paths.Add(book.Path,book); ids.Add(book.Id,book); added++;
            }
            foreach (var item in imported.Lists)
            {
                item.BookIds = item.BookIds.Select(id => remap.GetValueOrDefault(id,id)).ToList();
                item.FilteredIds=item.FilteredIds.Select(id=>remap.GetValueOrDefault(id,id)).Distinct().ToList();
                if (!library.Lists.Any(x => x.Id == item.Id)) library.Lists.Add(item);
            }
            Save(); ReloadLists(); Refresh();
            status.Text = $"Imported {added} books; {imported.Lists.Count} list definitions; {imported.Warnings.Count} warnings. " +
                string.Join(" | ", imported.Warnings.Take(3));
        }
        finally { active.Dispose(); active = null; }
    }

    private async Task ExportList()
    {
        if(savedLists.SelectedItem is not SavedComicList selected)throw new InvalidOperationException("Choose a saved list.");
        var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{Title="Export resolved ComicRack reading list",SuggestedFileName="reading-list.cbl",DefaultExtension="cbl",FileTypeChoices=new[]{new FilePickerFileType("ComicRack reading list"){Patterns=new[]{"*.cbl"}}}});
        if(file==null)return;
        string path=file.TryGetLocalPath()??throw new IOException("Choose a local file.");
        ComicRackImport.ExportReadingList(path,selected,library.Books,library.Lists);
        status.Text="Exported reading list snapshot: "+path;
    }

    private async Task ImportList()
    {
        RequireWritable();
        var path = await PickXml("Select ComicRack reading list", new[] { "*.cbl", "*.xml" });
        if (path == null) return;
        RequireWritable();
        var result = await Task.Run(() => ComicRackImport.ImportReadingList(path, library.Books.ToArray()));
        library.Lists.Add(result.List); Save(); ReloadLists(); savedLists.SelectedItem = result.List;
        status.Text = $"Imported {result.List.BookIds.Count} list entries; {result.Warnings.Count} warnings. " + string.Join(" | ", result.Warnings.Take(3));
    }

    private async Task AddToList()
    {
        RequireWritable();
        var selected = Selected();
        if (selected.Length == 0) throw new InvalidOperationException("Select comics first.");
        var lists = library.Lists.Where(l => l.IsStatic).ToArray();
        if (lists.Length == 0) throw new InvalidOperationException("Create a reading list first.");
        var choice = new ComboBox { ItemsSource = lists, SelectedIndex = 0 };
        var button = new Button { Content = "Add comics" };
        var dialog = new Window { Title = "Add to reading list", Width = 400, Height = 160, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(choice); panel.Children.Add(button); dialog.Content = panel;
        button.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(this) || choice.SelectedItem is not SavedComicList target) return;
        foreach (var book in selected) if (!target.BookIds.Contains(book.Id)) target.BookIds.Add(book.Id);
        Save(); Refresh();
    }
    private SavedComicList RequireStaticList() =>
        savedLists.SelectedItem is SavedComicList { IsStatic: true } target ?
            target : throw new InvalidOperationException("Select a regular reading list first.");
    private Task RemoveFromList()
    {
        RequireWritable();
        var target = RequireStaticList();
        var ids = Selected().Select(b => b.Id).ToHashSet();
        target.BookIds.RemoveAll(ids.Contains);
        Save(); Refresh(); return Task.CompletedTask;
    }
    private Task MoveInList(int direction)
    {
        RequireWritable();
        var target = RequireStaticList();
        var selected = Selected();
        if (selected.Length != 1) throw new InvalidOperationException("Select exactly one comic to move.");
        int old = target.BookIds.IndexOf(selected[0].Id), next = old + direction;
        if (old >= 0 && next >= 0 && next < target.BookIds.Count)
        {
            (target.BookIds[old],target.BookIds[next]) = (target.BookIds[next],target.BookIds[old]);
            Save(); Refresh(); list.SelectedItem = selected[0];
        }
        return Task.CompletedTask;
    }
    private Task SetSmartExclusions(bool hide)
    {
        RequireWritable();
        if(savedLists.SelectedItem is not SavedComicList {Smart:true,UnsupportedReason:null} target)
            throw new InvalidOperationException("Select a supported smart list.");
        var old=target.FilteredIds.ToList();
        if(hide){var ids=Selected().Select(b=>b.Id).ToArray();if(ids.Length==0)throw new InvalidOperationException("Select comics to hide.");target.FilteredIds=old.Concat(ids).Distinct().ToList();}
        else target.FilteredIds=[];
        try{Save();}catch{target.FilteredIds=old;throw;}
        Refresh();return Task.CompletedTask;
    }
    private async Task EditListFolder(SavedComicList? existing)
    {
        RequireWritable();
        if(existing!=null&&existing.FolderMode==null)throw new InvalidOperationException("Select a list folder.");
        var parented=library.Lists.Where(l=>l.Id!=existing?.Id).SelectMany(l=>l.ChildListIds).ToHashSet();
        var choices=library.Lists.Where(l=>l.Id!=existing?.Id&&!parented.Contains(l.Id)).ToArray();
        var selection=new ListBox{ItemsSource=choices,SelectionMode=SelectionMode.Multiple};
        foreach(var child in choices.Where(l=>existing?.ChildListIds.Contains(l.Id)==true))selection.SelectedItems?.Add(child);
        var name=new TextBox{Text=existing?.Name??"",Watermark="Folder name"};
        var mode=new ComboBox{ItemsSource=new[]{"Or","And","Empty"},SelectedItem=existing?.FolderMode??"Or"};
        var note=new TextBlock{Text="Select ungrouped lists or existing children. Unselected children return to the top level. Or combines all comics; And requires membership in every child.",TextWrapping=TextWrapping.Wrap};
        var save=new Button{Content="Save folder"};
        var dialog=new Window{Title="Reading-list folder",Width=760,Height=570,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var header=new StackPanel{Spacing=7};header.Children.Add(note);header.Children.Add(name);header.Children.Add(mode);header.Children.Add(save);
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);dock.Children.Add(selection);dialog.Content=dock;
        SavedComicList? result=null;
        save.Click+=(_,_)=>{
            try{
                if(string.IsNullOrWhiteSpace(name.Text))throw new ArgumentException("Enter a folder name.");
                var ids=selection.SelectedItems?.OfType<SavedComicList>().Select(l=>l.Id).ToHashSet()??new HashSet<Guid>();
                var ordered=choices.Where(l=>ids.Contains(l.Id)).Select(l=>l.Id).ToList();
                result=new SavedComicList{Id=existing?.Id??Guid.NewGuid(),Name=name.Text,FolderMode=(string?)mode.SelectedItem??"Or",ChildListIds=ordered,OriginalXml=existing?.OriginalXml};
                var graph=library.Lists.Where(l=>l.Id!=result.Id).Append(result).ToDictionary(l=>l.Id);
                var visiting=new HashSet<Guid>();var done=new HashSet<Guid>();
                void Validate(Guid id){
                    if(done.Contains(id))return;
                    if(!visiting.Add(id)||visiting.Count>64)throw new InvalidOperationException("Circular or excessively deep folder dependency.");
                    if(graph.TryGetValue(id,out var entry)){
                        foreach(var child in entry.ChildListIds)Validate(child);
                        if(entry.BaseListId!=Guid.Empty)Validate(entry.BaseListId);
                    }
                    visiting.Remove(id);done.Add(id);
                }
                Validate(result.Id);dialog.Close(true);
            }catch(Exception ex){note.Text=ex.Message;}
        };
        if(!await dialog.ShowDialog<bool>(this)||result==null)return;
        RequireWritable();var before=library.Lists.ToList();
        if(existing!=null)library.Lists.Remove(existing);
        library.Lists.Add(result);
        try{Save();}catch{library.Lists=before;throw;}
        collapsedFolders.Remove(result.Id);ReloadLists();savedLists.SelectedItem=result;
    }
    private async Task DeleteList()
    {
        RequireWritable();
        if (savedLists.SelectedItem is not SavedComicList target) throw new InvalidOperationException("Select a saved list.");
        var confirm = new Window { Title = "Delete list", Width = 460, Height = 170, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "Delete the list " + target.Name + "? Comic files will not be deleted.", TextWrapping = TextWrapping.Wrap });
        var button = new Button { Content = "Delete list only" };
        button.Click += (_, _) => confirm.Close(true); panel.Children.Add(button); confirm.Content = panel;
        if (!await confirm.ShowDialog<bool>(this)) return;
        if(library.Lists.Any(l=>l.Id!=target.Id&&(l.BaseListId==target.Id||l.ChildListIds.Contains(target.Id))))
            throw new InvalidOperationException("This list is referenced by a folder or smart list. Remove the dependency first.");
        library.Lists.Remove(target); Save(); ReloadLists(); Refresh();
    }

    private async Task NewList(bool smart)
    {
        RequireWritable();
        if (smart) { await EditSmartList(null); return; }
        var selected = Selected();
        if (selected.Length == 0) throw new InvalidOperationException("Select comics for the reading list.");
        var name = new TextBox { Watermark = "List name" };
        var go = new Button { Content = "Create list" };
        var dialog = new Window { Title = "New reading list", Width = 420, Height = 160, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        panel.Children.Add(name); panel.Children.Add(go); dialog.Content = panel;
        go.Click += (_,_)=>dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(this)) return;
        if (string.IsNullOrWhiteSpace(name.Text)) throw new ArgumentException("List name required.");
        var entry = new SavedComicList { Name = name.Text, BookIds = selected.Select(x=>x.Id).ToList() };
        library.Lists.Add(entry); Save(); ReloadLists(); savedLists.SelectedItem = entry;
    }
    private async Task EditSmartList(SavedComicList? existing)
    {
        RequireWritable();
        if(existing!=null&&(!existing.Smart||existing.UnsupportedReason!=null))
            throw new InvalidOperationException("Choose a supported smart list.");
        var name=new TextBox{Text=existing?.Name??"",Watermark="List name"};
        var limit=new TextBox{Text=(existing?.MaxResults??0).ToString(),Watermark="Maximum results (0 = unlimited)"};
        var baseChoices=new[]{new SavedComicList{Id=Guid.Empty,Name="All library books"}}.Concat(library.Lists.Where(l=>l.Id!=existing?.Id&&l.UnsupportedReason==null)).ToArray();
        var baseList=new ComboBox{ItemsSource=baseChoices,SelectedItem=baseChoices.FirstOrDefault(l=>l.Id==(existing?.BaseListId??Guid.Empty))??baseChoices[0]};
        var inverse=new CheckBox{Content="Exclude books in base list",IsChecked=existing?.NotInBaseList==true};
        var limitUnit=new ComboBox{ItemsSource=new[]{"Count","MB","GB"},SelectedItem=existing?.LimitUnit??"Count"};
        var limitOrder=new ComboBox{ItemsSource=new[]{"Series","Position","Random"},SelectedItem=existing?.LimitRandom==true?"Random":existing?.LimitByPosition==true?"Position":"Series"};
        int seed=existing?.LimitSeed??0;
        var shuffle=new Button{Content="Generate new random seed"};
        shuffle.Click+=(_,_)=>{seed=Random.Shared.Next(1,int.MaxValue);shuffle.Content="New random seed selected";};
        var rootEditor=BuildGroup(existing?.Rules??new List<ComicRule>{new()},existing?.MatchAny==true,false,0,true);
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var save=new Button{Content="Save smart list"};
        var dialog=new Window{Title=existing==null?"New smart list":"Edit smart list",Width=1100,Height=700,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        SavedComicList? result=null;
        save.Click+=(_,_)=>{
            try{
                if(string.IsNullOrWhiteSpace(name.Text))throw new ArgumentException("Enter a list name.");
                if(!int.TryParse(limit.Text,out int max)||max<0)throw new ArgumentException("Maximum results must be a nonnegative integer.");
                var group=rootEditor.Read();group.Validate();
                result=new SavedComicList{Id=existing?.Id??Guid.NewGuid(),Name=name.Text,Smart=true,MatchAny=group.MatchAny,Rules=group.Children!,MaxResults=max,OriginalXml=existing?.OriginalXml,BaseListId=(baseList.SelectedItem as SavedComicList)?.Id??Guid.Empty,NotInBaseList=inverse.IsChecked==true,LimitByPosition=(string?)limitOrder.SelectedItem=="Position",LimitRandom=(string?)limitOrder.SelectedItem=="Random",LimitUnit=(string?)limitUnit.SelectedItem??"Count",LimitSeed=seed==0?Random.Shared.Next(1,int.MaxValue):seed,FilteredIds=existing?.FilteredIds.ToList()??[],ShowFiltered=existing?.ShowFiltered==true};
                _=result.Resolve(library.Books,library.Lists.Where(l=>l.Id!=result.Id).Append(result)).ToArray();
                dialog.Close(true);
            }catch(Exception ex){message.Text=ex.Message;}
        };
        var panel=new StackPanel{Margin=new Thickness(16),Spacing=10};
        panel.Children.Add(name);panel.Children.Add(new TextBlock{Text="Maximum results (0 = unlimited)"});panel.Children.Add(limit);
        panel.Children.Add(new TextBlock{Text="Base list"});panel.Children.Add(baseList);panel.Children.Add(inverse);
        panel.Children.Add(new TextBlock{Text="Limit unit and ordering"});panel.Children.Add(limitUnit);panel.Children.Add(limitOrder);panel.Children.Add(shuffle);
        panel.Children.Add(rootEditor.View);panel.Children.Add(message);panel.Children.Add(save);
        dialog.Content=new ScrollViewer{Content=panel,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};
        if(!await dialog.ShowDialog<bool>(this)||result==null)return;
        if(existing!=null)library.Lists.Remove(existing);
        library.Lists.Add(result);Save();ReloadLists();savedLists.SelectedItem=result;
    }
    private sealed record RuleEditor(Control View,Func<ComicRule> Read);
    private static RuleEditor BuildGroup(IEnumerable<ComicRule> rules,bool any,bool negate,int depth,bool root=false)
    {
        var container=new StackPanel{Spacing=8,Margin=new Thickness(root?0:14,4,0,4)};
        var header=new WrapPanel{Orientation=Orientation.Horizontal};
        var mode=new ComboBox{ItemsSource=new[]{"Match all (AND)","Match any (OR)"},SelectedIndex=any?1:0};
        var not=new CheckBox{Content="Not group",IsChecked=negate,IsVisible=!root};
        header.Children.Add(mode);header.Children.Add(not);container.Children.Add(header);
        var children=new StackPanel{Spacing=6};container.Children.Add(children);
        var editors=new List<RuleEditor>();
        void Add(ComicRule rule)
        {
            RuleEditor editor=rule.Children!=null?BuildGroup(rule.Children,rule.MatchAny,rule.Negate,depth+1):BuildLeaf(rule);
            var row=new DockPanel{LastChildFill=true};
            var remove=new Button{Content="Remove",Margin=new Thickness(4)};
            DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);row.Children.Add(editor.View);
            editors.Add(editor);children.Children.Add(row);
            remove.Click+=(_,_)=>{editors.Remove(editor);children.Children.Remove(row);};
        }
        foreach(var rule in rules)Add(rule);
        var buttons=new WrapPanel{Orientation=Orientation.Horizontal};
        var leaf=new Button{Content="+ Rule",Margin=new Thickness(4)};
        leaf.Click+=(_,_)=>Add(new ComicRule());buttons.Children.Add(leaf);
        var group=new Button{Content="+ Group",IsEnabled=depth<15,Margin=new Thickness(4)};
        group.Click+=(_,_)=>Add(new ComicRule{Children=new(){new ComicRule()}});
        buttons.Children.Add(group);container.Children.Add(buttons);
        return new(container,()=>new ComicRule{Children=editors.Select(e=>e.Read()).ToList(),MatchAny=mode.SelectedIndex==1,Negate=not.IsChecked==true&&!root});
    }
    private static RuleEditor BuildLeaf(ComicRule rule)
    {
        var field=new ComboBox{ItemsSource=ComicRule.Fields,SelectedItem=rule.Field};
        var op=new ComboBox{ItemsSource=ComicRule.Operators,SelectedItem=rule.Operator};
        var v1=new TextBox{Text=rule.Value,Watermark="Value",MinWidth=90};
        var v2=new TextBox{Text=rule.Value2,Watermark="Upper bound",MinWidth=90};
        var neg=new CheckBox{Content="Not",IsChecked=rule.Negate};
        var cs=new CheckBox{Content="Case",IsChecked=!rule.IgnoreCase};
        var custom=new TextBox{Text=rule.CustomValueName,Watermark="Custom field name",MinWidth=120,IsVisible=rule.Field=="CustomValue"};
        field.SelectionChanged+=(_,_)=>custom.IsVisible=(string?)field.SelectedItem=="CustomValue";
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions("135,140,*,*,*,60,60"),MinWidth=660};
        Control[] controls=[field,op,v1,v2,custom,neg,cs];
        for(int i=0;i<controls.Length;i++){Grid.SetColumn(controls[i],i);row.Children.Add(controls[i]);}
        return new(row,()=>new ComicRule{Field=(string)field.SelectedItem!,Operator=(string)op.SelectedItem!,Value=v1.Text??"",Value2=v2.Text??"",CustomValueName=(string?)field.SelectedItem=="CustomValue"?custom.Text:null,MissingNumericAsMinusOne=(string?)field.SelectedItem==rule.Field&&rule.MissingNumericAsMinusOne,Negate=neg.IsChecked==true,IgnoreCase=cs.IsChecked!=true});
    }

    private async Task ManageScanFolders()
    {
        RequireWritable();
        var window=new Window{Title="Managed scan folders",Width=780,Height=480,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var pending=library.ScanRoots.ToList();
        var dock=new DockPanel{Margin=new Thickness(12)};
        var note=new TextBlock{Text="Removing a scan folder stops future rescans of that folder. It does not remove comic records or delete files.",TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(note,Dock.Top);dock.Children.Add(note);
        var paths=new ListBox{SelectionMode=SelectionMode.Multiple,ItemsSource=pending.ToArray()};
        var bar=new WrapPanel{Orientation=Orientation.Horizontal};
        var remove=new Button{Content="Remove selected folders",Margin=new Thickness(4)};
        remove.Click+=(_,_)=>{foreach(var path in paths.SelectedItems?.OfType<string>().ToArray()??[])pending.Remove(path);paths.ItemsSource=pending.ToArray();};
        var save=new Button{Content="Save folder list",Margin=new Thickness(4)};
        save.Click+=(_,_)=>window.Close(true);
        bar.Children.Add(remove);bar.Children.Add(save);
        DockPanel.SetDock(bar,Dock.Bottom);dock.Children.Add(bar);dock.Children.Add(paths);window.Content=dock;
        if(!await window.ShowDialog<bool>(this))return;
        RequireWritable();var old=library.ScanRoots;library.ScanRoots=pending;
        try{Save();}catch{library.ScanRoots=old;throw;}
        status.Text=$"{pending.Count} scan folders configured.";
    }
    private async Task Scan()
    {
        RequireWritable();
        var folders=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{AllowMultiple=true,Title="Select comic library folders"});
        var paths=folders.Select(f=>f.TryGetLocalPath()).OfType<string>().Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToArray();
        if(paths.Length==0)return;
        await RunScan(paths,false,true);
    }
    private Task Rescan(bool force)
    {
        RequireWritable();
        if(library.ScanRoots.Count==0)throw new InvalidOperationException("Add a library folder first.");
        return RunScan(library.ScanRoots.ToArray(),force,false);
    }
    private async Task RunScan(string[] roots,bool force,bool remember)
    {
        RequireWritable();active=new CancellationTokenSource();
        ScanReport? report=null;
        try{
            report=await IncrementalScan.RunAsync(roots,library.Books,force,new Progress<ScanProgress>(p=>status.Text=$"Scanning {p.Seen:N0} comics — {p.Reused:N0} unchanged, {p.Inspected:N0} inspected"),active.Token);
            library.Merge(report.Changed);
            if(remember)library.ScanRoots=library.ScanRoots.Concat(roots).Distinct(StringComparer.Ordinal).ToList();
            Save();
        }finally{active.Dispose();active=null;Refresh();}
        if(report!=null)status.Text=$"Scan complete: {report.Progress.Seen:N0} comics; {report.Progress.Reused:N0} unchanged; {report.Progress.Inspected:N0} inspected. Missing records retained.";
    }

    private Task SelectAllVisible()
    {
        if(list.SelectedItems!=null)
        {
            list.SelectedItems.Clear();
            foreach(var item in list.ItemsSource?.OfType<LibraryBook>()??[])list.SelectedItems.Add(item);
        }
        return Task.CompletedTask;
    }
    private async Task ShowStatistics()
    {
        var books=library.Books;
        var lines=new List<string>{
            $"Comics: {books.Count:N0}",$"Read: {books.Count(b=>b.Read):N0}",$"Unread: {books.Count(b=>!b.Read):N0}",
            $"Series / volume groups: {BrowserGroups.Create(books,true).Count:N0}",$"Saved lists: {library.Lists.Count:N0}",
            $"Library folders: {library.ScanRoots.Count:N0}",$"Scan errors: {books.Count(b=>b.ScanError!=null):N0}","", "Archive extensions:"};
        lines.AddRange(books.GroupBy(b=>Path.GetExtension(b.Path).ToLowerInvariant()).OrderByDescending(g=>g.Count()).Select(g=>$"{g.Key}: {g.Count():N0}"));
        var window=new Window{Title="Library statistics",Width=550,Height=520,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=new ScrollViewer{Content=new TextBlock{Text=string.Join("\n",lines),Margin=new Thickness(18),TextWrapping=TextWrapping.Wrap}}};
        await window.ShowDialog(this);
    }
    private async Task RemoveSelectedRecords()
    {
        RequireWritable();var selected=Selected();
        if(selected.Length==0)throw new InvalidOperationException("Select comics to remove from the library.");
        var dialog=new Window{Title="Remove library records",Width=580,Height=220,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new StackPanel{Margin=new Thickness(16),Spacing=12};
        panel.Children.Add(new TextBlock{Text=$"Remove {selected.Length:N0} records and their reading-list references? Comic files will NOT be deleted. Scanning again may add them back. A library backup will be created first.",TextWrapping=TextWrapping.Wrap});
        var go=new Button{Content="Remove records only"};go.Click+=(_,_)=>dialog.Close(true);panel.Children.Add(go);dialog.Content=panel;
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();LibraryRecovery.CreateBackup(library,Path.Combine(Path.GetDirectoryName(libraryPath)!,"recovery"));
        int count=LibraryMaintenance.RemoveRecords(library,selected.Select(b=>b.Id));Save();Refresh();status.Text=$"Removed {count} records. Files unchanged.";
    }
    private async Task VerifyArchives()
    {
        if(active!=null)throw new InvalidOperationException("Another operation is running.");
        var selected=Selected();
        if(selected.Length==0)throw new InvalidOperationException("Select comics to verify.");
        active=new CancellationTokenSource();
        try{
            var results=new List<ArchiveVerificationResult>();
            foreach(var book in selected){
                active.Token.ThrowIfCancellationRequested();
                status.Text=$"Verifying {results.Count+1:N0} / {selected.Length:N0}: {Path.GetFileName(book.Path)}";
                results.Add(await Task.Run(()=>ArchiveVerification.Verify(book.Path,active.Token),active.Token));
            }
            var report=new Window{Title="Archive integrity report",Width=920,Height=620,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var panel=new DockPanel{Margin=new Thickness(12)};
            var header=new TextBlock{Text=$"{results.Count(r=>r.Success):N0} readable; {results.Count(r=>!r.Success):N0} failed. ZIP and RAR CRCs checked, other archive lengths checked, PDF pages rendered. No files modified.",TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
            panel.Children.Add(new ListBox{ItemsSource=results.Select(r=>r.Success?$"OK — {r.Path} — {r.Entries} entries, {r.Bytes:N0} bytes":$"FAILED — {r.Path} — {r.Error}").ToArray()});
            report.Content=panel;await report.ShowDialog(this);
            status.Text=$"Verification finished: {results.Count(r=>!r.Success)} failure(s).";
        }finally{active.Dispose();active=null;}
    }

    private async Task FindMissing()
    {
        RequireWritable();active=new CancellationTokenSource();
        try{
            status.Text="Checking library paths…";
            var missing=await LibraryMaintenance.FindMissingAsync(library.Books,active.Token);
            if(missing.Count==0){status.Text="No inaccessible or missing comic paths found.";return;}
            var report=new Window{Title="Missing or inaccessible comics",Width=850,Height=580,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var panel=new DockPanel{Margin=new Thickness(12)};
            var heading=new TextBlock{Text=$"{missing.Count:N0} paths are missing or inaccessible. Offline drives can cause this. No records will be removed automatically.",TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(heading,Dock.Top);panel.Children.Add(heading);
            var locate=new Button{Content="Search a replacement folder"};locate.Click+=(_,_)=>report.Close(true);
            DockPanel.SetDock(locate,Dock.Bottom);panel.Children.Add(locate);
            panel.Children.Add(new ListBox{ItemsSource=missing.Select(b=>b.Path).ToArray()});report.Content=panel;
            if(!await report.ShowDialog<bool>(this))return;
            var folders=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{Title="Search for relocated comics",AllowMultiple=false});
            if(folders.Count==0)return;
            var root=folders[0].TryGetLocalPath()??throw new IOException("Choose a local folder.");
            var plans=await LibraryMaintenance.PlanRelocationAsync(missing,root,active.Token);
            var review=new Window{Title="Review candidate paths",Width=1000,Height=650,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var dock=new DockPanel{Margin=new Thickness(12)};
            var note=new TextBlock{Text="Candidates match by unique filename only, not by content hash. Select only paths you recognize as the correct comics. No files are modified.",TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(note,Dock.Top);dock.Children.Add(note);
            var choices=new ListBox{SelectionMode=SelectionMode.Multiple,ItemsSource=plans.Where(p=>p.Error==null).Select(p=>new RelocationChoice(p)).ToArray()};
            var go=new Button{Content="Relink selected candidates",IsEnabled=false};
            choices.SelectionChanged+=(_,_)=>go.IsEnabled=(choices.SelectedItems?.Count??0)>0;
            go.Click+=(_,_)=>review.Close(true);
            DockPanel.SetDock(go,Dock.Bottom);dock.Children.Add(go);
            var unresolved=new TextBlock{Text=$"{plans.Count(p=>p.Error!=null):N0} unresolved/ambiguous matches excluded.",TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(unresolved,Dock.Bottom);dock.Children.Add(unresolved);dock.Children.Add(choices);review.Content=dock;
            if(!await review.ShowDialog<bool>(this))return;
            LibraryRecovery.CreateBackup(library,Path.Combine(Path.GetDirectoryName(libraryPath)!,"recovery"));
            int count=0;var errors=new List<string>();
            foreach(var choice in choices.SelectedItems?.OfType<RelocationChoice>()??[]){
                try{LibraryMaintenance.ApplyRelocation(library,choice.Plan);count++;}
                catch(Exception ex){errors.Add(ex.Message);}
            }
            Save();Refresh();status.Text=$"Relinked {count}; {errors.Count} failed. "+string.Join(" | ",errors.Take(3));
        }finally{active.Dispose();active=null;}
    }
    private sealed record RelocationChoice(Relocation Plan)
    {
        public override string ToString()=>Plan.OldPath+" → "+Plan.NewPath;
    }

    private async Task BrowseCovers()
    {
        if(active!=null)throw new InvalidOperationException("Another library operation is running.");
        var visible=list.ItemsSource?.OfType<LibraryBook>().ToArray()??[];
        if(visible.Length==0)throw new InvalidOperationException("No comics match the current library filters.");
        var group=await new CoverBrowserWindow(visible).ShowDialog<BrowserGroup?>(this);
        if(group==null)return;
        var ids=group.Books.Select(b=>b.Id).ToHashSet();
        if(list.SelectedItems!=null)
        {
            list.SelectedItems.Clear();
            foreach(var book in visible.Where(b=>ids.Contains(b.Id)))list.SelectedItems.Add(book);
        }
        list.ScrollIntoView(group.Cover);
        status.Text=$"{group.Books.Count} comic(s) selected from {group.Label}.";
    }

    private async Task ConvertArchives()
    {
        RequireWritable();
        var books=Selected();
        if(books.Length==0)throw new InvalidOperationException("Select one or more comics.");
        var folders=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions {Title="Choose destination for CBZ copies",AllowMultiple=false});
        if(folders.Count==0)return;
        string root=folders[0].TryGetLocalPath()??throw new IOException("Choose a local folder.");
        var plans=books.Select(b=>(Book:b,Destination:Path.Combine(root,Path.GetFileNameWithoutExtension(b.Path)+".cbz"))).ToArray();
        var review=new Window {Title="Convert archives to CBZ copies",Width=850,Height=500,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel {Margin=new Thickness(12)};
        var label=new TextBlock {Text="Originals remain unchanged. Existing destinations and unsafe archives will be skipped. PDFs are rendered into PNG pages. Output archives are verified before publishing.",TextWrapping=TextWrapping.Wrap};
        var includeMetadata=new CheckBox{Content="Embed supported local metadata overrides in new CBZ copies",IsChecked=true};
        var conversionHeader=new StackPanel{Spacing=6};conversionHeader.Children.Add(label);conversionHeader.Children.Add(includeMetadata);
        DockPanel.SetDock(conversionHeader,Dock.Top);dock.Children.Add(conversionHeader);
        var go=new Button {Content="Convert copies"};go.Click+=(_,_)=>review.Close(true);
        DockPanel.SetDock(go,Dock.Bottom);dock.Children.Add(go);
        dock.Children.Add(new ListBox {ItemsSource=plans.Select(x=>x.Book.Path+" → "+x.Destination).ToArray()});review.Content=dock;
        if(!await review.ShowDialog<bool>(this))return;
        RequireWritable();active=new CancellationTokenSource();
        int done=0;var errors=new List<string>();
        try{
            foreach(var plan in plans){
                active.Token.ThrowIfCancellationRequested();
                try{
                    var patch=includeMetadata.IsChecked==true?MetadataSync.Prepare(plan.Book):null;
                    await Task.Run(()=>ArchiveConverter.ConvertToCbz(plan.Book.Path,plan.Destination,active.Token,patch),active.Token);
                    done++;
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){errors.Add(Path.GetFileName(plan.Book.Path)+": "+ex.Message);}
                status.Text=$"Converted {done}; failed {errors.Count}.";
            }
            status.Text=$"Converted {done}; failed {errors.Count}. "+string.Join(" | ",errors.Take(3));
        }finally{active.Dispose();active=null;}
    }

    private async Task ImportOrganizerProfile()
    {
        RequireWritable();
        var path=await PickXml("Select original Library Organizer profile",new[]{"*.lop","*.xml","*.dat"});
        if(path==null)return;
        var imported=await Task.Run(()=>LegacyOrganizerImport.Import(path));
        var choice=new ComboBox{ItemsSource=imported,SelectedIndex=0};
        var explanation=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var accept=new Button{Content="Use converted naming template"};
        void Update(){
            var selected=choice.SelectedItem as LegacyOrganizerTemplate;
            explanation.Text=selected?.Error??(selected?.Template==null?"Select a profile.":selected.Template+"\n\n"+(selected.Filter?.ToString()??"No supported metadata exclusion rules."));
            accept.IsEnabled=selected?.Template!=null;
        }
        choice.SelectionChanged+=(_,_)=>Update();Update();
        var dialog=new Window{Title="Import original Organizer naming pattern",Width=760,Height=420,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new StackPanel{Margin=new Thickness(16),Spacing=12};
        panel.Children.Add(new TextBlock{Text="Naming and supported metadata exclusions only: original destination, folder exclusions and move/delete options are NOT imported. Supported required-field rules are enforced. Supported replacement maps, spacing and month labels are imported with native path sanitization. Optional fields, literal and limited regex conditions, missing-field conditions and simple empty-field defaults are supported; complex regex syntax and empty-folder behavior may differ. Review every planned path with the native Organizer before copying. No files will be moved or copied by importing.",TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(choice);panel.Children.Add(explanation);panel.Children.Add(accept);
        accept.Click+=(_,_)=>dialog.Close(true);dialog.Content=panel;
        if(!await dialog.ShowDialog<bool>(this)||choice.SelectedItem is not LegacyOrganizerTemplate {Template:not null} selectedProfile)return;
        RequireWritable();string? previous=library.OrganizerTemplate;var previousFilter=library.OrganizerImportedFilter;var previousProfiles=library.OrganizerProfiles;var previousFormatting=library.OrganizerFormatting;bool previousInPlace=library.OrganizerInPlace;
        var profile=new OrganizerProfile(selectedProfile.Name,selectedProfile.Template,library.OrganizerNumberCollisions,selectedProfile.Filter){Formatting=selectedProfile.Formatting,InPlace=selectedProfile.InPlace};
        if(previousProfiles.Any(p=>p.Name.Equals(profile.Name,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A profile with this name already exists. Remove it in Manage Organizer profiles before reimporting.");
        library.OrganizerProfiles=OrganizerProfile.Upsert(previousProfiles,profile);
        library.OrganizerTemplate=selectedProfile.Template;library.OrganizerImportedFilter=selectedProfile.Filter;library.OrganizerFormatting=selectedProfile.Formatting;library.OrganizerInPlace=selectedProfile.InPlace;
        try{Persist();}catch{library.OrganizerTemplate=previous;library.OrganizerImportedFilter=previousFilter;library.OrganizerProfiles=previousProfiles;library.OrganizerFormatting=previousFormatting;library.OrganizerInPlace=previousInPlace;throw;}
        status.Text="Imported naming pattern. Select comics and open Organizer to review destinations.";
    }

    private async Task ManageOrganizerProfiles()
    {
        RequireWritable();
        var working=library.OrganizerProfiles.ToList();
        var choice=new ComboBox{ItemsSource=working.ToArray(),SelectedIndex=working.Count==0?-1:0};
        var name=new TextBox{Watermark="Profile name"};
        var pattern=new TextBox{Text=library.OrganizerTemplate??LibraryOrganizer.DefaultTemplate};
        var number=new CheckBox{Content="Number filename collisions",IsChecked=library.OrganizerNumberCollisions};
        var inPlace=new CheckBox{Content="Rename in each comic's current folder",IsChecked=library.OrganizerInPlace};
        var preserveFilter=new CheckBox{Content="Keep selected profile's imported filter and formatting",IsChecked=true};
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var saveProfile=new Button{Content="Add / update named profile"};
        var delete=new Button{Content="Remove selected profile"};
        var done=new Button{Content="Save profiles"};
        void Load(){
            if(choice.SelectedItem is not OrganizerProfile p)return;
            name.Text=p.Name;pattern.Text=p.Template;number.IsChecked=p.NumberCollisions;inPlace.IsChecked=p.InPlace;
            note.Text=p.Filter?.ToString()??"No imported exclusion rules.";
        }
        void RefreshProfiles(string? selected){
            choice.ItemsSource=working.ToArray();
            choice.SelectedItem=working.FirstOrDefault(p=>p.Name==selected);
        }
        choice.SelectionChanged+=(_,_)=>Load();Load();
        saveProfile.Click+=(_,_)=>{
            try{
                var filter=preserveFilter.IsChecked==true?(choice.SelectedItem as OrganizerProfile)?.Filter:null;
                var p=new OrganizerProfile((name.Text??"").Trim(),pattern.Text??"",number.IsChecked==true,filter){Formatting=preserveFilter.IsChecked==true?(choice.SelectedItem as OrganizerProfile)?.Formatting:null,InPlace=inPlace.IsChecked==true};
                working=OrganizerProfile.Upsert(working,p);RefreshProfiles(p.Name);note.Text="Profile staged. Save profiles to keep it.";
            }catch(Exception ex){note.Text=ex.Message;}
        };
        delete.Click+=(_,_)=>{
            if(choice.SelectedItem is not OrganizerProfile p)return;
            working.Remove(p);RefreshProfiles(null);note.Text="Removal staged. Save profiles to keep it.";
        };
        var dialog=new Window{Title="Organizer profiles",Width=760,Height=510,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var form=new StackPanel{Margin=new Thickness(16),Spacing=10};
        form.Children.Add(new TextBlock{Text="Choose an existing profile or enter a new name. Changes affect naming only; no comic files are touched.",TextWrapping=TextWrapping.Wrap});
        foreach(var control in new Control[]{choice,name,pattern,number,inPlace,preserveFilter,saveProfile,delete,note,done})form.Children.Add(control);
        done.Click+=(_,_)=>dialog.Close(true);dialog.Content=new ScrollViewer{Content=form};
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();var previous=library.OrganizerProfiles;library.OrganizerProfiles=working;
        try{Persist();}catch{library.OrganizerProfiles=previous;throw;}
        status.Text=$"Saved {working.Count:N0} Organizer profiles.";
    }

    private async Task<Dictionary<OrganizerValueKey,string[]>?> ChooseOrganizerValues(IReadOnlyList<OrganizerValueGroup> groups)
    {
        var selections=groups.ToDictionary(g=>g.Key,g=>g.Values.ToArray());
        if(groups.All(g=>g.Values.Length<=1))return selections;
        var dialog=new Window{Title="Organizer — choose metadata values",Width=870,Height=620,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var header=new TextBlock{Text="All values are initially selected. Choose a group to exclude individual values. Selections apply only to this preview; no metadata is changed.",TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
        var go=new Button{Content="Use selections and preview"};go.Click+=(_,_)=>dialog.Close(true);
        DockPanel.SetDock(go,Dock.Bottom);dock.Children.Add(go);
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("*,*")};
        var groupList=new ListBox{ItemsSource=groups};grid.Children.Add(groupList);
        var values=new StackPanel{Spacing=5,Margin=new Thickness(12)};
        var scroll=new ScrollViewer{Content=values};Grid.SetColumn(scroll,1);grid.Children.Add(scroll);
        void Load(){
            values.Children.Clear();
            if(groupList.SelectedItem is not OrganizerValueGroup group)return;
            var chosen=selections[group.Key].ToHashSet(StringComparer.Ordinal);
            foreach(string value in group.Values){
                var check=new CheckBox{Content=value,IsChecked=chosen.Contains(value)};
                check.IsCheckedChanged+=(_,_)=>{
                    if(check.IsChecked==true)chosen.Add(value);else chosen.Remove(value);
                    selections[group.Key]=group.Values.Where(chosen.Contains).ToArray();
                };
                values.Children.Add(check);
            }
        }
        groupList.SelectionChanged+=(_,_)=>Load();groupList.SelectedIndex=0;
        dock.Children.Add(grid);dialog.Content=dock;
        return await dialog.ShowDialog<bool>(this)?selections:null;
    }

    private async Task Organize()
    {
        RequireWritable();
        var books=Selected();
        if(books.Length==0)throw new InvalidOperationException("Select comics to organize.");
        string root="";
        var template=new TextBox{Text=library.OrganizerTemplate??LibraryOrganizer.DefaultTemplate};
        var importedFilter=library.OrganizerImportedFilter;var importedFormatting=library.OrganizerFormatting;
        var formatNote=new TextBlock{Text=importedFormatting==null?"Native filename formatting":"Imported filename formatting is active.",TextWrapping=TextWrapping.Wrap};
        var applyImportedFilter=new CheckBox{Content=importedFilter?.ToString()??"No imported metadata exclusions",IsChecked=importedFilter!=null,IsEnabled=importedFilter!=null};
        var profileChoice=new ComboBox{ItemsSource=new object[]{"Last used settings"}.Concat(library.OrganizerProfiles.Cast<object>()).ToArray(),SelectedIndex=0};
        var eligibleLists=library.Lists.Where(l=>l.UnsupportedReason==null).ToArray();
        var listFilter=new ComboBox{ItemsSource=new object[]{"All selected comics"}.Concat(eligibleLists.Cast<object>()).ToArray(),SelectedIndex=0};
        var numberCollisions=new CheckBox{Content="Add numbered suffixes to conflicting destinations (never overwrite)",IsChecked=library.OrganizerNumberCollisions};
        var inPlace=new CheckBox{Content="Rename in each comic's current folder (filename-only pattern)",IsChecked=library.OrganizerInPlace};
        var relink=new CheckBox{Content="Point library records at verified new copies (retain originals)",IsChecked=false};
        var move=new CheckBox{Content="Recoverable move: also park original files after saving verified links",IsChecked=false};
        move.IsCheckedChanged+=(_,_)=>{if(move.IsChecked==true)relink.IsChecked=true;};
        relink.IsCheckedChanged+=(_,_)=>{if(relink.IsChecked!=true)move.IsChecked=false;};
        profileChoice.SelectionChanged+=(_,_)=>{
            var profile=profileChoice.SelectedItem as OrganizerProfile;
            template.Text=profile?.Template??library.OrganizerTemplate??LibraryOrganizer.DefaultTemplate;
            numberCollisions.IsChecked=profile?.NumberCollisions??library.OrganizerNumberCollisions;
            inPlace.IsChecked=profile?.InPlace??library.OrganizerInPlace;
            importedFilter=profile==null?library.OrganizerImportedFilter:profile.Filter;
            importedFormatting=profile==null?library.OrganizerFormatting:profile.Formatting;
            formatNote.Text=importedFormatting==null?"Native filename formatting":"Imported filename formatting is active.";
            applyImportedFilter.Content=importedFilter?.ToString()??"No imported metadata exclusions";
            applyImportedFilter.IsEnabled=importedFilter!=null;applyImportedFilter.IsChecked=importedFilter!=null;
        };
        var next=new Button{Content="Preview destinations"};
        var settings=new Window{Title="Library Organizer — naming pattern",Width=760,Height=570,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var form=new StackPanel{Spacing=12,Margin=new Thickness(16)};
        form.Children.Add(new TextBlock{Text="Use / between folders and metadata placeholders such as {Publisher}, {Series}, {Volume}, {Number}, {Year}, {Title}, {FileName}, or {Custom(Status)}. Use {Number:000} for zero-padded integer issues; non-integer issue identifiers are preserved. Optional affixes use {Title| - |}; {Title| - ||Untitled} also sets an empty-field fallback. Use {FirstLetter(Series)} to group by initial without articles, or {MonthName} for an English month; {StartYear}, {EndYear}, {FirstIssueNumber} and {LastIssueNumber} use the library series bounds. {Counter(1,1,3)} numbers the included selection in plan order. Imported patterns may contain literal conditions. The original extension is appended automatically.",TextWrapping=TextWrapping.Wrap});
        form.Children.Add(profileChoice);form.Children.Add(template);form.Children.Add(formatNote);form.Children.Add(new TextBlock{Text="Optional: restrict selected comics to a saved reading list"});form.Children.Add(listFilter);form.Children.Add(applyImportedFilter);form.Children.Add(numberCollisions);form.Children.Add(inPlace);form.Children.Add(relink);form.Children.Add(move);form.Children.Add(next);settings.Content=new ScrollViewer{Content=form};
        next.Click+=(_,_)=>settings.Close(true);
        if(!await settings.ShowDialog<bool>(this))return;
        if(relink.IsChecked==true&&LibraryOrganizer.HasParkedOriginals(library))
            throw new InvalidOperationException("Undo the previous recoverable relocation before replacing its journal. Copy-only organization is still available.");
        string selectedTemplate=template.Text??"";bool addSuffix=numberCollisions.IsChecked==true;
        bool renameInPlace=inPlace.IsChecked==true;
        if(renameInPlace&&selectedTemplate.Contains('/'))throw new ArgumentException("In-place naming requires a filename-only template.");
        if(!renameInPlace){
            var folders=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{AllowMultiple=false,Title="Choose a destination for organized copies"});
            if(folders.Count==0)return;
            root=folders[0].TryGetLocalPath()??throw new IOException("Choose a local folder.");
        }
        var chosenList=listFilter.SelectedItem as SavedComicList;
        bool useImportedFilter=applyImportedFilter.IsChecked==true;
        RequireWritable();active=new CancellationTokenSource();
        IReadOnlyList<OrganizePlan> plan;
        HashSet<Guid>? allowed=null;IReadOnlyList<OrganizerValueGroup> groups;
        try{
            groups=await Task.Run(()=>{
                active.Token.ThrowIfCancellationRequested();
                allowed=chosenList?.Resolve(library.Books,library.Lists).Select(b=>b.Id).ToHashSet();
                if(useImportedFilter&&importedFilter!=null){
                    var matches=books.Where(importedFilter.Includes).Select(b=>b.Id).ToHashSet();
                    if(allowed==null)allowed=matches;else allowed.IntersectWith(matches);
                }
                return LibraryOrganizer.ValueGroups(selectedTemplate,books.Where(b=>allowed==null||allowed.Contains(b.Id)),library.Books,active.Token);
            },active.Token);
        }finally{active.Dispose();active=null;}
        var selections=await ChooseOrganizerValues(groups);if(selections==null)return;
        RequireWritable();active=new CancellationTokenSource();
        try{plan=await Task.Run(()=>LibraryOrganizer.Plan(books,root,selectedTemplate,addSuffix,allowed,importedFormatting,library.Books,selections,renameInPlace),active.Token);}
        finally{active.Dispose();active=null;}
        bool recoverableMove=move.IsChecked==true;
        var preview=new Window{Title="Preview Organizer operation",Width=850,Height=550,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var header=new TextBlock{Text=recoverableMove?"Recoverable move: copy and verify, persist new library links, then park originals in hidden recovery files. Finalize separately to reclaim space.":relink.IsChecked==true?"Copies will be verified before relinking library records. Originals are retained; existing destinations are not overwritten.":"Copy and verify SHA-256: originals and library links stay unchanged.",TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
        var go=new Button{Content=$"{(recoverableMove?"Move (recoverable)":"Copy")} {plan.Count(p=>p.Error==null):N0} valid entries",IsEnabled=plan.Any(p=>p.Error==null)};go.Click+=(_,_)=>preview.Close(true);
        var exportPlan=new Button{Content="Export preview CSV"};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};buttons.Children.Add(go);buttons.Children.Add(exportPlan);
        exportPlan.Click+=async(_,_)=>{
            exportPlan.IsEnabled=false;go.IsEnabled=false;
            try{
                var target=await preview.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{Title="Export Organizer preview",SuggestedFileName="organizer-plan.csv",DefaultExtension="csv",FileTypeChoices=new[]{new FilePickerFileType("CSV"){Patterns=new[]{"*.csv"}}}});
                if(target==null)return;
                string output=target.TryGetLocalPath()??throw new IOException("Choose a local file.");
                await Task.Run(()=>LibraryOrganizer.ExportPlanCsv(output,plan));header.Text="Preview exported. No comic files changed.";
            }catch(Exception ex){header.Text=ex.Message;}
            finally{exportPlan.IsEnabled=true;go.IsEnabled=plan.Any(p=>p.Error==null);}
        };
        DockPanel.SetDock(buttons,Dock.Bottom);dock.Children.Add(buttons);
        dock.Children.Add(new ListBox{ItemsSource=plan.Select(x=>Path.GetFileName(x.Source)+" → "+x.Destination+(x.Error==null?"":" ["+x.Error+"]")).ToArray()});
        preview.Content=dock;
        if(!await preview.ShowDialog<bool>(this))return;
        RequireWritable();
        string? previousTemplate=library.OrganizerTemplate;bool previousSuffix=library.OrganizerNumberCollisions;var previousImportedFilter=library.OrganizerImportedFilter;var previousFormat=library.OrganizerFormatting;bool oldInPlace=library.OrganizerInPlace;
        library.OrganizerTemplate=selectedTemplate;library.OrganizerNumberCollisions=addSuffix;library.OrganizerImportedFilter=useImportedFilter?importedFilter:null;library.OrganizerFormatting=importedFormatting;library.OrganizerInPlace=renameInPlace;
        try{Save();}catch{library.OrganizerTemplate=previousTemplate;library.OrganizerNumberCollisions=previousSuffix;library.OrganizerImportedFilter=previousImportedFilter;library.OrganizerFormatting=previousFormat;library.OrganizerInPlace=oldInPlace;throw;}
        active=new CancellationTokenSource();
        int copied=0,linked=0,failed=0;var errors=new List<string>();
        var newRelinks=new List<OrganizerRelink>();var oldRelinks=library.LastOrganizerRelinks;
        try
        {
            // One operation at a time preserves the completed record updates even if cancelled.
            foreach(var item in plan)
            {
                active.Token.ThrowIfCancellationRequested();
                var result=(await LibraryOrganizer.CopyAsync(new[]{item},token:active.Token)).Single();
                if(!result.Success){failed++;errors.Add(Path.GetFileName(item.Source)+": "+result.Error);continue;}
                copied++;
                if(relink.IsChecked==true)
                {
                    try{
                        var entry=await Task.Run(()=>LibraryOrganizer.Relink(library,result),active.Token);
                        newRelinks.Add(entry);
                        linked++;
                    }catch(OperationCanceledException){throw;}
                    catch(Exception ex){failed++;errors.Add("Relink failed: "+ex.Message);}
                }
                status.Text=$"{copied} copied; {linked} relinked; {failed} skipped or failed.";
            }
        }
        finally
        {
            try{
                if(newRelinks.Count>0){
                    library.LastOrganizerRelinks=newRelinks;
                    try{Persist();}
                    catch{
                        foreach(var entry in newRelinks){
                            var book=library.Books.Single(b=>b.Id==entry.BookId);
                            book.Path=entry.OriginalPath;book.ScanError=entry.OriginalScanError;
                        }
                        library.LastOrganizerRelinks=oldRelinks;
                        throw;
                    }
                }
            }
            finally{active.Dispose();active=null;RebuildFacets();Refresh();}
        }
        int parked=0;
        if(recoverableMove&&linked>0){
            RequireWritable();active=new CancellationTokenSource();
            try{parked=await Task.Run(()=>LibraryOrganizer.ParkOriginals(library,active.Token),active.Token);}
            finally{active.Dispose();active=null;Refresh();}
        }
        status.Text=$"{copied} copied; {linked} relinked; {parked} originals parked; {failed} skipped or failed. No backups removed. "+string.Join(" | ",errors.Take(3));
    }

    private async Task ParkOrganizerOriginals()
    {
        RequireWritable();
        int count=library.LastOrganizerRelinks.Count;
        if(count==0)throw new InvalidOperationException("First organize copies and relink the library.");
        var dialog=new Window{Title="Recoverable relocation",Width=760,Height=420,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new DockPanel{Margin=new Thickness(16)};
        var header=new TextBlock{Text="Original files will be renamed in their existing folders to hidden .relocated recovery files after verifying the linked copies byte-for-byte. Normal scans will no longer import the originals. Nothing is deleted and disk space is not reclaimed. Use Undo last Organizer relinks to restore the original filenames and links.",TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        var go=new Button{Content="Verify and rename originals"};go.Click+=(_,_)=>dialog.Close(true);
        DockPanel.SetDock(go,Dock.Bottom);panel.Children.Add(go);
        panel.Children.Add(new ListBox{ItemsSource=library.LastOrganizerRelinks.Select(e=>e.OriginalPath+" → "+LibraryOrganizer.RecoveryPath(e)).ToArray()});
        dialog.Content=panel;
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();active=new CancellationTokenSource();
        try{
            // The journal must be durable before renaming anything.
            Persist();
            int parked=await Task.Run(()=>LibraryOrganizer.ParkOriginals(library,active.Token),active.Token);
            status.Text=$"Renamed {parked:N0} originals to recoverable backup files. Linked copies remain available.";
        }finally{active.Dispose();active=null;Refresh();}
    }

    private async Task FinalizeOrganizerMoves()
    {
        RequireWritable();
        var journal=library.LastOrganizerRelinks;
        if(journal.Count==0)throw new InvalidOperationException("Organize, relink and park the originals first.");
        var dialog=new Window{Title="Finalize verified moves",Width=760,Height=480,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new DockPanel{Margin=new Thickness(16)};
        var header=new StackPanel{Spacing=8};
        header.Children.Add(new TextBlock{Text="This removes the parked original backups after verifying their linked copies. It reclaims disk space but leaves only the destination copy. Undo can recreate an original only while its destination bytes are unchanged and the last journal is retained. Keep an independent backup before proceeding.",TextWrapping=TextWrapping.Wrap});
        var consent=new CheckBox{Content="I understand the parked backups will be permanently removed."};header.Children.Add(consent);
        DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        var go=new Button{Content="Verify and finalize moves",IsEnabled=false};consent.IsCheckedChanged+=(_,_)=>go.IsEnabled=consent.IsChecked==true;
        go.Click+=(_,_)=>dialog.Close(true);DockPanel.SetDock(go,Dock.Bottom);panel.Children.Add(go);
        panel.Children.Add(new ListBox{ItemsSource=journal.Select(e=>LibraryOrganizer.RecoveryPath(e)+" → retained: "+e.CopyPath).ToArray()});
        dialog.Content=panel;
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();active=new CancellationTokenSource();
        try{
            int removed=await Task.Run(()=>LibraryOrganizer.FinalizeMoves(library,Persist,active.Token),active.Token);
            status.Text=$"Finalized {removed:N0} moves. Verified destination copies retained.";
        }finally{active.Dispose();active=null;Refresh();}
    }

    private async Task UndoOrganizer()
    {
        RequireWritable();
        int count=library.LastOrganizerRelinks.Count;
        if(count==0)throw new InvalidOperationException("No Organizer relinks to undo.");
        var dialog=new Window{Title="Undo Organizer relinks",Width=640,Height=240,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new StackPanel{Margin=new Thickness(16),Spacing=12};
        panel.Children.Add(new TextBlock{Text=$"Restore {count:N0} library links to the original files? Originals or recovery files must match their copies. Finalized moves can be reconstructed only from unchanged verified copies. No existing comic files will be deleted or overwritten.",TextWrapping=TextWrapping.Wrap});
        var go=new Button{Content="Verify and restore original links"};go.Click+=(_,_)=>dialog.Close(true);panel.Children.Add(go);dialog.Content=panel;
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();active=new CancellationTokenSource();
        try{
            int restored=await Task.Run(()=>LibraryOrganizer.UndoRelinks(library,Persist,active.Token),active.Token);
            status.Text=$"Restored {restored:N0} original links. Copies retained.";
        }finally{active.Dispose();active=null;RebuildFacets();Refresh();}
    }

    private async Task Duplicates()
    {
        RequireWritable(); active = new CancellationTokenSource();
        List<List<LibraryBook>> groups;
        try
        {
            status.Text="Checking file sizes and SHA-256 hashes…";
            groups = await LibraryOrganizer.FindExactDuplicatesAsync(library.Books,active.Token);
        }
        finally { active.Dispose(); active=null; }
        var report = new Window { Title = "Exact duplicate candidates", Width = 850, Height = 560, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(12) };
        var header = new TextBlock { Text = $"{groups.Count} groups of byte-identical files. Missing/unreadable files are skipped. No files were deleted.", TextWrapping=TextWrapping.Wrap };
        DockPanel.SetDock(header,Dock.Top); panel.Children.Add(header);
        panel.Children.Add(new ListBox { ItemsSource = groups.SelectMany((g,i)=>g.Select(b=>$"Group {i+1}: {b.Path}")).ToArray() });
        report.Content=panel; await report.ShowDialog(this);
        status.Text=$"{groups.Count} duplicate groups found.";
    }

    private async Task SyncMetadata()
    {
        RequireWritable();
        var selected=Selected().Where(b=>b.LocalOverrides.Keys.Any(MetadataFields.IsArchiveField)).ToArray();
        if(selected.Length==0)throw new InvalidOperationException("Select comics with library-only metadata changes.");
        var dialog=new Window{Title="Synchronize library metadata to files",Width=800,Height=500,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var header=new TextBlock{Text="Only ZIP-based archives are writable. A backup is kept for every changed file. Successful writes clear the corresponding library overrides; unsupported files retain them.",TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
        var commit=new Button{Content="Write overrides with backups"};commit.Click+=(_,_)=>dialog.Close(true);
        DockPanel.SetDock(commit,Dock.Bottom);dock.Children.Add(commit);
        dock.Children.Add(new ListBox{ItemsSource=selected.Select(b=>b.Path+" — "+string.Join(", ",b.LocalOverrides.Keys.Where(MetadataFields.IsArchiveField))).ToArray()});dialog.Content=dock;
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();active=new CancellationTokenSource();
        int saved=0;var errors=new List<string>();
        try{
            foreach(var book in selected){
                active.Token.ThrowIfCancellationRequested();
                try{
                    var original=new Dictionary<string,string?>(book.LocalOverrides);
                    var patch=MetadataSync.Prepare(book);
                    if(patch.Count==0)continue;
                    await Task.Run(()=>MetadataSync.Write(book.Path,patch,active.Token),active.Token);
                    MetadataSync.Complete(book,original,patch);saved++;
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){errors.Add(Path.GetFileName(book.Path)+": "+ex.Message);}
                status.Text=$"Synced {saved}; failed {errors.Count}.";
            }
        }finally{
            try{if(saved>0){library.LastDataEdits.Clear();Save();}}
            finally{active.Dispose();active=null;Refresh();}
        }
        status.Text=$"Synced {saved}; failed {errors.Count}. "+string.Join(" | ",errors.Take(3));
    }

    private ScriptInput PluginSnapshot(ScriptCommand command,IEnumerable<LibraryBook> books)=>ScriptPlans.Snapshot(command,books) with{LibraryPaths=library.ScanRoots.ToArray()};
    private string PluginRoot=>Path.Combine(Path.GetDirectoryName(libraryPath)!,"plugins");
    private async Task InstallPlugin()
    {
        RequireWritable();
        var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Choose a trusted ComicRack plugin package",AllowMultiple=false,FileTypeFilter=new[]{new FilePickerFileType("ComicRack plugin"){Patterns=new[]{"*.crplugin","*.zip"}}}});
        if(files.Count==0)return;
        string path=files[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
        RequireWritable();active=new CancellationTokenSource();
        try{
            var plugin=await Task.Run(()=>PluginPackages.Install(path,PluginRoot,active.Token),active.Token);
            status.Text=$"Installed {plugin.Name}; {plugin.Commands.Count(c=>c.Supported)} supported Books commands. Nothing executed.";
        }finally{active.Dispose();active=null;}
    }
    private async Task ManagePlugins()
    {
        RequireWritable();
        var window=new Window{Title="Installed ComicRack plugins",Width=900,Height=590,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new DockPanel{Margin=new Thickness(12)};
        var note=new TextBlock{Text="Enable, disable, remove or restore packages without deleting their files. Restored packages start disabled. Installed commands do not run automatically unless separately approved in automatic plugin events.",TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(note,Dock.Top);panel.Children.Add(note);
        var packages=new ListBox{MinHeight=140};
        var commands=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var buttons=new WrapPanel{Orientation=Orientation.Horizontal};
        var toggle=new Button{Content="Enable / disable selected",IsEnabled=false,Margin=new Thickness(4)};
        var refresh=new Button{Content="Refresh package list",Margin=new Thickness(4)};
        var archive=new Button{Content="Remove / restore package",IsEnabled=false,Margin=new Thickness(4)};
        void Reload(){packages.ItemsSource=PluginPackages.List(PluginRoot,true,true);commands.Text="Select a package.";toggle.IsEnabled=false;archive.IsEnabled=false;}
        packages.SelectionChanged+=(_,_)=>{
            if(packages.SelectedItem is not InstalledPlugin plugin){toggle.IsEnabled=false;archive.IsEnabled=false;return;}
            toggle.IsEnabled=!plugin.Archived;toggle.Content=plugin.Enabled?"Disable selected":"Enable selected";archive.IsEnabled=true;archive.Content=plugin.Archived?"Restore disabled package":"Remove package (preserve files)";
            commands.Text=plugin.Folder+"\n\n"+string.Join("\n",plugin.Commands.Select(c=>c.ToString()));
        };
        toggle.Click+=(_,_)=>{
            try{RequireWritable();if(packages.SelectedItem is InstalledPlugin plugin)PluginPackages.SetEnabled(PluginRoot,plugin,!plugin.Enabled);Reload();}
            catch(Exception ex){commands.Text=ex.Message;}
        };
        refresh.Click+=(_,_)=>{try{Reload();}catch(Exception ex){commands.Text=ex.Message;}};
        archive.Click+=(_,_)=>{
            try{RequireWritable();if(packages.SelectedItem is InstalledPlugin plugin)PluginPackages.Archive(PluginRoot,plugin,!plugin.Archived);Reload();}
            catch(Exception ex){commands.Text=ex.Message;}
        };
        buttons.Children.Add(toggle);buttons.Children.Add(archive);buttons.Children.Add(refresh);
        DockPanel.SetDock(buttons,Dock.Bottom);panel.Children.Add(buttons);
        var grid=new Grid{RowDefinitions=new RowDefinitions("*,*")};
        grid.Children.Add(packages);
        var scroll=new ScrollViewer{Content=commands,Margin=new Thickness(6)};
        Grid.SetRow(scroll,1);grid.Children.Add(scroll);panel.Children.Add(grid);window.Content=panel;
        Reload();await window.ShowDialog(this);
    }
    private async Task<bool> RunPluginEvents(string hook,LibraryBook? book)
    {
        if(!File.Exists(EventTrustPath)||loadFailed||lockFailed)return true;
        RequireWritable();active=new CancellationTokenSource();
        try{
            var commands=await Task.Run(()=>PluginEventTrust.Authorized(PluginRoot,EventTrustPath,hook),active.Token);
            foreach(var command in commands){
                active.Token.ThrowIfCancellationRequested();
                status.Text="Running approved "+hook+" plugin: "+command.Name;
                var targets=book==null?Array.Empty<LibraryBook>():new[]{book};
                var request=PluginSnapshot(command,targets);
                if(hook=="BookOpened"){
                    var output=await ScriptWorker.RunAsync(request,active.Token);
                    var plans=ScriptPlans.Preview(request,output,targets);
                    if(plans.Count>0){
                        // Automatic hooks may run trusted code, but metadata changes still require explicit review.
                        status.Text="Book-opened plugin proposed metadata changes; run it manually to review and apply them.";
                    }
                }else if(!await ScriptWorker.RunEventAsync(request,active.Token))return false;
            }
            return true;
        }finally{active.Dispose();active=null;}
    }
    private async Task ManageEventTrust()
    {
        RequireWritable();
        var packages=PluginPackages.List(PluginRoot);
        var choices=packages.SelectMany(p=>p.Commands.Where(c=>c.IsEvent).Select(c=>(Package:p,Command:c))).ToArray();
        var prior=PluginEventTrust.Load(EventTrustPath);
        var window=new Window{Title="Authorize automatic plugin events",Width=900,Height=650,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var note=new TextBlock{Text="Unchecked by default. Approved installed packages may execute at startup, shutdown, book opening or reader resizing with all your user permissions. This is not a sandbox. Changes to package contents invalidate approval. Original disabled annotations remain opt-in. Select only scripts you trust.",TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(note,Dock.Top);dock.Children.Add(note);
        var panel=new StackPanel{Spacing=6};
        var rows=choices.Select(x=>{
            var check=new CheckBox{Content=x.Package.Name+" — "+x.Command.Name+" / "+x.Command.Hook,IsChecked=false};
            check.IsChecked=prior.Any(a=>a.Path==x.Command.Path&&a.Method==x.Command.Method&&a.Hook==x.Command.Hook&&a.Fingerprint==PluginEventTrust.Fingerprint(x.Package.Folder));
            panel.Children.Add(check);return (x.Package,x.Command,Check:check);
        }).ToArray();
        var save=new Button{Content="Save explicit event approvals"};
        save.Click+=(_,_)=>{
            try{
                var approved=rows.Where(x=>x.Check.IsChecked==true).Select(x=>new PluginEventApproval(x.Command.Path,x.Command.Method,x.Command.Hook,PluginEventTrust.Fingerprint(x.Package.Folder))).ToArray();
                PluginEventTrust.Save(EventTrustPath,approved);window.Close();
            }catch(Exception ex){note.Text=ex.Message;}
        };
        DockPanel.SetDock(save,Dock.Bottom);dock.Children.Add(save);
        dock.Children.Add(new ScrollViewer{Content=panel});window.Content=dock;await window.ShowDialog(this);
    }
    private async Task RunInstalledPlugin()
    {
        RequireWritable();
        var selected=Selected();

        var packages=await Task.Run(()=>PluginPackages.List(PluginRoot));
        var commands=packages.SelectMany(p=>p.Commands).ToArray();
        await ChooseAndRunScript(selected,commands);
    }
    private async Task RunCSharpScript()
    {
        RequireWritable();
        var selected=Selected();

        var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Choose trusted C# script or plugin",AllowMultiple=false,FileTypeFilter=new[]{new FilePickerFileType("C# source or managed plugin"){Patterns=new[]{"*.cs","*.csplugin","*.dll"}}}});
        if(files.Count==0)return;
        string path=files[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
        bool legacy=path.EndsWith(".csplugin",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase);
        if(path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)&&!PluginCatalog.IsCompiledCandidate(path))throw new InvalidDataException("No recognized managed ComicRack plugin reference found.");
        await ChooseAndRunScript(selected,(legacy?PluginCatalog.SourceHooks:new[]{"Books"}).Select(hook=>new ScriptCommand(path,legacy?"Execute":"Update",Path.GetFileName(path),hook,legacy?"Candidate original source plugin hook":"Native C# metadata adapter")).ToArray());
    }
    private async Task RunScript()
    {
        RequireWritable();
        var selected=Selected();

        var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {Title="Select a trusted ComicRack Python script or XML command definition",AllowMultiple=false,FileTypeFilter=new[]{new FilePickerFileType("Python or original XML commands"){Patterns=new[]{"*.py","*.xml"}}}});
        if(files.Count==0)return;
        string path=files[0].TryGetLocalPath()??throw new IOException("Choose a local script.");
        var commands=PluginCatalog.Discover(path);
        await ChooseAndRunScript(selected,commands);
    }
    private async Task ChooseAndRunScript(LibraryBook[] selected,IReadOnlyList<ScriptCommand> commands)
    {
        if(commands.Count==0)throw new InvalidOperationException("No annotated ComicRack commands found.");
        var dialog=new Window{Title="Run trusted script",Width=740,Height=470,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new DockPanel{Margin=new Thickness(12)};
        var warning=new TextBlock{Text="Scripts execute with your user account's filesystem and network access. This worker is NOT a security sandbox. Only run scripts you trust. Books uses selected comics, Library uses the entire library, and Editor requires one selected comic. CreateBookList generates an ordered snapshot from the whole library. Native graphical ports are supported; unmodified Windows Forms/GDI plugins and arbitrary original host methods are unavailable. Managed DLL candidates have limited compatibility.",TextWrapping=TextWrapping.Wrap};
        DockPanel.SetDock(warning,Dock.Top);panel.Children.Add(warning);
        var choice=new ListBox{ItemsSource=commands};
        var go=new Button{Content="Run selected trusted command",IsEnabled=false};
        choice.SelectionChanged+=(_,_)=>go.IsEnabled=choice.SelectedItem is ScriptCommand{Supported:true} candidate&&candidate.Hook!="ReaderResized"&&(candidate.Hook is "Startup" or "Shutdown" or "ConfigScript" or "NetSearch" or "NewBooks"?true:candidate.Hook is "Library" or "CreateBookList"?library.Books.Count>0:candidate.Hook is "Editor" or "BookOpened"?selected.Length==1:selected.Length>0);
        go.Click+=(_,_)=>dialog.Close(choice.SelectedItem as ScriptCommand);
        DockPanel.SetDock(go,Dock.Bottom);panel.Children.Add(go);panel.Children.Add(choice);dialog.Content=panel;
        var command=await dialog.ShowDialog<ScriptCommand?>(this);
        if(command==null)return;
        if(command.Hook=="CreateBookList"){await GenerateScriptList(command,null);return;}
        if(command.Hook is "NetSearch" or "ComicInfoHtml" or "QuickOpenHtml" or "ComicInfoUI" or "QuickOpenUI"){await RunInfoPlugin(command,selected);return;}
        if(command.Hook=="DrawThumbnailOverlay"){await ShowPluginCovers(command,selected);return;}
        if(command.Hook is "Startup" or "Shutdown" or "ConfigScript"){
            RequireWritable();active=new CancellationTokenSource();
            try{var allow=await ScriptWorker.RunEventAsync(PluginSnapshot(command,Array.Empty<LibraryBook>()),active.Token);status.Text=allow?"Plugin completed.":"Plugin returned false.";}finally{active.Dispose();active=null;}
            return;
        }
        RequireWritable();active=new CancellationTokenSource();
        try{
            var targets=command.Hook is "Library" or "NewBooks"?library.Books.ToArray():selected;
            if((targets.Length==0&&command.Hook!="NewBooks")||command.Hook=="Editor"&&targets.Length!=1)throw new InvalidOperationException("Invalid command scope.");
            var request=PluginSnapshot(command,targets);
            status.Text="Running script in separate process…";
            var output=await ScriptWorker.RunAsync(request,active.Token);
            var newBooks=command.Hook=="NewBooks"?ScriptPlans.PreviewNewBooks(request,output,library.Books):Array.Empty<LibraryBook>();
            var targetIds=targets.Select(b=>b.Id).ToHashSet();
            var plans=ScriptPlans.Preview(request,command.Hook=="NewBooks"?output.Where(b=>targetIds.Contains(b.Id)):output,targets);
            if(plans.Count==0&&newBooks.Count==0){status.Text="No metadata changes or new records.";return;}
            var preview=new Window{Title="Review script metadata changes",Width=900,Height=600,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var dock=new DockPanel{Margin=new Thickness(12)};
            var commit=new Button{Content=newBooks.Count==0?"Apply metadata changes to library":$"Apply metadata and add {newBooks.Count} fileless records"};
            commit.Click+=(_,_)=>preview.Close(true);
            DockPanel.SetDock(commit,Dock.Bottom);dock.Children.Add(commit);
            dock.Children.Add(new ListBox{ItemsSource=plans.SelectMany(p=>p.Changes.Select(c=>System.IO.Path.GetFileName(p.Path)+" | "+c.Field+": "+c.Before+" → "+c.After)).Concat(newBooks.Select(b=>"NEW FILELESS | "+b.Series+" #"+b.Number+" — "+b.Title)).ToArray()});
            preview.Content=dock;
            if(!await preview.ShowDialog<bool>(this))return;
            var result=ScriptPlans.CommitNewBooks(library,plans,newBooks,Persist);
            RebuildFacets();status.Text=$"Applied script metadata to {result.Updated} comics; {result.Created} created; {result.Skipped} skipped. Undo metadata via Data Manager; remove new records from library if needed.";
        }finally{active.Dispose();active=null;Refresh();}
    }

    private async Task RunInfoPlugin(ScriptCommand command,LibraryBook[] selected)
    {
        RequireWritable();
        string hint="",query="";
        if(command.Hook=="NetSearch"){
            var dialog=new Window{Title="Run trusted search provider",Width=650,Height=330,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var body=new StackPanel{Margin=new Thickness(12),Spacing=8};
            var h=new TextBox{Watermark="Search hint",Text="Series"};
            var q=new TextBox{Watermark="Search text",Text=selected.FirstOrDefault()?.Series??""};
            body.Children.Add(new TextBlock{Text="This trusted script receives the search text and may contact external services.",TextWrapping=TextWrapping.Wrap});
            body.Children.Add(h);body.Children.Add(q);
            var run=new Button{Content="Search"};run.Click+=(_,_)=>dialog.Close(true);body.Children.Add(run);dialog.Content=body;
            if(!await dialog.ShowDialog<bool>(this))return;
            hint=h.Text??"";query=q.Text??"";
        }
        active=new CancellationTokenSource();
        try{
            var request=PluginSnapshot(command,command.Hook=="NetSearch"?Array.Empty<LibraryBook>():selected) with{ParameterA=hint,ParameterB=query,ResultLimit=25};
            var window=new Window{Title=command.Name,Width=900,Height=600,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            if(command.Hook=="NetSearch"){
                var links=(await ScriptWorker.RunSearchAsync(request,active.Token)).Where(l=>l!=null&&Uri.TryCreate(l.Url,UriKind.Absolute,out var uri)&&uri.Scheme is "http" or "https").Take(100).ToArray();
                var dock=new DockPanel{Margin=new Thickness(12)};
                var choose=new ListBox{ItemsSource=links,ItemTemplate=new FuncDataTemplate<ScriptSearchLink>((link,_)=>new TextBlock{Text=link.Name+" — "+link.Url,TextWrapping=TextWrapping.Wrap})};
                var open=new Button{Content="Open selected result in browser",IsEnabled=false};
                choose.SelectionChanged+=(_,_)=>open.IsEnabled=choose.SelectedItem is ScriptSearchLink;
                open.Click+=(_,_)=>{if(choose.SelectedItem is ScriptSearchLink link)System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link.Url){UseShellExecute=true});};
                DockPanel.SetDock(open,Dock.Bottom);dock.Children.Add(open);dock.Children.Add(choose);window.Content=dock;
            }else if(command.Hook is "ComicInfoUI" or "QuickOpenUI"){
                window.Content=PluginVisualRenderer.Panel(await ScriptWorker.RunPanelAsync(request,active.Token));
            }else{
                string html=await ScriptWorker.RunHtmlAsync(request,active.Token);
                var dock=new DockPanel{Margin=new Thickness(12)};
                var note=new TextBlock{Text="HTML returned by the plugin (source preview only). Embedded scripts, external content and original Windows browser integration are not executed.",TextWrapping=TextWrapping.Wrap};
                DockPanel.SetDock(note,Dock.Top);dock.Children.Add(note);
                dock.Children.Add(new TextBox{Text=html,IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap});
                window.Content=dock;
            }
            await window.ShowDialog(this);
        }finally{active.Dispose();active=null;}
    }

    private async Task ShowPluginCovers(ScriptCommand command,LibraryBook[] selected)
    {
        RequireWritable();
        if(selected.Length==0)throw new InvalidOperationException("Select comics to render overlays.");
        var group=await new CoverBrowserWindow(selected,command).ShowDialog<BrowserGroup?>(this);
        if(group!=null){
            var ids=group.Books.Select(b=>b.Id).ToHashSet();
            list.SelectedItems?.Clear();
            foreach(var book in selected.Where(b=>ids.Contains(b.Id)))list.SelectedItems?.Add(book);
        }
    }
    private Task RefreshScriptList()
    {
        if(savedLists.SelectedItem is not SavedComicList {ScriptSource:not null} target)
            throw new InvalidOperationException("Select a script-generated reading list.");
        return GenerateScriptList(target.ScriptSource.Command,target);
    }
    private async Task GenerateScriptList(ScriptCommand command,SavedComicList? existing)
    {
        RequireWritable();
        if(!File.Exists(command.Path))throw new FileNotFoundException("Script is missing or its package is disabled.",command.Path);
        var window=new Window{Title="Generate trusted script reading list",Width=690,Height=430,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var form=new StackPanel{Margin=new Thickness(14),Spacing=8};
        form.Children.Add(new TextBlock{Text="Run this trusted script against the entire library. It has your account permissions. Results are a saved snapshot; nothing runs automatically. Only returned book identities are used.",TextWrapping=TextWrapping.Wrap});
        var name=new TextBox{Text=existing?.Name??command.Name,Watermark="List name"};
        var a=new TextBox{Text=existing?.ScriptSource?.ParameterA??"",Watermark="First parameter"};
        var b=new TextBox{Text=existing?.ScriptSource?.ParameterB??"",Watermark="Second parameter"};
        form.Children.Add(new TextBlock{Text=command.Path,TextWrapping=TextWrapping.Wrap});form.Children.Add(name);a.IsVisible=command.ParameterCount>0;b.IsVisible=command.ParameterCount>1;form.Children.Add(a);form.Children.Add(b);
        var run=new Button{Content="Run trusted list command"};run.Click+=(_,_)=>{if(!string.IsNullOrWhiteSpace(name.Text))window.Close(true);};
        form.Children.Add(run);window.Content=form;
        if(!await window.ShowDialog<bool>(this))return;
        active=new CancellationTokenSource();
        try{
            var request=PluginSnapshot(command,library.Books) with {ParameterA=a.Text??"",ParameterB=b.Text??""};
            var ids=ScriptPlans.ValidateList(request,await ScriptWorker.RunListAsync(request,active.Token),library.Books);
            var byId=library.Books.ToDictionary(x=>x.Id);
            var preview=new Window{Title="Review generated list",Width=820,Height=590,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var dock=new DockPanel{Margin=new Thickness(12)};
            var save=new Button{Content=$"Save {ids.Count:N0} books in returned order"};save.Click+=(_,_)=>preview.Close(true);
            DockPanel.SetDock(save,Dock.Bottom);dock.Children.Add(save);
            dock.Children.Add(new ListBox{ItemsSource=ids.Select(id=>byId[id].Series+" #"+byId[id].Number+" — "+byId[id].Title).ToArray()});
            preview.Content=dock;
            if(!await preview.ShowDialog<bool>(this))return;
            var result=new SavedComicList{Id=existing?.Id??Guid.NewGuid(),Name=name.Text!,BookIds=ids.ToList(),ScriptSource=new(command,request.ParameterA,request.ParameterB)};
            var before=library.Lists.ToList();
            if(existing!=null)library.Lists.Remove(existing);
            library.Lists.Add(result);
            try{Save();}catch{library.Lists=before;throw;}
            ReloadLists();savedLists.SelectedItem=result;status.Text=$"Saved {ids.Count:N0} script-generated reading-list entries.";
        }finally{active.Dispose();active=null;Refresh();}
    }

    private async Task CreateFilelessSeries()
    {
        RequireWritable();
        var window=new Window{Title="New fileless book series",Width=620,Height=430,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var body=new StackPanel{Margin=new Thickness(14),Spacing=8};
        body.Children.Add(new TextBlock{Text="Create up to 101 issue records without creating comic files. Existing issues of the same series and volume are skipped.",TextWrapping=TextWrapping.Wrap});
        var name=new TextBox{Watermark="Series"};var volume=new TextBox{Watermark="Volume (optional)"};
        var first=new TextBox{Text="1",Watermark="First issue"};var last=new TextBox{Text="1",Watermark="Last issue"};
        body.Children.Add(name);body.Children.Add(volume);body.Children.Add(first);body.Children.Add(last);
        var statusText=new TextBlock{TextWrapping=TextWrapping.Wrap};
        IReadOnlyList<LibraryBook> added=[];
        var create=new Button{Content="Create fileless records"};
        create.Click+=(_,_)=>{
            try{
                int v=-1;if(!string.IsNullOrWhiteSpace(volume.Text)&&!int.TryParse(volume.Text,out v))throw new ArgumentException("Enter a whole volume.");
                if(!int.TryParse(first.Text,out var a)||!int.TryParse(last.Text,out var b))throw new ArgumentException("Enter whole issue numbers.");
                added=BundledScriptActions.NewFilelessSeries(library.Books,name.Text??"",v,a,b);
                if(added.Count==0){statusText.Text="All issues already exist.";return;}
                window.Close(true);
            }catch(Exception ex){statusText.Text=ex.Message;}
        };
        body.Children.Add(create);body.Children.Add(statusText);window.Content=body;
        if(!await window.ShowDialog<bool>(this))return;
        RequireWritable();library.Books.AddRange(added);
        try{Save();}catch{foreach(var book in added)library.Books.Remove(book);throw;}
        savedLists.SelectedItem="All library books";search.Text="";filter.SelectedIndex=0;seriesFilter.SelectedIndex=0;publisherFilter.SelectedIndex=0;Refresh();
        list.SelectedItems?.Clear();foreach(var book in added)list.SelectedItems?.Add(book);
        status.Text=$"Created {added.Count} fileless records. Select one and use File > Link fileless comic.";
    }
    private async Task LinkFilelessComic()
    {
        RequireWritable();
        var books=Selected();
        if(books.Length!=1||!books[0].Path.StartsWith("unlinked:",StringComparison.Ordinal))throw new InvalidOperationException("Select one fileless record.");
        var book=books[0];
        var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Choose comic file for "+book.Series+" #"+book.Number,AllowMultiple=false,FileTypeFilter=new[]{new FilePickerFileType("Comic archives"){Patterns=new[]{"*.cbz","*.cbr","*.cb7","*.cbt","*.zip","*.rar","*.7z","*.tar","*.pdf"}}}});
        if(files.Count==0)return;
        string path=files[0].TryGetLocalPath()??throw new IOException("Choose a local file.");
        RequireWritable();
        string old=book.Path;string? error=book.ScanError;long? length=book.ScannedLength,ticks=book.ScannedWriteTicks;
        LibraryMaintenance.ApplyRelocation(library,new Relocation(book.Id,old,path,null));
        try{Save();}catch{book.Path=old;book.ScanError=error;book.ScannedLength=length;book.ScannedWriteTicks=ticks;throw;}
        Refresh();status.Text="Linked existing file to record. No comic file changed.";
    }
    private async Task ExportCsv()
    {
        var targets=Selected();if(targets.Length==0)targets=library.Books.ToArray();
        if(targets.Length==0)throw new InvalidOperationException("No comics to export.");
        var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{Title=$"Export {targets.Length:N0} comic records",SuggestedFileName="comic-list.csv",DefaultExtension="csv",FileTypeChoices=new[]{new FilePickerFileType("CSV"){Patterns=new[]{"*.csv"}}}});
        if(file==null)return;string path=file.TryGetLocalPath()??throw new IOException("Choose a local file.");
        RequireWritable();active=new CancellationTokenSource();
        try{await Task.Run(()=>BundledScriptActions.ExportCsv(path,targets,active.Token),active.Token);status.Text=$"Exported {targets.Length:N0} comic records to CSV.";}
        finally{active.Dispose();active=null;}
    }
    private async Task CommitProposed()
    {
        RequireWritable();var selected=Selected();
        if(selected.Length==0)throw new InvalidOperationException("Select comics.");
        var window=new Window{Title="Commit proposed filename metadata",Width=850,Height=580,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var panel=new StackPanel{Spacing=8};
        panel.Children.Add(new TextBlock{Text="Use the original filename parser. Nonempty proposed fields can fill missing metadata or replace existing values. Review all changes first; archives stay untouched.",TextWrapping=TextWrapping.Wrap});
        var overwrite=new CheckBox{Content="Overwrite existing nonempty metadata",IsChecked=false};panel.Children.Add(overwrite);
        var preview=new ListBox();IReadOnlyList<DataPlan> plans=[];
        var apply=new Button{Content="Apply reviewed changes",IsEnabled=false};
        void Update(){plans=BundledScriptActions.Proposed(selected,overwrite.IsChecked==true);preview.ItemsSource=plans.SelectMany(p=>p.Changes.Select(c=>Path.GetFileName(p.Path)+" | "+c.Field+": "+c.Before+" → "+c.After)).ToArray();apply.IsEnabled=plans.Count>0;}
        overwrite.IsCheckedChanged+=(_,_)=>Update();apply.Click+=(_,_)=>window.Close(true);panel.Children.Add(apply);
        DockPanel.SetDock(panel,Dock.Top);dock.Children.Add(panel);dock.Children.Add(preview);window.Content=dock;Update();
        if(!await window.ShowDialog<bool>(this))return;
        RequireWritable();var result=DataManager.CommitBatch(library,plans,Persist);Refresh();status.Text=$"Committed proposed metadata for {result.Updated} comics. Undo via Data Manager.";
    }
    private async Task ManageData()
    {
        RequireWritable();
        var selected=Selected();
        if(selected.Length==0)throw new InvalidOperationException("Select comics for Data Manager processing.");
        await new DataManagerWindow(library,selected,Persist).ShowDialog(this);
        Refresh();
    }

    private async Task Renumber()
    {
        RequireWritable();
        var selectedIds=Selected().Select(b=>b.Id).ToHashSet();
        var selected=(list.ItemsSource?.OfType<LibraryBook>()??[]).Where(b=>selectedIds.Contains(b.Id)).ToArray();
        if(selected.Length==0)throw new InvalidOperationException("Select comics to number.");
        var dialog=new Window{Title="Autonumber wizard",Width=820,Height=600,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new DockPanel{Margin=new Thickness(12)};
        var controls=new StackPanel{Spacing=7};
        controls.Children.Add(new TextBlock{Text="Numbers follow the current library display order. Review the proposed changes before applying them locally.",TextWrapping=TextWrapping.Wrap});
        var start=new TextBox{Text="1",Watermark="Starting issue"};
        var total=new TextBox{Watermark="Optional total issue count"};
        var alternate=new CheckBox{Content="Number alternate series instead"};
        controls.Children.Add(new TextBlock{Text="Start at"});controls.Children.Add(start);
        controls.Children.Add(new TextBlock{Text="Total (leave empty to keep existing count)"});controls.Children.Add(total);controls.Children.Add(alternate);
        var generate=new Button{Content="Generate preview"};
        var apply=new Button{Content="Apply numbering",IsEnabled=false};
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap};
        controls.Children.Add(generate);controls.Children.Add(apply);controls.Children.Add(note);
        var preview=new ListBox();
        IReadOnlyList<DataPlan> plans=[];
        void Invalidate(){plans=[];apply.IsEnabled=false;preview.ItemsSource=null;}
        start.TextChanged+=(_,_)=>Invalidate();total.TextChanged+=(_,_)=>Invalidate();alternate.IsCheckedChanged+=(_,_)=>Invalidate();
        generate.Click+=(_,_)=>{
            try{
                if(!int.TryParse(start.Text,out int first))throw new ArgumentException("Enter a whole starting number.");
                int? count=null;
                if(!string.IsNullOrWhiteSpace(total.Text)){if(!int.TryParse(total.Text,out int n))throw new ArgumentException("Enter a whole total.");count=n;}
                plans=AutoNumber.Preview(selected,first,alternate.IsChecked==true,count);
                preview.ItemsSource=plans.SelectMany(p=>p.Changes.Select(change=>Path.GetFileName(p.Path)+" | "+change.Field+": "+change.Before+" → "+change.After)).ToArray();
                apply.IsEnabled=plans.Count>0;note.Text=$"{plans.Count} comics will change.";
            }catch(Exception ex){Invalidate();note.Text=ex.Message;}
        };
        apply.Click+=(_,_)=>dialog.Close(true);
        DockPanel.SetDock(controls,Dock.Top);panel.Children.Add(controls);panel.Children.Add(preview);dialog.Content=panel;
        if(!await dialog.ShowDialog<bool>(this))return;
        RequireWritable();
        var result=DataManager.CommitBatch(library,plans,Persist);Refresh();
        status.Text=$"Renumbered {result.Updated} comics; {result.Skipped} skipped. Undo in Data Manager.";
    }
    private async Task Edit()
    {
        RequireWritable();
        var books = Selected();
        if (books.Length == 0) throw new InvalidOperationException("Select one or more comics first.");
        var dialog = new Window { Title = $"Comic information — {books.Length} selected", Width = 880, Height = 700, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var form = new StackPanel { Margin = new Thickness(8), Spacing = 4 };
        form.Children.Add(new TextBlock { Text = "Edit any field or check it explicitly to apply. Unchecked fields remain untouched. Local-only edits work with all formats. Collection fields are library-only; embedded edits require ZIP-based archives.", TextWrapping = TextWrapping.Wrap });
        var local = new CheckBox { Content = "Save in library only (do not change comic files)",IsChecked=true };
        form.Children.Add(local);
        var tabNames=new[]{"Details","Creators","Story","Collection","Other"};
        var tabForms=tabNames.ToDictionary(n=>n,n=>new StackPanel{Margin=new Thickness(10),Spacing=5});
        string TabFor(string k)=>k switch {
            "Series" or "Number" or "Volume" or "Count" or "Title" or "Publisher" or "Imprint" or "Year" or "Month" or "Day" or "Format" or "LanguageISO" or "PageCount" or "AlternateSeries" or "AlternateNumber" or "AlternateCount" or "Web" or "GTIN"=>"Details",
            "Writer" or "Penciller" or "Inker" or "Colorist" or "Letterer" or "CoverArtist" or "Editor" or "Translator"=>"Creators",
            "Summary" or "Notes" or "Genre" or "Characters" or "Teams" or "Locations" or "StoryArc" or "StoryArcNumber" or "SeriesGroup" or "MainCharacterOrTeam" or "Tags" or "Review" or "AgeRating"=>"Story",
            _=>MetadataFields.IsLocalOnlyField(k)?"Collection":"Other"
        };
        var fields = new Dictionary<string,(CheckBox Enabled, TextBox Value)>();
        foreach (string key in MetadataFields.All.Where(k=>k!=CustomMetadata.Field))
        {
            var check = new CheckBox { Content = key+(MetadataFields.IsLocalOnlyField(key)?" (local)":"").ToString(), MinWidth = 160 };
            var values = books.Select(x=>x.Field(key)).Distinct().Take(2).ToArray();
            string? value = values.Length == 1 ? values[0] : "";
            var input = new TextBox { Text = value ?? "", Watermark = values.Length > 1 ? "(multiple values)" : "New value",
                AcceptsReturn = key is "Summary" or "Notes" or "Review" or "BookNotes", TextWrapping = TextWrapping.Wrap };
            if (input.AcceptsReturn) input.MinHeight = 75;
            input.TextChanged += (_,_) => { if ((input.Text ?? "") != (value ?? "")) check.IsChecked = true; };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("175,*") };
            row.Children.Add(check); Grid.SetColumn(input, 1); row.Children.Add(input);
            tabForms[TabFor(key)].Children.Add(row); fields[key] = (check,input);
        }
        var apply = new Button { Content = "Apply selected fields" };
        apply.Click += (_, _) => dialog.Close(true);
        var dock = new DockPanel { Margin = new Thickness(8) };
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8,Margin=new Thickness(4)};
        var cancel=new Button{Content="Cancel"};cancel.Click+=(_,_)=>dialog.Close(false);
        buttons.Children.Add(apply);buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons,Dock.Bottom);dock.Children.Add(buttons);
        DockPanel.SetDock(form,Dock.Top);dock.Children.Add(form);
        var tabs=new TabControl{ItemsSource=tabNames.Select(n=>new TabItem{Header=n,Content=new ScrollViewer{Content=tabForms[n]}}).ToArray(),SelectedIndex=0};
        dock.Children.Add(tabs);dialog.Content=dock;
        if (!await dialog.ShowDialog<bool>(this)) return;
        var patch = MetadataFields.Validate(fields.Where(x => x.Value.Enabled.IsChecked == true).ToDictionary(x => x.Key, x => (string?)x.Value.Value.Text ?? ""));
        if (patch.Count == 0) return;
        if(local.IsChecked!=true&&patch.Keys.Any(MetadataFields.IsLocalOnlyField))throw new ArgumentException("Collection metadata is library-only. Select Save in library only and try again.");
        RequireWritable();
        if (local.IsChecked == true)
        {
            var plans=books.Select(book=>new DataPlan(book.Id,book.Path,patch.Where(p=>book.Field(p.Key)!=p.Value).Select(p=>new FieldChange(p.Key,book.Field(p.Key),p.Value,book.LocalOverrides.ContainsKey(p.Key),book.LocalOverrides.GetValueOrDefault(p.Key))).ToArray())).Where(p=>p.Changes.Count>0).ToArray();
            var result=DataManager.CommitBatch(library,plans,Persist);
            RebuildFacets();Refresh();status.Text=$"Saved library metadata for {result.Updated} comics; no files changed. Undo via Data Manager.";
            return;
        }
        active = new CancellationTokenSource();
        var results=new List<MetadataEditResult>();var changed=new List<LibraryBook>();
        var token=active.Token;
        try{
            foreach(var book in books){
                token.ThrowIfCancellationRequested();
                try{
                    string? backup=await Task.Run(()=>ZipMetadataWriter.Edit(book.Path,patch,true,token),token);
                    results.Add(new(book.Path,true,backup,null));
                    foreach(string field in patch.Keys)book.LocalOverrides.Remove(field);
                    book.ApplyFields(patch,false);changed.Add(book);
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){results.Add(new(book.Path,false,null,ex.Message));}
                status.Text=$"Metadata: {changed.Count} saved; {results.Count(r=>!r.Success)} failed.";
            }
        }finally{
            try{
                if(changed.Count>0){
                    library.Merge(await Task.Run(()=>changed.Select(b=>LocalLibrary.Inspect(b.Path)).ToList()));
                    library.LastDataEdits.Clear();Save();
                }
            }finally{active.Dispose();active=null;Refresh();}
        }
        status.Text=$"{changed.Count} saved; {results.Count(r=>!r.Success)} failed. "+string.Join(" | ",results.Where(r=>!r.Success).Take(3).Select(r=>Path.GetFileName(r.Path)+": "+r.Error));
    }
    private async Task EditCustomMetadata()
    {
        RequireWritable();
        var books=Selected();if(books.Length==0)throw new InvalidOperationException("Select comics.");
        var window=new Window{Title="Edit custom metadata",Width=680,Height=500,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var panel=new StackPanel{Spacing=8};
        panel.Children.Add(new TextBlock{Text="Custom values are case-insensitive library-only fields. Set or remove one named value across the selected comics. Other custom values are preserved.",TextWrapping=TextWrapping.Wrap});
        var key=new TextBox{Watermark="Custom field name"};
        var value=new TextBox{Watermark="Custom field value",AcceptsReturn=true};
        var remove=new CheckBox{Content="Remove this custom field"};
        panel.Children.Add(key);panel.Children.Add(value);panel.Children.Add(remove);
        var review=new ListBox();
        var note=new TextBlock{TextWrapping=TextWrapping.Wrap};
        IReadOnlyList<DataPlan> plans=[];
        var preview=new Button{Content="Preview changes"};
        var apply=new Button{Content="Apply reviewed changes",IsEnabled=false};
        void Invalidate(){plans=[];apply.IsEnabled=false;review.ItemsSource=null;}
        key.TextChanged+=(_,_)=>Invalidate();value.TextChanged+=(_,_)=>Invalidate();remove.IsCheckedChanged+=(_,_)=>Invalidate();
        preview.Click+=(_,_)=>{
            try{
                if(string.IsNullOrWhiteSpace(key.Text))throw new ArgumentException("Enter a custom field name.");
                if(remove.IsChecked!=true&&string.IsNullOrEmpty(value.Text))throw new ArgumentException("Enter a value or select Remove.");
                var changes=new List<DataPlan>();
                var lines=new List<string>();
                foreach(var book in books){
                    string? before=book.Field(CustomMetadata.Field);
                    string after=CustomMetadata.Set(before,key.Text,remove.IsChecked==true?null:value.Text);
                    if((before??"")==after)continue;
                    changes.Add(new(book.Id,book.Path,new[]{new FieldChange(CustomMetadata.Field,before,after,book.LocalOverrides.ContainsKey(CustomMetadata.Field),book.LocalOverrides.GetValueOrDefault(CustomMetadata.Field))}));
                    lines.Add(book.Series+" #"+book.Number+" | "+(CustomMetadata.Get(before,key.Text)??"(unset)")+" → "+(CustomMetadata.Get(after,key.Text)??"(unset)"));
                }
                plans=changes;review.ItemsSource=lines;apply.IsEnabled=plans.Count>0;note.Text=$"{plans.Count:N0} records would change.";
            }catch(Exception ex){Invalidate();note.Text=ex.Message;}
        };
        apply.Click+=(_,_)=>window.Close(true);panel.Children.Add(preview);panel.Children.Add(apply);panel.Children.Add(note);
        DockPanel.SetDock(panel,Dock.Top);dock.Children.Add(panel);dock.Children.Add(review);window.Content=dock;
        if(!await window.ShowDialog<bool>(this))return;
        var result=DataManager.CommitBatch(library,plans,Persist);RebuildFacets();Refresh();
        status.Text=$"Updated custom metadata for {result.Updated:N0} comics. Undo via Data Manager.";
    }
    private async Task<OnlineVolume?> ChooseOnlineVolume(ComicVineClient client,string key,OnlineRun run,CancellationToken token)
    {
        var dialog=new Window{Title="Match Comic Vine volume — "+run.Series,Width=850,Height=590,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var top=new StackPanel{Spacing=8};
        top.Children.Add(new TextBlock{Text=run.ToString()+" — select the exact online volume. Skip this run if uncertain.",TextWrapping=TextWrapping.Wrap});
        var query=new TextBox{Text=run.Series,Watermark="Series title"};
        var id=new TextBox{Watermark="Optional exact numeric volume ID"};
        var searchButton=new Button{Content="Search volumes"};
        var statusText=new TextBlock{TextWrapping=TextWrapping.Wrap};
        top.Children.Add(query);top.Children.Add(id);top.Children.Add(searchButton);top.Children.Add(statusText);
        DockPanel.SetDock(top,Dock.Top);dock.Children.Add(top);
        var choices=new ListBox();
        var bottom=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        var choose=new Button{Content="Use selected volume",IsEnabled=false};
        var exact=new Button{Content="Use exact ID"};
        var skip=new Button{Content="Skip run"};
        choices.SelectionChanged+=(_,_)=>choose.IsEnabled=choices.SelectedItem is OnlineVolume;
        choose.Click+=(_,_)=>dialog.Close(choices.SelectedItem as OnlineVolume);
         skip.Click+=(_,_)=>dialog.Close(null);
        bottom.Children.Add(choose);bottom.Children.Add(exact);bottom.Children.Add(skip);DockPanel.SetDock(bottom,Dock.Bottom);dock.Children.Add(bottom);dock.Children.Add(choices);dialog.Content=dock;
        bool searching=false,closed=false;
        using var searchLifetime=CancellationTokenSource.CreateLinkedTokenSource(token);
        async Task Search()
        {
            if(searching||closed)return;searching=true;searchButton.IsEnabled=false;exact.IsEnabled=false;choose.IsEnabled=false;statusText.Text="Searching Comic Vine…";
            try{
                var volumes=await client.SearchVolumesAsync(key,query.Text??"",searchLifetime.Token);
                if(!closed){choices.ItemsSource=ComicVineBatch.RankVolumes(run,volumes);statusText.Text=volumes.Count==0?"No matches; change the title or enter the exact ID.":$"{volumes.Count} possible volumes.";}
            }catch(OperationCanceledException){if(!closed)dialog.Close(null);}
            catch(Exception ex){if(!closed)statusText.Text=ex.Message;}
            finally{searching=false;if(!closed){searchButton.IsEnabled=true;exact.IsEnabled=true;choose.IsEnabled=choices.SelectedItem is OnlineVolume;}}
        }
        exact.Click+=async(_,_)=>{
            if(searching||closed)return;
            if(!int.TryParse(id.Text,out int parsed)||parsed<=0){statusText.Text="Enter a positive volume ID.";return;}
            searching=true;exact.IsEnabled=false;searchButton.IsEnabled=false;choose.IsEnabled=false;
            try{
                statusText.Text="Verifying volume ID…";
                var found=await client.GetVolumeAsync(key,parsed,searchLifetime.Token);
                if(!closed){choices.ItemsSource=new[]{found};choices.SelectedIndex=0;statusText.Text="Verified volume. Review the details, then select Use selected volume.";}
            }catch(OperationCanceledException){if(!closed)dialog.Close(null);}
            catch(Exception ex){if(!closed)statusText.Text=ex.Message;}
            finally{searching=false;if(!closed){exact.IsEnabled=true;searchButton.IsEnabled=true;choose.IsEnabled=choices.SelectedItem is OnlineVolume;}}
        };
        using var cancellation=token.Register(()=>Avalonia.Threading.Dispatcher.UIThread.Post(()=>{if(!closed)dialog.Close(null);}));
        dialog.Closed+=(_,_)=>{closed=true;searchLifetime.Cancel();};
        searchButton.Click+=async(_,_)=>await Search();
        dialog.Opened+=async(_,_)=>{if(!string.IsNullOrWhiteSpace(query.Text))await Search();};
        return await dialog.ShowDialog<OnlineVolume?>(this);
    }

    private async Task TestComicVineConnection()
    {
        RequireWritable();
        string keyPath=Path.Combine(Path.GetDirectoryName(libraryPath)!,"comicvine.key");
        var key=new TextBox{Text=LocalApiKey.Load(keyPath),PasswordChar='●',Watermark="Comic Vine API key"};
        var remember=new CheckBox{Content="Save key after successful test (owner-only plaintext)",IsChecked=false};
        var note=new TextBlock{Text="Test a read-only volume search with Comic Vine. No comic records or archives are changed.",TextWrapping=TextWrapping.Wrap};
        var test=new Button{Content="Test connection"};
        var dialog=new Window{Title="Comic Vine connection test",Width=660,Height=330,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var form=new StackPanel{Margin=new Thickness(16),Spacing=10};
        foreach(var control in new Control[]{note,key,remember,test})form.Children.Add(control);
        dialog.Content=form;
        bool testing=false;
        dialog.Closing+=(_,e)=>{if(testing){e.Cancel=true;active?.Cancel();}};
        test.Click+=async(_,_)=>{
            if(testing)return;
            if(string.IsNullOrWhiteSpace(key.Text)){note.Text="Enter an API key.";return;}
            testing=true;test.IsEnabled=false;key.IsEnabled=false;remember.IsEnabled=false;
            active=new CancellationTokenSource();
            try{
                note.Text="Testing Comic Vine connection…";
                await new ComicVineClient().TestConnectionAsync(key.Text!,active.Token);
                if(remember.IsChecked==true)LocalApiKey.Save(keyPath,key.Text!);
                note.Text="Connection successful. Comic Vine returned a valid volume. No comic metadata changed.";
                status.Text="Comic Vine connection verified.";
            }catch(OperationCanceledException){note.Text="Connection test cancelled.";}
            catch(Exception ex){note.Text="Connection test failed: "+ex.Message;}
            finally{active.Dispose();active=null;testing=false;test.IsEnabled=true;key.IsEnabled=true;remember.IsEnabled=true;}
        };
        await dialog.ShowDialog(this);
    }

    private async Task ScrapeLeague()
    {
        RequireWritable();
        var books=Selected().DistinctBy(b=>b.Id).ToArray();
        if(books.Length==0)throw new InvalidOperationException("Select one or more comics.");
        var urls=new TextBox{AcceptsReturn=true,Height=180,TextWrapping=TextWrapping.Wrap,Watermark="One public issue URL per line"};
        var permission=new CheckBox{Content="I have permission to retrieve these pages automatically",IsChecked=false};
        var fill=new CheckBox{Content="Only fill empty fields (recommended)",IsChecked=true};
        var fetch=new Button{Content="Retrieve and preview",IsEnabled=false};
        var dialog=new Window{Title="League of Comic Geeks — experimental provider",Width=760,Height=500,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new StackPanel{Margin=new Thickness(16),Spacing=10};
        panel.Children.Add(new TextBlock{Text=$"Selected {books.Length} comics. Paste up to 100 public issue links from League of Comic Geeks. This prototype does not search the site or log in. Confirm that the site permits your automated access before continuing. No Comic Vine key is needed. Only unique matching series/issue numbers are eligible; review the edition before saving. All writes are library-only.",TextWrapping=TextWrapping.Wrap});
        foreach(Control item in new Control[]{urls,permission,fill,fetch})panel.Children.Add(item);
        permission.IsCheckedChanged+=(_,_)=>fetch.IsEnabled=permission.IsChecked==true;
        fetch.Click+=(_,_)=>dialog.Close(true);
        dialog.Content=panel;
        if(!await dialog.ShowDialog<bool>(this)||permission.IsChecked!=true)return;
        var links=(urls.Text??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .Select(s=>LeagueComicGeeksClient.IssueUri(s).AbsoluteUri).Distinct().ToArray();
        if(links.Length==0||links.Length>100)throw new ArgumentException("Enter 1–100 unique issue URLs.");
        active=new CancellationTokenSource();var token=active.Token;
        using var client=new LeagueComicGeeksClient();
        var hits=new List<LeagueIssue>();var report=new List<string>();
        try{
            foreach(var link in links){
                token.ThrowIfCancellationRequested();
                status.Text=$"League of Comic Geeks: {hits.Count}/{links.Length} pages parsed";
                try{hits.Add(await client.FetchAsync(link,token));}
                catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}
                catch(Exception ex){report.Add(link+" — "+ex.Message+"; remaining requests stopped.");break;}
            }
            var matches=new List<(LibraryBook Book,LeagueIssue Issue,Dictionary<string,string?> Patch)>();
            foreach(var issue in hits){
                token.ThrowIfCancellationRequested();
                var candidates=books.Where(b=>LeagueComicGeeksClient.Matches(issue,b)).ToArray();
                if(candidates.Length!=1||hits.Count(h=>candidates.Length==1&&LeagueComicGeeksClient.Matches(h,candidates[0]))!=1){
                    report.Add(issue.Series+" #"+issue.Number+" — missing or ambiguous match; skipped");continue;
                }
                var book=candidates[0];
                try{
                    var patch=LeagueComicGeeksClient.Changes(issue,book,fill.IsChecked==true);
                    if(patch.Count==0){report.Add(issue.Series+" #"+issue.Number+" — no changes");continue;}
                    matches.Add((book,issue,patch));
                }catch(Exception ex){report.Add(issue.Series+" #"+issue.Number+" — "+ex.Message);}
            }
            var confirm=new Window{Title="Review League of Comic Geeks metadata",Width=1000,Height=700,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var dock=new DockPanel{Margin=new Thickness(12)};
            var header=new TextBlock{Text=$"{matches.Count} comics have proposed edits. Verify each source URL, run and edition before applying. Changes affect only the experimental local library, not your comic archives.",TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
            var choices=matches.Select(m=>new CheckBox{Content=m.Book.Series+" #"+m.Book.Number+" | "+m.Book.Path+" | "+m.Issue.Url,IsChecked=false}).ToArray();
            var changes=new StackPanel{Spacing=6};
            foreach(var line in report)changes.Children.Add(new TextBlock{Text=line,TextWrapping=TextWrapping.Wrap});
            for(int i=0;i<matches.Count;i++){
                changes.Children.Add(choices[i]);
                foreach(var p in matches[i].Patch)changes.Children.Add(new TextBlock{Text=p.Key+": "+(matches[i].Book.Field(p.Key)??"(unset)")+" → "+p.Value,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(20,0,0,0)});
            }
            var apply=new Button{Content="Apply checked matches (undo available)",IsEnabled=matches.Count>0};
            apply.Click+=(_,_)=>confirm.Close(true);DockPanel.SetDock(apply,Dock.Bottom);dock.Children.Add(apply);
            dock.Children.Add(new ScrollViewer{Content=changes});confirm.Content=dock;
            if(!await confirm.ShowDialog<bool>(this))return;
            token.ThrowIfCancellationRequested();
            var plans=matches.Where((m,i)=>choices[i].IsChecked==true).Select(m=>new DataPlan(m.Book.Id,m.Book.Path,
                m.Patch.Select(p=>new FieldChange(p.Key,m.Book.Field(p.Key),p.Value,m.Book.LocalOverrides.ContainsKey(p.Key),m.Book.LocalOverrides.GetValueOrDefault(p.Key))).ToArray())).ToArray();
            if(plans.Length==0){status.Text="No League metadata approved.";return;}
            var result=DataManager.CommitBatch(library,plans,Persist);
            RebuildFacets();status.Text=$"League of Comic Geeks: {result.Updated} saved, {result.Skipped} skipped.";
        }finally{active.Dispose();active=null;Refresh();}
    }

    private async Task Scrape()
    {
        RequireWritable();
        var books=Selected();
        if(books.Length==0)throw new InvalidOperationException("Select one or more comics.");
        var runs=ComicVineBatch.Group(books);
        string keyPath=Path.Combine(Path.GetDirectoryName(libraryPath)!,"comicvine.key");
        var key=new TextBox{Text=LocalApiKey.Load(keyPath),PasswordChar='●',Watermark="Comic Vine API key"};
        var remember=new CheckBox{Content="Remember key (owner-only plaintext file)",IsChecked=true};
        var detailed=new CheckBox{Content="Fetch individual credits, characters and story arcs (one extra request per issue)",IsChecked=false};
        var local=new CheckBox{Content="Save to library only (all formats; no archive changes)",IsChecked=true};
        var fill=new CheckBox{Content="Only fill empty fields",IsChecked=false};
        var lookup=new Button{Content="Match selected runs"};
        var dialog=new Window{Title="Comic Vine — multi-series batch lookup",Width=700,Height=530,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(12)};
        var form=new StackPanel{Spacing=8};
        form.Children.Add(new TextBlock{Text=$"Selected {books.Length:N0} comics across {runs.Count:N0} series/volume groups. Choose the correct volume for each run; no metadata is saved until you approve the combined preview.",TextWrapping=TextWrapping.Wrap});
        foreach(Control control in new Control[]{key,remember,detailed,local,fill,lookup})form.Children.Add(control);
        DockPanel.SetDock(form,Dock.Top);dock.Children.Add(form);dock.Children.Add(new ListBox{ItemsSource=runs});dialog.Content=dock;
        lookup.Click+=(_,_)=>dialog.Close(true);
        if(!await dialog.ShowDialog<bool>(this))return;
        if(string.IsNullOrWhiteSpace(key.Text))throw new ArgumentException("Enter an API key.");
        string apiKey=key.Text;
        if(remember.IsChecked==true)LocalApiKey.Save(keyPath,apiKey);
        else if(File.Exists(keyPath))File.Delete(keyPath);
        active=new CancellationTokenSource();
        var token=active.Token;
        var client=new ComicVineClient();
        var matches=new List<(LibraryBook Book,OnlineIssue Issue,Dictionary<string,string?> Patch)>();
        var reviewLines=new List<string>();var errors=new List<string>();
        var detailsCache=new Dictionary<int,OnlineIssue>();
        var issueCache=new Dictionary<int,Dictionary<string,OnlineIssue>>();
        int saved=0,failed=0,runNumber=0;
        var successfulEmbedded=new List<LibraryBook>();
        try{
            foreach(var run in runs){
                token.ThrowIfCancellationRequested();runNumber++;
                status.Text=$"Matching run {runNumber}/{runs.Count}: {run.Series}";
                var chosen=await ChooseOnlineVolume(client,apiKey,run,token);
                token.ThrowIfCancellationRequested();
                if(chosen==null){reviewLines.Add(run.ToString()+" — skipped");continue;}
                try{
                    if(!issueCache.TryGetValue(chosen.Id,out var issues)){
                        issues=ComicVineBatch.UniqueIndex(await client.GetVolumeIssuesAsync(apiKey,chosen.Id,new Progress<int>(n=>status.Text=$"{run.Series}: fetched {n} issues…"),token));
                        issueCache[chosen.Id]=issues;
                    }
                    foreach(var book in run.Books){
                        token.ThrowIfCancellationRequested();
                        string label=run.Series+" #"+book.Number;
                        if(!issues.TryGetValue(ComicVineClient.NormalizeIssue(book.Number),out var issue)){reviewLines.Add(label+" — no unique match");continue;}
                        if(detailed.IsChecked==true&&issue.Id>0){
                            try{
                                if(!detailsCache.TryGetValue(issue.Id,out var detail)){
                                    status.Text="Fetching credits: "+label;
                                    detail=await client.GetIssueDetailsAsync(apiKey,issue.Id,token);
                                    detailsCache[issue.Id]=detail;
                                }
                                if(ComicVineClient.NormalizeIssue(detail.Number)!=ComicVineClient.NormalizeIssue(issue.Number))throw new IOException("Issue number changed between responses.");
                                issue=detail;
                            }catch(OperationCanceledException){throw;}
                            catch(Exception ex){errors.Add(label+": credits unavailable ("+ex.Message+")");}
                        }
                        try{
                            var patch=ComicVineBatch.Changes(book,issue,chosen,fill.IsChecked==true);
                            if(patch.Count>0)matches.Add((book,issue,patch));
                            reviewLines.Add(label+" — "+issue.Title+" ("+issue.Date+") — volume "+chosen.Id+" — "+patch.Count+" changed fields");
                        }catch(Exception ex){errors.Add(label+": "+ex.Message);}
                    }
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){errors.Add(run.ToString()+": "+ex.Message);}
            }
            var confirm=new Window{Title="Review Comic Vine batch changes",Width=1000,Height=700,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var reviewDock=new DockPanel{Margin=new Thickness(12)};
            var header=new TextBlock{Text=$"{matches.Count:N0} of {books.Length:N0} comics have changes. {errors.Count} warnings. Review the run/volume matches and old/new field values before applying.",TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(header,Dock.Top);reviewDock.Children.Add(header);
            var enabled=matches.SelectMany(x=>x.Patch.Keys).Distinct().Order().ToDictionary(k=>k,k=>new CheckBox{Content=k,IsChecked=true,Margin=new Thickness(4)});
            var fields=new WrapPanel{Orientation=Orientation.Horizontal};
            foreach(var check in enabled.Values)fields.Children.Add(check);
            var bottom=new StackPanel{Spacing=8};bottom.Children.Add(new ScrollViewer{Content=fields,MaxHeight=100});
            var commit=new Button{Content=local.IsChecked==true?"Apply library changes (undo available)":"Write selected fields to ZIP archives with backups",IsEnabled=matches.Count>0};
            commit.Click+=(_,_)=>confirm.Close(true);bottom.Children.Add(commit);
            DockPanel.SetDock(bottom,Dock.Bottom);reviewDock.Children.Add(bottom);
            reviewDock.Children.Add(new ListBox{ItemsSource=reviewLines.Concat(errors).Concat(matches.SelectMany(m=>m.Patch.Select(p=>m.Book.Series+" #"+m.Book.Number+" | "+p.Key+": "+(m.Book.Field(p.Key)??"(unset)")+" → "+(p.Value??"(unset)")))).ToArray()});
            confirm.Content=reviewDock;
            if(!await confirm.ShowDialog<bool>(this))return;
            token.ThrowIfCancellationRequested();
            if(local.IsChecked==true){
                var plans=matches.Select(m=>new DataPlan(m.Book.Id,m.Book.Path,m.Patch.Where(p=>enabled[p.Key].IsChecked==true).Select(p=>new FieldChange(p.Key,m.Book.Field(p.Key),p.Value,m.Book.LocalOverrides.ContainsKey(p.Key),m.Book.LocalOverrides.GetValueOrDefault(p.Key))).ToArray())).Where(p=>p.Changes.Count>0).ToArray();
                var result=DataManager.CommitBatch(library,plans,Persist);saved=result.Updated;failed=result.Skipped;RebuildFacets();
            }else{
                foreach(var match in matches){
                    token.ThrowIfCancellationRequested();
                    var patch=match.Patch.Where(p=>enabled[p.Key].IsChecked==true).ToDictionary(p=>p.Key,p=>p.Value);
                    if(patch.Count==0)continue;
                    try{
                        await Task.Run(()=>ZipMetadataWriter.Edit(match.Book.Path,patch,true,token),token);
                        foreach(var field in patch.Keys)match.Book.LocalOverrides.Remove(field);
                        match.Book.ApplyFields(patch,false);successfulEmbedded.Add(match.Book);saved++;
                    }catch(OperationCanceledException){throw;}
                    catch(Exception ex){failed++;errors.Add(Path.GetFileName(match.Book.Path)+": "+ex.Message);}
                    status.Text=$"Comic Vine: {saved} saved, {failed} failed";
                }
            }
        }finally{
            try{
                if(successfulEmbedded.Count>0){
                    library.Merge(await Task.Run(()=>successfulEmbedded.Select(b=>LocalLibrary.Inspect(b.Path)).ToList()));
                    library.LastDataEdits.Clear();Save();
                }
            }finally{active.Dispose();active=null;Refresh();}
        }
        status.Text=$"Comic Vine: {saved} saved, {failed} failed, {books.Length-saved-failed} unchanged/skipped. "+string.Join(" | ",errors.Take(3));
    }

    private Task Mark(bool value)
    {
        RequireWritable();
        foreach (var book in Selected()) book.Read = value;
        Save(); Refresh(); return Task.CompletedTask;
    }
    private async Task ExportPages()
    {
        RequireWritable();
        var selected=Selected();
        if(selected.Length!=1)throw new InvalidOperationException("Select one comic.");
        string path=selected[0].Path;
        active=new CancellationTokenSource();
        try{
            var file=new FileInfo(path);
            long length=file.Length,ticks=file.LastWriteTimeUtc.Ticks;
            var pages=await Task.Run(()=>ComicArchive.ListPages(path,active.Token),active.Token);
            if(pages.Count==0)throw new InvalidDataException("No image pages found.");
            var request=await new PageExportWindow(path,pages).ShowDialog<PageExportRequest?>(this);
            if(request==null)return;
            string extension=request.SingleImage?(request.Edits.ContainsKey(request.Order[0])||ArchiveDetector.DetectFile(path)==ArchiveFormat.Pdf?".png":Path.GetExtension(pages[request.Order[0]].Name)):".cbz";
            var destination=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{
                Title=request.SingleImage?"Export image":"Export new comic",
                SuggestedFileName=Path.GetFileNameWithoutExtension(path)+(request.SingleImage?"-page-"+(request.Order[0]+1):"-edited")+extension,
                DefaultExtension=extension.TrimStart('.'),
                FileTypeChoices=new[]{new FilePickerFileType(request.SingleImage?"Page image":"Comic archive"){Patterns=new[]{"*"+extension}}}
            });
            if(destination==null)return;
            string output=destination.TryGetLocalPath()??throw new IOException("Choose a local file.");
            await Task.Run(()=>{
                file.Refresh();
                if(file.Length!=length||file.LastWriteTimeUtc.Ticks!=ticks)throw new IOException("Source changed while selecting pages.");
                if(request.SingleImage){
                    var edit=request.Edits.GetValueOrDefault(request.Order[0]);
                    PageExport.ExportImage(path,pages[request.Order[0]],output,active.Token,edit==null?null:bytes=>PagePixels.Transform(bytes,edit));
                }else PageExport.CreateComic(path,output,request.Order,token:active.Token,transform:(index,bytes)=>
                    request.Edits.TryGetValue(index,out var edit)?PagePixels.Transform(bytes,edit):null);
            },active.Token);
            status.Text="Exported: "+output+" — original unchanged.";
        }finally{active.Dispose();active=null;}
    }

    private async Task EditPages()
    {
        RequireWritable();
        var selected=Selected();
        if(selected.Length!=1)throw new InvalidOperationException("Select one ZIP-based comic.");
        var book=selected[0];
        active=new CancellationTokenSource();
        try{
            var snapshot=await Task.Run(()=>{
                if(ArchiveDetector.DetectFile(book.Path)!=ArchiveFormat.Zip)throw new NotSupportedException("Page metadata editing requires a ZIP-based comic.");
                var file=new FileInfo(book.Path);long length=file.Length,ticks=file.LastWriteTimeUtc.Ticks;
                var pages=ComicArchive.ListPages(book.Path,active.Token);
                var metadata=ComicArchive.ReadMetadata(book.Path,active.Token)?.GetPages()??[];
                return(pages,metadata,length,ticks);
            },active.Token);
            if(snapshot.pages.Count==0)throw new InvalidDataException("No pages found.");
            var changes=await new PageEditorWindow(book.Path,snapshot.pages,snapshot.metadata).ShowDialog<PageMetadata[]?>(this);
            if(changes==null||changes.Length==0)return;
            var backup=await Task.Run(()=>{
                var info=new FileInfo(book.Path);
                if(info.Length!=snapshot.length||info.LastWriteTimeUtc.Ticks!=snapshot.ticks)throw new IOException("Archive changed while editing pages.");
                return ZipMetadataWriter.EditPages(book.Path,changes,active.Token);
            },active.Token);
            status.Text=$"Saved {changes.Length} page metadata records. Backup: {backup}";
        }finally{active.Dispose();active=null;}
    }

    private async Task<bool> RunReaderResizeEvents(int width,int height,bool twoPage,CancellationToken token)
    {
        if(!File.Exists(EventTrustPath)||loadFailed||lockFailed)return twoPage;
        var commands=await Task.Run(()=>PluginEventTrust.Authorized(PluginRoot,EventTrustPath,"ReaderResized"),token);
        foreach(var command in commands){
            token.ThrowIfCancellationRequested();
            var request=PluginSnapshot(command,Array.Empty<LibraryBook>()) with{ReaderWidth=width,ReaderHeight=height,TwoPageDisplay=twoPage};
            twoPage=await ScriptWorker.RunEventAsync(request,token);
        }
        return twoPage;
    }
    private async Task Read()
    {
        if(active!=null)throw new InvalidOperationException("Another operation is running.");
        var selected = Selected();
        if (selected.Length != 1) throw new InvalidOperationException("Select exactly one comic to read.");
        await ReadBook(selected[0],!lockFailed&&!loadFailed);
    }
    private async Task OpenComicFiles()
    {
        if(active!=null)throw new InvalidOperationException("Another operation is running.");
        var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Open comic file",AllowMultiple=true,FileTypeFilter=new[]{new FilePickerFileType("Comic archives"){Patterns=new[]{"*.cbz","*.cbr","*.cb7","*.cbt","*.zip","*.rar","*.7z","*.tar","*.pdf"}}}});
        foreach(var file in files)if(file.TryGetLocalPath() is string path)await OpenExternal(path);
    }
    private async Task OpenExternal(string path)
    {
        if(active!=null)throw new InvalidOperationException("Another operation is running.");
        path=Path.GetFullPath(path);
        if(!LocalLibrary.IsComicPath(path)||!File.Exists(path))throw new IOException("Comic file is unavailable: "+path);
        var existing=library.Books.FirstOrDefault(b=>b.Path==path);
        var book=existing??await Task.Run(()=>LocalLibrary.Inspect(path));
        await ReadBook(book,existing!=null&&!lockFailed&&!loadFailed);
        if(existing==null)status.Text="Standalone comic opened. Add its folder to save reading progress in the library.";
    }
    private async Task ReadBook(LibraryBook book,bool persist)
    {
        if(!persist)book=new LibraryBook{Id=book.Id,Path=book.Path,Series=book.Series,Number=book.Number,Title=book.Title,Volume=book.Volume,Year=book.Year,LastPage=book.LastPage,Read=book.Read,RightToLeft=book.RightToLeft,Bookmarks=book.Bookmarks.ToList(),Metadata=new(book.Metadata)};
        var snapshot=await Task.Run(()=>{
            var pages=ComicArchive.ListPages(book.Path);
            IReadOnlyList<PageMetadata> annotations=[];
            try{annotations=ComicArchive.ReadMetadata(book.Path)?.GetPages()??[];}catch(Exception){}
            return(pages,annotations);
        });
        if(snapshot.pages.Count==0)throw new InvalidDataException("No image pages found.");
        if(persist)await RunPluginEvents("BookOpened",book);
        var reader=new ReaderWindow(book,snapshot.pages,snapshot.annotations,persist?RunReaderResizeEvents:null);
        await reader.ShowDialog(this);
        if(persist){Save();Refresh();}
    }
}

internal sealed class ReaderWindow : Window
{
    private readonly LibraryBook book;
    private readonly IReadOnlyList<ComicPage> pages;
    private readonly IReadOnlyDictionary<int,PageMetadata> annotations;
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    private readonly Image second = new() { Stretch = Stretch.Uniform };
    private readonly Grid spread = new() { ColumnDefinitions = new ColumnDefinitions("*,*") };
    private readonly ScrollViewer scroll;
    private readonly TextBlock caption = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox jump = new() { Width=75 };
    private readonly ComboBox zoom = new() { ItemsSource = new[]{"Fit window","Actual size","150%","200%"}, SelectedIndex=0 };
    private readonly ComboBox bookmarks = new() { Width=120 };
    private readonly CheckBox doublePage = new() { Content="Two pages" };
    private readonly CheckBox rtl = new() { Content="Right to left" };
    private readonly CancellationTokenSource lifetime = new();
    private int page;
    private bool busy;
    private bool closed;
    private int renderedPage = -1;
    private readonly DispatcherTimer resizeDelay=new(){Interval=TimeSpan.FromMilliseconds(650)};
    private readonly CancellationTokenSource resizeLifetime=new();
    private bool resizeRunning;
    public ReaderWindow(LibraryBook book, IReadOnlyList<ComicPage> pages,IEnumerable<PageMetadata>? metadata=null,Func<int,int,bool,CancellationToken,Task<bool>>? onResize=null)
    {
        this.book = book; this.pages = pages;
        annotations=(metadata??[]).ToDictionary(p=>p.Image);
        page = Math.Clamp(book.LastPage, 0, pages.Count - 1);
        Title = book.ToString(); Width = 1100; Height = 850;
        rtl.IsChecked=book.RightToLeft;
        var bar = new WrapPanel { Orientation = Orientation.Horizontal };
        Button Action(string label,Func<Task> action)
        {
            var button=new Button {Content=label,Margin=new Thickness(2)};
            button.Click+=async(_,_)=>{try{await action();}catch(Exception ex){caption.Text=ex.Message;}};
            bar.Children.Add(button); return button;
        }
        Action("First",()=>Navigate(0));
        Action("Previous",()=>Navigate(PreviousPage));
        Action("Next",()=>Navigate(page+Step));
        Action("Last",()=>Navigate(pages.Count-1));
        bar.Children.Add(jump);
        Action("Go",()=>int.TryParse(jump.Text,out int n)&&n>=1&&n<=pages.Count?Navigate(n-1):Task.CompletedTask);
        bar.Children.Add(zoom); bar.Children.Add(doublePage); bar.Children.Add(rtl);
        Action("Fullscreen",()=>{WindowState=WindowState==WindowState.FullScreen?WindowState.Normal:WindowState.FullScreen;return Task.CompletedTask;});
        Action("Bookmark",()=>{if(renderedPage>=0){if(!book.Bookmarks.Remove(renderedPage))book.Bookmarks.Add(renderedPage);RefreshBookmarks();}return Task.CompletedTask;});
        bar.Children.Add(bookmarks);
        Action("Go to bookmark",()=>bookmarks.SelectedItem is int target?Navigate(target-1):Task.CompletedTask);
        bar.Children.Add(caption);
        spread.Children.Add(image); spread.Children.Add(second); Grid.SetColumn(second,1);
        scroll=new ScrollViewer {Content=spread,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};
        var dock=new DockPanel();DockPanel.SetDock(bar,Dock.Top);dock.Children.Add(bar);dock.Children.Add(scroll);Content=dock;
        zoom.SelectionChanged+=(_,_)=>ApplyZoom();
        doublePage.IsCheckedChanged+=async(_,_)=>{if(!busy&&!closed)await Render();};
        rtl.IsCheckedChanged+=(_,_)=>{book.RightToLeft=rtl.IsChecked==true;ArrangePages();};
        KeyDown+=async(_,e)=>{
            if(e.Source is TextBox || e.Source is ComboBox)return;
            if(e.Key==Key.Right||e.Key==Key.Left||e.Key==Key.PageDown||e.Key==Key.PageUp){
                int direction=e.Key is Key.Right or Key.PageDown?1:-1;
                if(book.RightToLeft&&(e.Key is Key.Left or Key.Right))direction=-direction;
                e.Handled=true;await Navigate(direction>0?page+Step:PreviousPage);
            }else if(e.Key==Key.Escape&&WindowState==WindowState.FullScreen){WindowState=WindowState.Normal;e.Handled=true;}
        };
        scroll.SizeChanged+=(_,_)=>ApplyZoom();
        if(onResize!=null){
            SizeChanged+=(_,_)=>{resizeDelay.Stop();resizeDelay.Start();};
            resizeDelay.Tick+=async(_,_)=>{
                resizeDelay.Stop();if(closed)return;
                if(resizeRunning||busy){resizeDelay.Start();return;}
                resizeRunning=true;
                try{
                    var next=await onResize(Math.Max(1,(int)scroll.Bounds.Width),Math.Max(1,(int)scroll.Bounds.Height),doublePage.IsChecked==true,resizeLifetime.Token);
                    if(!closed&&doublePage.IsChecked!=next){if(busy){resizeDelay.Start();return;}doublePage.IsChecked=next;}
                }catch(OperationCanceledException){}catch(Exception ex){if(!closed)caption.Text="Reader plugin: "+ex.Message;}
                finally{resizeRunning=false;if(closed)resizeLifetime.Dispose();}
            };
            Opened+=(_,_)=>resizeDelay.Start();
        }
        RefreshBookmarks();
        Opened+=async(_,_)=>await Render();
        Closed+=(_,_)=>{
            closed=true;resizeDelay.Stop();resizeLifetime.Cancel();if(!resizeRunning)resizeLifetime.Dispose();lifetime.Cancel();DisposeImage(image);DisposeImage(second);
            if(!busy)lifetime.Dispose();
        };
    }
    internal async Task SmokeCheck()
    {
        // Opened triggers an asynchronous initial render; wait for that operation to finish.
        for(int i=0;i<200&&busy;i++)await Task.Delay(20);
        if(renderedPage!=0||image.Source==null)throw new InvalidOperationException("Initial reader page failed.");
        doublePage.IsChecked=true;
        for(int i=0;i<200&&busy;i++)await Task.Delay(20);
        if(second.Source!=null)throw new InvalidOperationException("Front cover incorrectly paired.");
        await Navigate(1);
        if(renderedPage!=1||second.Source==null)throw new InvalidOperationException("Two-page reader spread failed.");
        rtl.IsChecked=true;
        if(Grid.GetColumn(image)!=1)throw new InvalidOperationException("Right-to-left layout failed.");
        zoom.SelectedIndex=2;
        if(image.Width<=0)throw new InvalidOperationException("Reader zoom failed.");
        await Navigate(PreviousPage);
        if(renderedPage!=0||second.Source!=null||book.LastPage!=0)throw new InvalidOperationException("Previous spread navigation failed.");
        Console.WriteLine("Reader image rendering, two-page layout, RTL, zoom and navigation passed.");
    }
    private int Step=>ReaderLayout.SpreadSize(page,pages.Count,doublePage.IsChecked==true,annotations);
    private int PreviousPage=>ReaderLayout.Previous(page,pages.Count,doublePage.IsChecked==true,annotations);
    private void RefreshBookmarks()
    {
        bookmarks.ItemsSource=book.Bookmarks.Concat(annotations.Values.Where(p=>!string.IsNullOrWhiteSpace(p.Bookmark)).Select(p=>p.Image)).Where(x=>x>=0&&x<pages.Count).Distinct().Order().Select(x=>x+1).ToArray();
        if(bookmarks.Items.Count>0)bookmarks.SelectedIndex=0;
    }
    private static void DisposeImage(Image target)
    {
        var old=target.Source as IDisposable;target.Source=null;old?.Dispose();
    }
    private void ArrangePages()
    {
        bool two=second.Source!=null;
        spread.ColumnDefinitions=new ColumnDefinitions(two?"*,*":"*");
        Grid.SetColumn(image,two&&book.RightToLeft?1:0);
        Grid.SetColumn(second,two&&!book.RightToLeft?1:0);
        second.IsVisible=two;
        ApplyZoom();
    }
    private void ApplyZoom()
    {
        if(scroll==null)return;
        bool fit=zoom.SelectedIndex<=0;
        double factor=zoom.SelectedIndex switch {2=>1.5,3=>2.0,_=>1.0};
        double width=scroll.Bounds.Width,height=scroll.Bounds.Height;
        int count=second.Source==null?1:2;
        foreach(var target in new[]{image,second})
        {
            target.Width=fit?Math.Max(1,width/count):target.Source is Bitmap bmp?bmp.PixelSize.Width*factor:double.NaN;
            target.Height=fit?Math.Max(1,height):target.Source is Bitmap bmp2?bmp2.PixelSize.Height*factor:double.NaN;
        }
    }
    private async Task Navigate(int target)
    {
        if(busy||closed)return;page=Math.Clamp(target,0,pages.Count-1);await Render();
    }
    private async Task Render()
    {
        if(busy||closed)return;
        busy=true;Bitmap? a=null,b=null;
        try{
            int current=page;bool two=Step==2;
            var bytes=await Task.Run(()=>{
                var first=ComicArchive.ReadPage(book.Path,pages[current],lifetime.Token);
                var next=two?ComicArchive.ReadPage(book.Path,pages[current+1],lifetime.Token):null;
                return(first,next);
            },lifetime.Token);
            if(closed)return;
            using(var stream=new MemoryStream(bytes.first))a=new Bitmap(stream);
            if(bytes.next!=null)using(var stream=new MemoryStream(bytes.next))b=new Bitmap(stream);
            DisposeImage(image);DisposeImage(second);
            image.Source=a;a=null;second.Source=b;b=null;
            ArrangePages();scroll.Offset=new Vector(0,0);
            renderedPage=current;book.LastPage=current;
            if(current+(two?1:0)>=pages.Count-1)book.Read=true;
            jump.Text=(current+1).ToString();
            caption.Text=two?$"{current+1}–{current+2} / {pages.Count}":$"{current+1} / {pages.Count}";
            if(annotations.TryGetValue(current,out var meta)&&!string.IsNullOrWhiteSpace(meta.Bookmark))caption.Text+=" — "+meta.Bookmark;
        }catch(OperationCanceledException){ }
        catch(Exception ex){caption.Text="Page error: "+ex.Message;}
        finally{a?.Dispose();b?.Dispose();busy=false;if(closed)lifetime.Dispose();}
    }
}
