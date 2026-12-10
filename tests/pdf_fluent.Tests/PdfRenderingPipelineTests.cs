using System.Runtime.InteropServices;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using pdf_fluent.Services;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

public sealed class PdfRenderingPipelineTests
{
    [AvaloniaFact]
    public void RegionRenderingReusesOneNativePageAndReleasesItBeforeClosingTheDocument()
    {
        string filePath = SamplePdfPath();
        using var service = new PDFiumService();
        var sizes = service.GetPageSizes(filePath);
        var grid0 = pdf_fluent.Models.PdfPageGeometry.GetPixelSize(sizes[0].Width, sizes[0].Height, 10);
        var grid1 = pdf_fluent.Models.PdfPageGeometry.GetPixelSize(sizes[1].Width, sizes[1].Height, 10);
        using var first = service.RenderPageRegionToWriteableBitmap(filePath, 0, grid0, new Avalonia.PixelRect(0, 0, 256, 256));
        using var second = service.RenderPageRegionToWriteableBitmap(filePath, 0, grid0, new Avalonia.PixelRect(1024, 0, 256, 256));
        Assert.Equal(1, service.NativeTilePageLoadCount);
        Assert.Equal(1, service.CachedNativeTilePageCount);
        using var otherPage = service.RenderPageRegionToWriteableBitmap(filePath, 1, grid1, new Avalonia.PixelRect(0, 0, 256, 256));
        Assert.Equal(2, service.NativeTilePageLoadCount);
        Assert.Equal(1, service.CachedNativeTilePageCount);
        service.ReleaseDocument(filePath);
        Assert.Equal(0, service.CachedNativeTilePageCount);
        using var reopened = service.RenderPageRegionToWriteableBitmap(filePath, 0, grid0, new Avalonia.PixelRect(0, 0, 256, 256));
        Assert.Equal(3, service.NativeTilePageLoadCount);
        Assert.Equal(2, service.DocumentOpenCount);
    }

    [AvaloniaFact]
    public async Task BackgroundRenderingReusesTheDocumentAndWritesPixelsDirectly()
    {
        string filePath = SamplePdfPath();
        using var service = new PDFiumService();
        service.GetPageSizes(filePath);

        WriteableBitmap first = await Task.Run(() =>
            service.RenderPageToWriteableBitmap(filePath, 0, 0.5f));
        using (first)
        {
            WriteableBitmap second = await Task.Run(() =>
                service.RenderPageToWriteableBitmap(filePath, 1, 0.5f));
            using (second)
            {
                Assert.Equal(1, service.DocumentOpenCount);
                Assert.True(first.PixelSize.Width > 0);
                Assert.True(first.PixelSize.Height > 0);

                byte[] pixels;
                using (var target = first.Lock())
                {
                    pixels = new byte[target.RowBytes * first.PixelSize.Height];
                    Marshal.Copy(target.Address, pixels, 0, pixels.Length);
                }

                Assert.Contains(pixels, value => value < 250);
            }
        }

        service.ReleaseDocument(filePath);
        WriteableBitmap reopened = await Task.Run(() =>
            service.RenderPageToWriteableBitmap(filePath, 0, 0.25f));
        using (reopened)
        {
            Assert.Equal(2, service.DocumentOpenCount);
        }
    }

}
