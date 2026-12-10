using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Skia;
using pdf_fluent.Controls;
using pdf_fluent.Models;
using pdf_fluent.Services;
using pdf_fluent.ViewModels;
using SkiaSharp;
using Xunit;

namespace pdf_fluent.Tests;

public sealed class PdfTileSeamTests
{
    [AvaloniaFact]
    public void NativeRegionRenderingAddressesAHugeVirtualPageWithOnlyATileSizedOutput()
    {
        using var scope = (IDisposable)typeof(AvaloniaLocator).GetMethod("EnterScope")!.Invoke(null, null)!;
        SkiaPlatform.Initialize();
        using var fixture = new TilePdf(alpha: false, rotation: 0, giant: true);
        using var service = new PDFiumService();
        var size = service.GetPageSizes(fixture.Path)[0];
        var grid = PdfPageGeometry.GetPixelSize(size.Width, size.Height, 10);
        Assert.Equal(new PixelSize(50000, 60000), grid);
        using var tile = service.RenderPageRegionToWriteableBitmap(fixture.Path, 0, grid,
            new PixelRect(24000, 29000, 1028, 1028));
        Assert.Equal(new PixelSize(1028, 1028), tile.PixelSize);
        byte[] pixels = ReadPixels(tile);
        Assert.InRange(pixels[0], 228, 231); // Blue background at a distant page point.
        Assert.InRange(pixels[1], 101, 103);
        Assert.InRange(pixels[2], 50, 52);
        Assert.Equal(255, pixels[3]);
    }

    [AvaloniaFact]
    public async Task ZoomAnimationDrawsTheOverviewInsteadOfTheHighResolutionTiles()
    {
        using var scope = (IDisposable)typeof(AvaloniaLocator).GetMethod("EnterScope")!.Invoke(null, null)!;
        SkiaPlatform.Initialize();
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("animation.pdf", service) { Zoom = 5 };
        var page = new PdfPageViewModel(0, 20, 20, 5);
        var grid = new PixelSize(100, 100);
        var tile = new PdfPageTile(new PdfTileKey(0, grid, 0, 0), SolidBitmap(grid, blue: true));
        page.SetImage(SolidBitmap(new PixelSize(2, 2), blue: false), 0.1);
        page.SetTiles(true, grid, [tile]);
        try
        {
            byte[] still = await Draw(page, grid, document);
            Assert.Equal(255, still[(50 * 100 + 50) * 4]); // Blue tile.
            document.SetVisualZoom(4.5);
            byte[] animation = await Draw(page, grid, document);
            Assert.Equal(0, animation[(50 * 100 + 50) * 4]);
            Assert.Equal(255, animation[(50 * 100 + 50) * 4 + 2]); // Red overview only.
            document.SetVisualZoom(null);
            byte[] settled = await Draw(page, grid, document);
            Assert.Equal(255, settled[(50 * 100 + 50) * 4]);
        }
        finally { page.SetTiles(false, default, []); tile.Image.Dispose(); page.ClearImage(); }
    }

