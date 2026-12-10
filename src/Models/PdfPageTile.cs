using Avalonia;
using Avalonia.Media.Imaging;

namespace pdf_fluent.Models;

internal readonly record struct PdfTileKey(int PageIndex, PixelSize PagePixels, int Column, int Row)
{
    public const int Edge = 1024;
    public const int Bleed = 2;

    public PixelRect Bounds => new(Column * Edge, Row * Edge,
        Math.Min(Edge, PagePixels.Width - Column * Edge), Math.Min(Edge, PagePixels.Height - Row * Edge));

    public PixelRect RenderBounds
    {
        get
        {
            PixelRect core = Bounds;
            int x = Math.Max(0, core.X - Bleed), y = Math.Max(0, core.Y - Bleed);
            return new PixelRect(x, y, (int)Math.Min(PagePixels.Width, (long)core.Right + Bleed) - x,
                (int)Math.Min(PagePixels.Height, (long)core.Bottom + Bleed) - y);
        }
    }

    public long RequiredBytes => (long)RenderBounds.Width * RenderBounds.Height * 4;
}

/// <summary>Immutable published bitmap; cache accounting records its actual allocation on insertion.</summary>
internal sealed class PdfPageTile(PdfTileKey key, WriteableBitmap image)
{
    public PdfTileKey Key { get; } = key;
    public WriteableBitmap Image { get; } = image;
    public long Bytes { get; } = (long)image.PixelSize.Width * image.PixelSize.Height * 4;
}
