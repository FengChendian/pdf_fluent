using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using pdf_fluent.Models;
using pdf_fluent.Services;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

/// <summary>
/// Page bitmaps have to be rendered at physical pixel resolution: layout units
/// are device independent, so a 200% display needs twice the bitmap resolution
/// a 100% display needs, and the value has to follow the monitor the window is
/// currently on.
/// </summary>
public sealed class PdfDpiTests
{
    // Two samples 20 ms apart, independent of test runner and dispatcher timing.
    private static void Scroll(DocumentTabViewModel document, double distance, double height = 1000)
    {
        document.TrackScroll(distance, height, 0);
        document.TrackScroll(distance, height, Stopwatch.Frequency / 50);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RapidZoomNeverUsesScrollPreviewsEvenImmediatelyAfterScrolling(bool startWithScroll)
    {
        using var reader = await ZoomTestHarness.CreateAsync(30);
        reader.Scroller.Offset = new Vector(0, 8000);
        reader.UpdateLayout();
        await reader.Service.RenderStarted.WaitAsync(TimeSpan.FromSeconds(3));
        if (startWithScroll) Scroll(reader.Document, 700);
        int before = reader.Service.RenderCallCount;
        Point pointer = reader.ToWindow(new Point(370, 420));
        foreach (int direction in new[] { 1, 1, 1, -1, -1, 1 })
            reader.Window.MouseWheel(pointer, new Vector(0, direction), RawInputModifiers.Control);
        reader.Zoom.FinishAnimation();
        reader.UpdateLayout();
        reader.Service.AllowRenders();
        await WaitUntilAsync(() => reader.Document.PendingRenderCount == 0);
        Assert.True(reader.Document.Zoom > 1);
        var renders = reader.Service.RenderScales.Skip(before).ToArray();
        Assert.NotEmpty(renders);
        Assert.All(renders, scale => Assert.Equal((float)reader.Document.Zoom, scale));
    }

    [AvaloniaFact]
    public async Task ChangingDpiDuringAPreviewRestoresNativePixelsAndDeferredPageContent()
    {
        using var service = new FakePdfDocumentService(1, useRequestedPixelSize: true);
        using var document = new DocumentTabViewModel("dpi.pdf", service);
        await document.LoadAsync();
        var page = document.Pages[0];
        try
        {
            Scroll(document, 700);
            document.EnsurePageRendered(page);
            await service.RenderStarted.WaitAsync(TimeSpan.FromSeconds(3));
            document.RenderScaling = 1.5;
            service.AllowRenders();
            await WaitUntilAsync(() => page.RenderedScale == 1.5 && page.Links is not null && page.Text is not null);
            Assert.Equal([0.375f, 1.5f], service.RenderScales);
            Assert.Equal(new PixelSize(900, 1200), page.Image!.PixelSize);
            Assert.Equal(LiveBitmapBytes(document), document.CachedBitmapBytes);
        }
        finally { service.AllowRenders(); }
    }

    [AvaloniaFact]
    public async Task ViewportResizeEndsPreviewBeforeTheNextSingleScroll()
    {
        using var reader = await ZoomTestHarness.CreateAsync(20);
        reader.Service.AllowRenders();
        await WaitUntilAsync(() => reader.Document.PendingRenderCount == 0);
        int before = reader.Service.RenderCallCount;
        long now = Stopwatch.GetTimestamp();
        reader.Document.TrackScroll(700, 1000, now - Stopwatch.Frequency / 50);
        reader.Document.TrackScroll(700, 1000, now);
        reader.Window.Height += 120;
        reader.UpdateLayout();
        reader.Scroller.Offset = new Vector(0, reader.Panel.Padding.Top + reader.Panel.ItemTopAt(12, 1));
        reader.UpdateLayout();
        await WaitUntilAsync(() => reader.Document.Pages[12].Image is not null && reader.Document.PendingRenderCount == 0);
        Assert.All(reader.Service.RenderScales.Skip(before), scale => Assert.Equal(1f, scale));
    }

    [AvaloniaTheory]
    [InlineData("pages")]
    [InlineData("search")]
    [InlineData("links")]
    [InlineData("linkZoom")]
    public async Task RepeatedNavigationUsesTheDestinationResolution(string operation)
    {
        using var reader = await ZoomTestHarness.CreateAsync(40);
        reader.Service.AllowRenders();
        var document = reader.Document;
        await WaitUntilAsync(() => document.PendingRenderCount == 0);
        foreach (int index in new[] { 8, 16, 24 })
            await document.GetTextPageAsync(index);
        int before = reader.Service.RenderCallCount;
        double zoom = operation == "linkZoom" ? 1.5 : 1;
        foreach (int index in new[] { 8, 16, 24 })
        {
            if (operation == "pages")
            {
                var input = Named<TextBox>(reader.View, "PageJumpTextBox");
                Click(reader.Window, input);
                input.Text = (index + 1).ToString();
                reader.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            }
            else if (operation == "search")
                document.GoToSearchResult(new PdfSearchResult(index, 0, 3, "PDF"));
            else
                reader.View.NavigateToLinkDestination(new PdfDestination(index, new PdfRect(0, 800, 600, 0), Zoom: zoom));
            reader.UpdateLayout();
        }
        await WaitUntilAsync(() => document.Pages[24].Image is not null && document.PendingRenderCount == 0);
        Assert.Equal(zoom, document.Pages[24].RenderedScale, 5);
        Assert.All(reader.Service.RenderScales.Skip(before), scale => Assert.Equal(zoom, scale, 5));
    }

    [AvaloniaTheory]
    [InlineData(2, 1, 100, 1000, 1200, 1600)] // slow: native
    [InlineData(2, 1, 160, 1000, 519, 692)]   // medium: 520 x 693 would exceed 360,000
    [InlineData(2, 1, 320, 1000, 387, 516)]   // fast: 200,000
    [InlineData(2, 1, -600, 1000, 306, 408)]  // very fast, reverse: 125,000
    [InlineData(1, 1, 200, 1000, 375, 500)]   // smaller than cap: preserve ratio
    [InlineData(1, 1, 400, 1000, 300, 400)]
    [InlineData(1, 1, 700, 1000, 225, 300)]
    [InlineData(1.5, 1, 200, 500, 387, 516)]  // same distance in a shorter window
    [InlineData(1.5, 2, 400, 1000, 387, 516)] // increasing zoom doesn't increase preview cost
    [InlineData(1.25, 1.5, 400, 1000, 387, 516)]
    [InlineData(2, 1.5, 200, 1000, 519, 692)]
    public async Task ScrollResolutionFollowsNativePixelsAndViewportSpeed(
        double dpi, double zoom, double distance, double height, int expectedWidth, int expectedHeight)
    {
        using var service = new FakePdfDocumentService(1, useRequestedPixelSize: true);
        using var document = new DocumentTabViewModel("scroll.pdf", service) { RenderScaling = dpi, Zoom = zoom };
        await document.LoadAsync();
        service.AllowRenders();
        PdfPageViewModel page = document.Pages[0];
        Scroll(document, distance, height);
        document.EnsurePageRendered(page);
        await WaitUntilAsync(() => page.RenderedScale == dpi * zoom && document.PendingRenderCount == 0);
        var native = PdfPageGeometry.GetPixelSize(600, 800, dpi * zoom);
        var first = new PixelSize(expectedWidth, expectedHeight);
        Assert.Equal(first, service.RenderPixelSizes[0]);
        Assert.Equal(native, service.RenderPixelSizes[^1]);
        Assert.Equal(first == native ? 1 : 2, service.RenderCallCount);
        Assert.Equal(LiveBitmapBytes(document), document.CachedBitmapBytes);
        Assert.Empty(service.TileCalls);
    }

    [AvaloniaFact]
    public async Task PdfiumUsesTheFastScrollPixelBudgetAt150PercentDpiAnd200PercentZoom()
    {
        using var service = new PDFiumService();
        using var document = new DocumentTabViewModel(SamplePdfPath(), service) { RenderScaling = 1.5, Zoom = 2 };
        await document.LoadAsync();
        PdfPageViewModel page = document.Pages[30];
        List<PixelSize> sizes = [];
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(page.Image) && page.Image is { } image)
                sizes.Add(image.PixelSize);
        };

