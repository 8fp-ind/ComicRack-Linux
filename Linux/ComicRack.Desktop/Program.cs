using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace ComicRack.Linux.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
}
public sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            bool smoke = desktop.Args?.Contains("--smoke-ui") == true;
            var window = new MainWindow(smoke);
            desktop.MainWindow = window;
            if (smoke) window.Opened += (_, _) =>
                Dispatcher.UIThread.Post(() => { Console.WriteLine("Desktop window opened."); desktop.Shutdown(); });
        }
        base.OnFrameworkInitializationCompleted();
    }
}