    private static WriteableBitmap SolidBitmap(PixelSize size, bool blue)
    {
        var bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var frame = bitmap.Lock();
        var pixels = new byte[frame.RowBytes * size.Height];
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x < size.Width; x++)
        {
            int offset = y * frame.RowBytes + x * 4;
            pixels[offset + (blue ? 0 : 2)] = 255;
            pixels[offset + 3] = 255;
        }
        Marshal.Copy(pixels, 0, frame.Address, pixels.Length);
        return bitmap;
    }

    [AvaloniaTheory]
    [InlineData(false, 0, 1.0)]
    [InlineData(true, 0, 1.0)]
    [InlineData(true, 1, 1.17)]
    public async Task NativeTilesAndTheirSkiaCompositionMatchWholePagePixelsAcrossSeams(bool alpha, int rotation, double displayRatio)
    {
        using var scope = (IDisposable)typeof(AvaloniaLocator).GetMethod("EnterScope")!.Invoke(null, null)!;
        SkiaPlatform.Initialize();
        using var fixture = new TilePdf(alpha, rotation);
        using var service = new PDFiumService();
        var size = service.GetPageSizes(fixture.Path)[0];
        PixelSize grid = PdfPageGeometry.GetPixelSize(size.Width, size.Height, 5);
        var referencePage = new PdfPageViewModel(0, size.Width, size.Height, 5 * displayRatio);
        var tiledPage = new PdfPageViewModel(0, size.Width, size.Height, 5 * displayRatio);
        var tiles = new List<PdfPageTile>();
        try
        {
            WriteableBitmap whole = service.RenderPageToWriteableBitmap(fixture.Path, 0, 5, targetPixelSize: grid);
            referencePage.SetImage(whole, 5);
            byte[] pixels = ReadPixels(whole);
            for (int row = 0; row * PdfTileKey.Edge < grid.Height; row++)
            for (int col = 0; col * PdfTileKey.Edge < grid.Width; col++)
            {
                var key = new PdfTileKey(0, grid, col, row);
                WriteableBitmap bitmap = service.RenderPageRegionToWriteableBitmap(fixture.Path, 0, grid, key.RenderBounds);
                tiles.Add(new PdfPageTile(key, bitmap));
                byte[] actual = ReadPixels(bitmap);
                PixelRect core = key.Bounds, region = key.RenderBounds;
                int nativeDelta = 0, worstX = 0, worstY = 0;
                for (int y = 0; y < core.Height; y++)
                {
                    int source = ((core.Y - region.Y + y) * bitmap.PixelSize.Width + core.X - region.X) * 4;
                    int expected = ((core.Y + y) * grid.Width + core.X) * 4;
                    for (int x = 0; x < core.Width * 4; x++)
                    {
                        int delta = Math.Abs(actual[source + x] - pixels[expected + x]);
                        if (delta > nativeDelta) { nativeDelta = delta; worstX = x / 4; worstY = y; }
                    }
                }
                // PDFium's clipped image resampling can round channels slightly
                // differently from a full target. Allow at most two levels;
                // the same bound below checks actual composited seam pixels.
                Assert.True(nativeDelta <= 2,
                    $"Native delta {nativeDelta} at tile {col},{row}, pixel {worstX},{worstY} (alpha={alpha}, rotation={rotation}).");
            }
            tiledPage.SetTiles(true, grid, tiles);
            PixelSize screen = PdfPageGeometry.GetPixelSize(tiledPage.PageWidth, tiledPage.PageHeight, 1);
            byte[] expectedImage = await Draw(referencePage, screen);
            byte[] tiledImage = await Draw(tiledPage, screen);
            int maxDelta = 0;
            void Compare(int x, int y)
            {
                int offset = (y * screen.Width + x) * 4;
                for (int channel = 0; channel < 4; channel++)
                    maxDelta = Math.Max(maxDelta, Math.Abs(expectedImage[offset + channel] - tiledImage[offset + channel]));
            }
            for (int edge = PdfTileKey.Edge; edge < grid.Width; edge += PdfTileKey.Edge)
            {
                int x = (int)Math.Round((double)edge * screen.Width / grid.Width);
                for (int dx = -3; dx <= 3; dx++)
                for (int y = 3; y < screen.Height - 3; y++) Compare(x + dx, y);
            }
            for (int edge = PdfTileKey.Edge; edge < grid.Height; edge += PdfTileKey.Edge)
            {
                int y = (int)Math.Round((double)edge * screen.Height / grid.Height);
                for (int dy = -3; dy <= 3; dy++)
                for (int x = 3; x < screen.Width - 3; x++) Compare(x, y + dy);
            }
            Assert.True(maxDelta <= 2,
                $"Seam or alpha double blend: maximum channel delta {maxDelta} (alpha={alpha}, rotation={rotation}, display={displayRatio}).");
        }
        finally
        {
            tiledPage.SetTiles(false, default, []);
            foreach (PdfPageTile tile in tiles) tile.Image.Dispose();
            referencePage.ClearImage();
        }
    }

    private static byte[] ReadPixels(WriteableBitmap bitmap)
    {
        using var frame = bitmap.Lock();
        int stride = bitmap.PixelSize.Width * 4;
        var bytes = new byte[stride * bitmap.PixelSize.Height];
        for (int y = 0; y < bitmap.PixelSize.Height; y++)
            Marshal.Copy(frame.Address + y * frame.RowBytes, bytes, y * stride, stride);
        return bytes;
    }

    private static async Task<byte[]> Draw(PdfPageViewModel page, PixelSize size, DocumentTabViewModel? document = null)
    {
        var control = new PdfPageImage
        {
            Page = page, Document = document, Width = page.PageWidth, Height = page.PageHeight, UseLayoutRounding = false,
        };
        control.Measure(new Size(page.PageWidth, page.PageHeight));
        control.Arrange(new Rect(0, 0, page.PageWidth, page.PageHeight));
        using var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Magenta);
        await Avalonia.Skia.Helpers.DrawingContextHelper.RenderAsync(surface.Canvas, control);
        using var snapshot = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(snapshot);
        return bitmap.Bytes;
    }

    private sealed class TilePdf : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pdf-tiles-{Guid.NewGuid():N}.pdf");

        public TilePdf(bool alpha, int rotation, bool giant = false)
        {
            var hex = new StringBuilder();
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                hex.Append($"{x * 17:X2}{y * 17:X2}{((x + y) % 2) * 255:X2}");
            hex.Append('>');
            string content = (giant ? "0.2 0.4 0.9 rg 0 0 5000 6000 re f " : "") +
                "q 180 0 0 180 10 10 cm /Im1 Do Q " +
                "q /GS1 gs 0.2 0.4 0.9 rg 150 90 260 250 re f Q " +
                (alpha ? "q /GS2 gs 1 0 0 rg 180 70 160 240 re f Q " : "") +
                "0 0 0 RG 0.3 w 0 0 m 430 360 l S " +
                "BT /F1 8 Tf 150 155 Td (Tile boundaries: thin lines, text, raster, and alpha.) Tj ET";
            string[] objects =
            [
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {(giant ? "5000 6000" : "430.3 360.7")}] /Rotate {rotation * 90} " +
                    (alpha ? "/Group << /S /Transparency /CS /DeviceRGB /I true >> " : "") +
                    "/Resources << /Font << /F1 5 0 R >> /ExtGState << /GS1 6 0 R /GS2 7 0 R >> /XObject << /Im1 8 0 R >> >> /Contents 4 0 R >>",
                $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
                "<< /Type /ExtGState /ca 0.5 /CA 0.5 >>",
                "<< /Type /ExtGState /ca 0.5 /CA 0.5 /BM /Screen >>",
                $"<< /Type /XObject /Subtype /Image /Width 16 /Height 16 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode /Length {hex.Length} >>\nstream\n{hex}\nendstream",
            ];
            using var pdf = new MemoryStream();
            void Write(string value) => pdf.Write(Encoding.ASCII.GetBytes(value));
            Write("%PDF-1.4\n");
            var offsets = new List<long>();
            for (int i = 0; i < objects.Length; i++)
            {
                offsets.Add(pdf.Length);
                Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
            }
            long xref = pdf.Length;
            Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
            foreach (long offset in offsets) Write($"{offset:0000000000} 00000 n \n");
            Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            File.WriteAllBytes(Path, pdf.ToArray());
        }

        public void Dispose() => File.Delete(Path);
    }
}