        Scroll(document, 400);
        document.EnsurePageRendered(page);
        await WaitUntilAsync(() => page.RenderedScale == 3 && document.PendingRenderCount == 0,
            TimeSpan.FromSeconds(10));

        Assert.Equal(2, sizes.Count);
        Assert.InRange(sizes[0].Width * sizes[0].Height, 198_000, 200_000);
        Assert.Equal(PdfPageGeometry.GetPixelSize(page.PointWidth, page.PointHeight, 3), sizes[1]);
        Assert.Equal(LiveBitmapBytes(document), document.CachedBitmapBytes);
    }

    [AvaloniaFact]
    public async Task ScrollSpeedChangeRetargetsQueuedPagesWithoutRerenderingTheCurrentPage()
    {
        using var service = new FakePdfDocumentService(3, useRequestedPixelSize: true);
        using var document = new DocumentTabViewModel("scroll.pdf", service) { RenderScaling = 2 };
        await document.LoadAsync();
        try
        {
            document.TrackScroll(500, 1000, 0); // a single jump
            document.EnsurePageRendered(document.Pages[0]);
            await service.RenderStarted.WaitAsync(TimeSpan.FromSeconds(3));
            document.TrackScroll(200, 1000, Stopwatch.Frequency / 50);
            document.EnsurePageRendered(document.Pages[1], isVisible: false);
            document.TrackScroll(700, 1000, Stopwatch.Frequency / 25);
            service.AllowRenders();
            await WaitUntilAsync(() => document.Pages[1].RenderedScale == 2 && document.PendingRenderCount == 0);
            Assert.Equal([0, 1, 1], service.RenderedPages);
            Assert.Equal([2f, 0.48f, 2f], service.RenderScales);
            Assert.Equal(new PixelSize(288, 432), service.RenderPixelSizes[1]);
        }
        finally { service.AllowRenders(); }
    }

    [AvaloniaFact]
    public async Task ScrollingCapsTheOverviewAndDefersNewTilesUntilSlowScrolling()
    {
        using var service = new FakePdfDocumentService(1, useRequestedPixelSize: true);
        using var document = new DocumentTabViewModel("tiles.pdf", service) { RenderScaling = 2, Zoom = 5 };
        await document.LoadAsync();
        service.AllowRenders();
        Scroll(document, 700);
        var page = document.Pages[0];
        document.EnsurePageRendered(page);
        document.SyncTileViewports(new Dictionary<PdfPageViewModel, Rect> { [page] = new(0, 0, 80, 60) });
        await WaitUntilAsync(() => page.Image is not null);
        Assert.True(page.IsTiled);
        Assert.Equal(new PixelSize(306, 408), page.Image!.PixelSize);
        Assert.True(document.PendingTileCount > 0);
        Assert.Empty(service.TileCalls);
        Assert.Equal(LiveBitmapBytes(document), document.CachedBitmapBytes);

        // Slow movement resumes work immediately, without waiting for the idle timer.
        document.TrackScroll(20, 1000, Stopwatch.Frequency / 25);
        Assert.True(page.IsLoading);
        Assert.False(page.IsPlaceholderVisible);
        await WaitUntilAsync(() => document.PendingRenderCount == 0 && page.Text is not null);
        Assert.Equal(new PixelSize(600, 800), page.Image.PixelSize);
        Assert.NotEmpty(page.Tiles);
        Assert.All(service.TileCalls, call => Assert.Equal(new PixelSize(6000, 8000), call.Grid));
        Assert.Equal(LiveBitmapBytes(document), document.CachedBitmapBytes);
    }

    [AvaloniaFact]
    public async Task FastScrollingAt4KPreviewsNewPagesThenRestoresExactPixelsWithoutBlanking()
    {
        using var service = new FakePdfDocumentService(20, useRequestedPixelSize: true);
        service.AllowRenders();
        using var document = new DocumentTabViewModel("scroll.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1920, Height = 1080, Content = view };
        try
        {
            SimulateMonitorScaling(window, 2);
            window.Show();
            window.UpdateLayout();
            await WaitUntilAsync(() => document.Pages[0].RenderedScale == 2 && document.PendingRenderCount == 0);
            var original = document.Pages[0].Image;
            PdfPageViewModel target = document.Pages[5];
            Assert.Null(target.Image);
            List<PixelSize> sizes = [];
            bool blanked = false;
            target.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(target.Image) && target.Image is { } image)
                    sizes.Add(image.PixelSize);
                if (sizes.Count > 0 && target.IsPlaceholderVisible) blanked = true;
            };

            for (int y = 800; y <= 4800; y += 800)
            {
                view.DocumentScroller.Offset = new Vector(0, y);
                window.UpdateLayout();
            }

            await WaitUntilAsync(() => target.RenderedScale == 2 && target.Text is not null &&
                target.Links is not null && document.PendingRenderCount == 0);
            Assert.Equal([new PixelSize(274, 456), new PixelSize(1200, 2000)], sizes);
            Assert.False(blanked);
            Assert.Same(original, document.Pages[0].Image);
            Assert.Empty(service.TileCalls);
            Assert.Equal(LiveBitmapBytes(document), document.CachedBitmapBytes);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task FastScrollReusesCachedPagesAndAllowsExplicitTextRequests()
    {
        using var service = new FakePdfDocumentService(2, useRequestedPixelSize: true);
        service.AllowRenders();
        using var document = new DocumentTabViewModel("scroll.pdf", service);
        await document.LoadAsync();
        var page = document.Pages[0];
        document.EnsurePageRendered(page, isVisible: false);
        await WaitUntilAsync(() => page.Image is not null);
        var cached = page.Image;
        document.ReleasePage(page);
        document.RenderScaling = 2;

        Scroll(document, -400);
        document.EnsurePageRendered(page);
        Assert.Same(cached, page.Image);
        Assert.Equal(0, document.PendingRenderCount);
        Assert.Empty(service.RequestedLinkPages);
        Assert.NotNull(await document.GetTextPageAsync(0));
        await WaitUntilAsync(() => page.RenderedScale == 2 && page.Links is not null);
        Assert.Equal([1f, 2f], service.RenderScales);
        Assert.Equal([0], service.TextPages);
    }

    [AvaloniaFact]
    public async Task PreviewStillRenderingWhenScrollSettlesIsUpgradedAfterItCompletes()
    {
        using var service = new FakePdfDocumentService(2, useRequestedPixelSize: true);
        using var document = new DocumentTabViewModel("scroll.pdf", service) { RenderScaling = 2 };
        await document.LoadAsync();
        PdfPageViewModel page = document.Pages[0];
        try
        {
            Scroll(document, 400);
            document.EnsurePageRendered(page);
            Assert.Empty(service.RequestedLinkPages);
            await service.RenderStarted.WaitAsync(TimeSpan.FromSeconds(3));
            float preview = (float)Math.Sqrt(200_000d / (600 * 800));
            Assert.Equal(preview, Assert.Single(service.RenderScales));
            // Automatic text resumes when the scroll settles, even if the
            // first bitmap is still blocked inside the render service.
            await WaitUntilAsync(() => page.Text is not null);
            Assert.Null(page.Image);
            service.AllowRenders();
            await WaitUntilAsync(() => page.RenderedScale == 2 && document.PendingRenderCount == 0);
            Assert.Equal([preview, 2f], service.RenderScales);
            Assert.Equal(LiveBitmapBytes(document), document.CachedBitmapBytes);
        }
        finally { service.AllowRenders(); }
    }

    [AvaloniaFact]
    public async Task MovingToAHighDpiMonitorRendersBitmapsAtPhysicalPixelResolution()
    {
        string assetPath = SamplePdfPath();
        using var service = new PDFiumService();
        using var document = new DocumentTabViewModel(assetPath, service);
        await document.LoadAsync();
        Assert.Null(document.ErrorMessage);

        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();

            PdfPageViewModel page = document.Pages[0];
            await WaitUntilAsync(() => page.Image is not null, TimeSpan.FromSeconds(30));

            // On a 100% screen one bitmap pixel covers exactly one layout unit.
            int dipWidth = (int)Math.Round(page.PageWidth);
            Assert.InRange(page.Image!.PixelSize.Width, dipWidth - 2, dipWidth + 2);
            Assert.Equal(1.0, page.RenderedScale, 3);

            // Drag the window to a 200% (4K) monitor: the same page has to be
            // re-rendered with twice the bitmap resolution to stay crisp.
            SimulateMonitorScaling(window, 2.0);
            await WaitUntilAsync(
                () => page.Image is not null && Math.Abs(page.RenderedScale - 2.0) < 0.01,
                TimeSpan.FromSeconds(30));

            Assert.Equal(2.0, page.RenderedScale, 3);
            Assert.InRange(page.Image!.PixelSize.Width, (dipWidth * 2) - 2, (dipWidth * 2) + 2);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DoublingTheRenderScalingReusesTheSharperBitmapWhenReturning()
    {
        using var service = new FakePdfDocumentService(pageCount: 3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        service.AllowRenders();

        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();

            PdfPageViewModel page = document.Pages[0];
            await WaitUntilAsync(() => page.Image is not null, TimeSpan.FromSeconds(5));
            Assert.Equal(1.0, page.RenderedScale, 3);

            document.RenderScaling = 2.0;
            await WaitUntilAsync(
                () => Math.Abs(page.RenderedScale - 2.0) < 0.01,
                TimeSpan.FromSeconds(5));
            Assert.Equal(2.0, page.RenderedScale, 3);
            var sharper = page.Image;
            int renders = service.RenderCallCount;

            document.RenderScaling = 1.0;
            window.UpdateLayout();

            Assert.Same(sharper, page.Image);
            Assert.Equal(2.0, page.RenderedScale, 3);
            Assert.Equal(renders, service.RenderCallCount);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task RenderScaleIsCappedForExtremeZoomAndScreenScaling()
    {
        using var service = new FakePdfDocumentService(pageCount: 2);
        using var document = new DocumentTabViewModel("unused.pdf", service)
        {
            Zoom = DocumentTabViewModel.MaxZoom,
        };
        await document.LoadAsync();
        service.AllowRenders();

        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();

            // 5.0 zoom × 3.0 screen scaling = 15 exceeds the 10 px/pt cap.
            document.RenderScaling = 3.0;
            PdfPageViewModel page = document.Pages[0];
            await WaitUntilAsync(
                () => page.IsTiled && page.TilePagePixels == new PixelSize(6000, 8000) && document.PendingTileCount == 0,
                TimeSpan.FromSeconds(5));

            Assert.Equal(1.0, page.RenderedScale, 3); // Overview remains small.
            Assert.Contains(service.TileCalls, call => call.Grid == new PixelSize(6000, 8000));
            Assert.All(service.RenderScales, scale =>
                Assert.True(scale <= DocumentTabViewModel.MaxRenderScale + 0.001f));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MonitorScalingChangeReRendersVisiblePagesAfterDebounce()
    {
        using var service = new FakePdfDocumentService(pageCount: 3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        service.AllowRenders();

        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();

            Assert.Equal(window.RenderScaling, document.RenderScaling, 3);

            // Simulate dragging the window from a 100% monitor to a 200% one.
            SimulateMonitorScaling(window, 2.0);

            await WaitUntilAsync(
                () => Math.Abs(document.RenderScaling - 2.0) < 0.01,
                TimeSpan.FromSeconds(5));

            PdfPageViewModel page = document.Pages[0];
            await WaitUntilAsync(
                () => Math.Abs(page.RenderedScale - 2.0) < 0.01,
                TimeSpan.FromSeconds(5));
            Assert.Equal(2.0, page.RenderedScale, 3);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ChangingScalingDoesNotClearTheVisibleBitmap()
    {
        using var service = new FakePdfDocumentService(pageCount: 2);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        service.AllowRenders();

        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();

            PdfPageViewModel page = document.Pages[0];
            await WaitUntilAsync(() => page.Image is not null, TimeSpan.FromSeconds(5));
            var bitmap = page.Image;

            document.RenderScaling = 2.0;

            // The old bitmap is stretched until the sharper one arrives.
            Assert.Same(bitmap, page.Image);
            Assert.False(page.IsPlaceholderVisible);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Mimics the platform notifying the window that it moved to a monitor with
    /// a different DPI.  The headless window implementation is internal to
    /// Avalonia.Headless, so reflection is the only way to drive it.
    /// </summary>
    private static void SimulateMonitorScaling(Window window, double scaling)
    {
        object impl = window.PlatformImpl!;
        Type type = impl.GetType();
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;

        type.GetProperty("RenderScaling", flags)!.SetValue(impl, scaling);
        var changed = (Action<double>?)type.GetProperty("ScalingChanged", flags)!.GetValue(impl);
        changed?.Invoke(scaling);
    }

}
