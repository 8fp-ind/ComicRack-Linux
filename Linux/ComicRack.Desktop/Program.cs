using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using ComicRack.Linux.Core;
using System.IO.Compression;

namespace ComicRack.Linux.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length==3&&args[0]=="--script-worker")return ScriptWorker.Execute(args[1],args[2]);
        return AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
    }
}
public sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if(desktop.Args?.Contains("--smoke-data-manager")==true)
            {
                var library=new LocalLibrary{Books=new(){new LibraryBook{Series="Fixture",Publisher="Original"}}};
                var manager=new DataManagerWindow(library,library.Books,()=>{});
                desktop.MainWindow=manager;
                manager.Opened+=(_,_)=>Dispatcher.UIThread.Post(async()=>{
                    int exit=0;
                    try{await manager.SmokeCheck();}
                    catch(Exception ex){Console.Error.WriteLine(ex);exit=1;}
                    finally{desktop.Shutdown(exit);}
                });
                base.OnFrameworkInitializationCompleted();return;
            }
            if(desktop.Args?.Contains("--smoke-covers")==true)
            {
                string temporary=Directory.CreateTempSubdirectory("comicrack-cover-smoke-").FullName;
                string path=Path.Combine(temporary,"fixture.cbz");
                using(var archive=ZipFile.Open(path,ZipArchiveMode.Create))
                using(var output=archive.CreateEntry("page1.png").Open())
                    output.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABgAAAAgCAIAAACHPC9vAAAAJ0lEQVR4nGOUjNrCQA3ARBVTRg0aNWjUoFGDRg0aNWjUoFGDBtwgAK68AWcr1CRtAAAAAElFTkSuQmCC"));
                var covers=new CoverBrowserWindow(new[]{
                    new LibraryBook{Path=path,Series="Fixture",Publisher="Test",Volume="1",Number="1"},
                    new LibraryBook{Path=path,Series="Fixture",Publisher="Test",Volume="1",Number="2"}});
                desktop.MainWindow=covers;
                covers.Opened+=(_,_)=>Dispatcher.UIThread.Post(async()=>{
                    int exit=0;
                    try{await covers.SmokeCheck();}
                    catch(Exception ex){Console.Error.WriteLine(ex);exit=1;}
                    finally{Directory.Delete(temporary,true);desktop.Shutdown(exit);}
                });
                base.OnFrameworkInitializationCompleted();return;
            }
            bool smoke = desktop.Args?.Contains("--smoke-ui") == true;
            var window = new MainWindow(smoke);
            desktop.MainWindow = window;
            if (smoke) window.Opened += (_, _) =>
                Dispatcher.UIThread.Post(() => { Console.WriteLine("Desktop window opened."); desktop.Shutdown(); });
        }
        base.OnFrameworkInitializationCompleted();
    }
}
