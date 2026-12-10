using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ComicRack.Linux.Core;
using SkiaSharp;

namespace ComicRack.Linux.Desktop;

internal static class PluginVisualRenderer
{
    public static Control Panel(IEnumerable<PluginPanelRow> rows)
    {
        var panel=new StackPanel{Margin=new Thickness(16),Spacing=8};
        foreach(var row in PluginVisuals.ValidatePanel(rows)){
            if(row.Kind=="Link"){
                var link=new Button{Content=row.Label+" — "+row.Value};
                link.Click+=(_,_)=>{
                    if(Uri.TryCreate(row.Value,UriKind.Absolute,out var uri)&&uri.Scheme is "http" or "https")
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});
                };
                panel.Children.Add(link);
            }else panel.Children.Add(new TextBlock{Text=row.Kind=="Field"?row.Label+": "+row.Value:row.Value,TextWrapping=TextWrapping.Wrap,
                FontSize=row.Kind=="Heading"?20:14,FontWeight=row.Kind=="Heading"?FontWeight.SemiBold:FontWeight.Normal});
        }
        return new ScrollViewer{Content=panel};
    }
    public static byte[] Overlay(byte[]? cover,IReadOnlyList<PluginOverlayMark> marks,int width,int height)
    {
        if(width is <1 or >1024||height is <1 or >1024)throw new ArgumentException("Invalid overlay size.");
        using var surface=SKSurface.Create(new SKImageInfo(width,height,SKColorType.Rgba8888,SKAlphaType.Premul))??throw new InvalidOperationException("Cannot create thumbnail.");
        var canvas=surface.Canvas;canvas.Clear(new SKColor(42,45,49));
        if(cover!=null){
            using var source=SKBitmap.Decode(cover)??throw new InvalidDataException("Invalid cover.");
            float scale=Math.Min((float)width/source.Width,(float)height/source.Height);
            float w=source.Width*scale,h=source.Height*scale;
            canvas.DrawBitmap(source,new SKRect((width-w)/2,(height-h)/2,(width+w)/2,(height+h)/2));
        }
        foreach(var mark in marks){
            using var paint=new SKPaint{Color=SKColor.Parse(mark.Color),IsAntialias=true};
            if(mark.Kind=="DrawText"){
                paint.TextSize=mark.FontSize;
                canvas.DrawText(mark.Text,mark.X,mark.Y+mark.FontSize,paint);
            }else{
                paint.Style=mark.Kind=="DrawRectangle"?SKPaintStyle.Stroke:SKPaintStyle.Fill;
                paint.StrokeWidth=1;
                canvas.DrawRect(mark.X,mark.Y,mark.Width,mark.Height,paint);
            }
        }
        using var image=surface.Snapshot();
        using var data=image.Encode(SKEncodedImageFormat.Png,100)??throw new IOException("Cannot encode overlay thumbnail.");
        return data.ToArray();
    }
}
