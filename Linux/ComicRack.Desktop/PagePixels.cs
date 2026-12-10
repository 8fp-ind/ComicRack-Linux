using SkiaSharp;
using ComicRack.Linux.Core;

namespace ComicRack.Linux.Desktop;

internal sealed record PixelEdit(int Rotation,int Left,int Top,int Right,int Bottom)
{
    public bool IsIdentity=>Rotation==0&&Left==0&&Top==0&&Right==0&&Bottom==0;
}

internal static class PagePixels
{
    public static TransformedPage Transform(byte[] bytes,PixelEdit edit)
    {
        if(edit.Rotation is not (0 or 90 or 180 or 270)||edit.Left<0||edit.Top<0||edit.Right<0||edit.Bottom<0)
            throw new ArgumentException("Use nonnegative crop margins and a right-angle rotation.");
        using var data=SKData.CreateCopy(bytes);
        using var codec=SKCodec.Create(data)??throw new InvalidDataException("Unsupported image encoding.");
        if(codec.FrameCount>1)throw new NotSupportedException("Animated images cannot be edited without losing frames. Export the original instead.");
        int w=codec.Info.Width,h=codec.Info.Height;
        if(w<=0||h<=0||(long)w*h>40_000_000)throw new InvalidDataException("Image exceeds the 40 megapixel editing limit.");
        long cw=(long)w-edit.Left-edit.Right,ch=(long)h-edit.Top-edit.Bottom;
        if(cw<=0||ch<=0)throw new ArgumentException("Crop margins remove the entire image.");
        int width=(int)cw,height=(int)ch;
        bool quarter=edit.Rotation is 90 or 270;
        using var original=SKBitmap.Decode(data)??throw new InvalidDataException("Cannot decode image.");
        if(original.Width!=w||original.Height!=h)throw new InvalidDataException("Unexpected decoded dimensions.");
        using var result=new SKBitmap(new SKImageInfo(quarter?height:width,quarter?width:height,SKColorType.Rgba8888,SKAlphaType.Premul));
        using(var canvas=new SKCanvas(result)){
            canvas.Clear(SKColors.Transparent);
            switch(edit.Rotation){
                case 90:canvas.Translate(height,0);canvas.RotateDegrees(90);break;
                case 180:canvas.Translate(width,height);canvas.RotateDegrees(180);break;
                case 270:canvas.Translate(0,width);canvas.RotateDegrees(270);break;
            }
            canvas.DrawBitmap(original,new SKRect(edit.Left,edit.Top,edit.Left+width,edit.Top+height),new SKRect(0,0,width,height));
            canvas.Flush();
        }
        using var image=SKImage.FromBitmap(result);
        using var encoded=image.Encode(SKEncodedImageFormat.Png,100)??throw new InvalidDataException("PNG encoding failed.");
        if(encoded.Size>128L*1024*1024)throw new InvalidDataException("Edited image exceeds output size limit.");
        return new(encoded.ToArray(),result.Width,result.Height);
    }
}
