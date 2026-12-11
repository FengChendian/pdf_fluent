using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using pdf_fluent.ViewModels;

namespace pdf_fluent.Controls;

/// <summary>Constant one-pixel blend textures avoid page-sized copies and PDF re-rendering.</summary>
internal sealed class PaperToneFilter : IDisposable
{
    private readonly WriteableBitmap _sepia = Solid(Color.Parse("#FBF8F1"));
    private readonly WriteableBitmap _white = Solid(Colors.White);
    private readonly WriteableBitmap _darkInk = Solid(Color.Parse("#DDE0E5"));
    private readonly WriteableBitmap _darkPaper = Solid(Color.Parse("#26282D"));

    private static WriteableBitmap Solid(Color color)
    {
        var bitmap = new WriteableBitmap(new PixelSize(1, 1), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var buffer = bitmap.Lock();
        Marshal.WriteInt32(buffer.Address, unchecked((int)(0xFF000000u | (uint)color.R << 16 | (uint)color.G << 8 | color.B)));
        return bitmap;
    }

    internal void Draw(DrawingContext context, Rect bounds, PaperTone tone)
    {
        if (tone == PaperTone.Sepia) Blend(context, bounds, _sepia, BitmapBlendingMode.Multiply);
        else if (tone == PaperTone.Dark)
        {
            Blend(context, bounds, _white, BitmapBlendingMode.Difference);
            Blend(context, bounds, _darkInk, BitmapBlendingMode.Multiply);
            Blend(context, bounds, _darkPaper, BitmapBlendingMode.Screen);
        }
    }

    public void Dispose()
    {
        _sepia.Dispose();
        _white.Dispose();
        _darkInk.Dispose();
        _darkPaper.Dispose();
    }

    private static void Blend(DrawingContext context, Rect bounds, Bitmap bitmap, BitmapBlendingMode mode)
    {
        using (context.PushRenderOptions(new RenderOptions { BitmapBlendingMode = mode }))
            context.DrawImage(bitmap, new Rect(bitmap.Size), bounds);
    }
}
