using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using pdf_fluent.Models;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

public sealed class PdfTilingTests
{
    [AvaloniaFact]
    public async Task EnteringTiledModeReplacesASharperWholePageWithABoundedOverviewAndUpdatesRecordedBytes()
    {
        using var service = new FakePdfDocumentService(1, useRequestedPixelSize: true);
        service.AllowRenders();
        using var document = new DocumentTabViewModel("overview.pdf", service) { Zoom = 1.4 };
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            await WaitUntilAsync(() => document.Pages[0].Image is not null && document.PendingRenderCount == 0);
            WriteableBitmap whole = document.Pages[0].Image!;
            Assert.Equal(new PixelSize(840, 1120), whole.PixelSize);
            Assert.True(document.CachedBitmapBytes < 4L * 1024 * 1024); // Long edge matters even below 4 MiB.
            view.EnsureZoomController();
            view.ZoomController!.ZoomTo(5, null, animate: false);
            window.UpdateLayout();
            await WaitUntilAsync(() => document.Pages[0].RenderedScale == 1 && document.PendingRenderCount == 0,
                TimeSpan.FromSeconds(10));
            Assert.True(document.Pages[0].IsTiled);
            Assert.Equal(new PixelSize(600, 800), document.Pages[0].Image!.PixelSize);
            Assert.Throws<ObjectDisposedException>(() => whole.Lock());
            AssertAccounting(document);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task HugePagesKeepFullResolutionOnlyInViewportSizedTilesAndPanInBothAxes()
    {
        using var service = new FakePdfDocumentService(1, useRequestedPixelSize: true)
        {
            PageSizes = [(5000, 6000)],
        };
        service.AllowRenders();
        using var document = new DocumentTabViewModel("huge.pdf", service) { Zoom = 5 };
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show();
            SetDpi(window, 2);
            window.UpdateLayout();
            await WaitUntilAsync(() => document.RenderScaling == 2 && document.PendingRenderCount == 0 && service.TileCalls.Length > 0,
                TimeSpan.FromSeconds(10));
            PdfPageViewModel page = document.Pages[0];
            Assert.True(page.IsTiled);
            Assert.Equal(new PixelSize(50000, 60000), page.TilePagePixels); // No whole-page 8192 downsampling.
            Assert.True(page.Tiles.Count < document.CachedTiles.Count); // Halo isn't published/uploaded for drawing.
            Assert.All(service.RenderPixelSizes, size =>
            {
                Assert.InRange(size.Width, 1, 1024);
                Assert.InRange(size.Height, 1, 1024);
            });
            AssertTileAllocations(service);
            AssertAccounting(document);
            int calls = service.TileCalls.Length;

            view.DocumentScroller.Offset = new Vector(2400, 1900);
            window.UpdateLayout();
            await WaitUntilAsync(() => service.TileCalls.Length > calls && document.PendingRenderCount == 0,
                TimeSpan.FromSeconds(10));
            Assert.Contains(page.Tiles, tile => tile.Key.Column >= 4 && tile.Key.Row >= 3);
            AssertTileAllocations(service);
            AssertAccounting(document);
            Assert.True(document.TotalCachedBitmapBytes < 256L * 1024 * 1024);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task StartingAndRetargetingZoomCancelsBlockedNativeWorkWithoutWaitingAndRejectsItsLateBitmap()
    {
        using var gate = new ManualResetEventSlim(false);
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = new TaskCompletionSource<WriteableBitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        using var service = new FakePdfDocumentService(1, useRequestedPixelSize: true);
        service.TileRenderer = (_, _, region, cancellation) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.TrySetResult(cancellation);
                gate.Wait(); // Deliberately emulate native work that returns after cancellation.
                WriteableBitmap bitmap = NewBitmap(region.Size);
                returned.TrySetResult(bitmap);
                return bitmap;
            }
            return NewBitmap(region.Size);
        };
        service.AllowRenders();
        using var document = new DocumentTabViewModel("zoom.pdf", service) { Zoom = 5 };
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();
            CancellationToken nativeToken = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            WriteableBitmap overview = document.Pages[0].Image!;
            Assert.NotNull(overview);
            view.EnsureZoomController();
            view.ZoomController!.ZoomTo(4.5, null);
            Assert.True(nativeToken.IsCancellationRequested);
            Assert.False(gate.IsSet); // The gesture completed while native work is still blocked.
            Assert.True(document.IsRenderingSuspended);
            Assert.Equal(0, document.PendingRenderCount);
            Assert.Same(overview, document.Pages[0].Image);

            view.ZoomController.ZoomTo(3.5, null);
            view.ZoomController.FinishAnimation();
            window.UpdateLayout();
            gate.Set();
            WriteableBitmap stale = await returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => document.PendingRenderCount == 0 && document.Pages[0].RenderedScale == 3.5,
                TimeSpan.FromSeconds(10));
            Assert.Empty(document.CachedTiles);
            Assert.Empty(document.Pages[0].Tiles);
            Assert.Throws<ObjectDisposedException>(() => stale.Lock());
            AssertAccounting(document);
        }
        finally { gate.Set(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task PanningEvictsColdTilesWithinTheSharedBudgetAndTabSwitchRetainsPublishedImagesUntilClose()
    {
        using var service = new FakePdfDocumentService(1, useRequestedPixelSize: true)
        {
            PageSizes = [(6000, 8000)],
        };
        service.AllowRenders();
        using var document = new DocumentTabViewModel("memory.pdf", service) { Zoom = 5, IsSelected = true };
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();
            await WaitUntilAsync(() => document.CachedTiles.Count > 0 && document.PendingRenderCount == 0,
                TimeSpan.FromSeconds(10));
            PdfTileKey first = document.CachedTiles.First().Key;
            for (int i = 1; i <= 12; i++)
            {
                view.DocumentScroller.Offset = new Vector(i * 2000, i * 1500);
                window.UpdateLayout();
                await WaitUntilAsync(() => document.PendingRenderCount == 0, TimeSpan.FromSeconds(10));
                AssertAccounting(document);
                Assert.True(document.TotalCachedBitmapBytes <= 256L * 1024 * 1024);
            }
            Assert.DoesNotContain(document.CachedTiles, tile => tile.Key == first);
            Assert.True(service.TileCalls.Length > document.CachedTiles.Count);
            PdfPageTile[] retained = document.CachedTiles.ToArray();
            WriteableBitmap overview = document.Pages[0].Image!;
            long total = document.TotalCachedBitmapBytes;
            int calls = service.TileCalls.Length;
            document.IsSelected = false;
            view.DataContext = null;
            window.UpdateLayout();
            Assert.Equal(total, document.TotalCachedBitmapBytes);
            Assert.All(retained, tile => Assert.Contains(tile, document.CachedTiles));
            Assert.Same(overview, document.Pages[0].Image);

            document.IsSelected = true;
            view.DataContext = document;
            window.UpdateLayout();
            await WaitUntilAsync(() => document.PendingRenderCount == 0, TimeSpan.FromSeconds(10));
            Assert.Equal(calls, service.TileCalls.Length);
            Assert.Same(overview, document.Pages[0].Image);
            AssertAccounting(document);

            view.DataContext = null;
            document.Dispose();
            Assert.Equal(0, document.TotalCachedBitmapBytes);
            Assert.Empty(document.CachedTiles);
            Assert.Throws<ObjectDisposedException>(() => overview.Lock());
            Assert.All(retained, tile => Assert.Throws<ObjectDisposedException>(() => tile.Image.Lock()));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task LeavingATabCancelsPendingTilesButKeepsItsCompletedOverview()
    {
        using var gate = new ManualResetEventSlim(false);
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = new TaskCompletionSource<WriteableBitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new FakePdfDocumentService(1, useRequestedPixelSize: true);
        service.AllowRenders();
        service.TileRenderer = (_, _, region, cancellation) =>
        {
            entered.TrySetResult(cancellation);
            gate.Wait();
            var bitmap = NewBitmap(region.Size);
            returned.TrySetResult(bitmap);
            return bitmap;
        };
        using var document = new DocumentTabViewModel("tab.pdf", service) { Zoom = 5, IsSelected = true };
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            CancellationToken token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var overview = document.Pages[0].Image;
            document.IsSelected = false;
            view.DataContext = null;
            window.UpdateLayout();
            Assert.True(token.IsCancellationRequested);
            Assert.Equal(0, document.PendingRenderCount);
            gate.Set();
            WriteableBitmap bitmap = await returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => IsDisposed(bitmap));
            Assert.Empty(document.CachedTiles);
            Assert.Same(overview, document.Pages[0].Image);
            AssertAccounting(document);
        }
        finally { gate.Set(); window.Close(); }
    }

    private static bool IsDisposed(WriteableBitmap bitmap)
    {
        try { using var frame = bitmap.Lock(); return false; }
        catch (ObjectDisposedException) { return true; }
    }

    private static WriteableBitmap NewBitmap(PixelSize size) =>
        new(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);

    private static void AssertTileAllocations(FakePdfDocumentService service) =>
        Assert.All(service.TileCalls, call =>
        {
            Assert.InRange(call.Region.Width, 1, 1028);
            Assert.InRange(call.Region.Height, 1, 1028);
            Assert.True(call.Region.Right <= call.Grid.Width && call.Region.Bottom <= call.Grid.Height);
        });

    private static void AssertAccounting(DocumentTabViewModel document)
    {
        Assert.Equal(LiveBitmapBytes(document), document.CachedBitmapBytes);
        Assert.Equal(document.CachedTiles.Sum(tile => (long)tile.Image.PixelSize.Width * tile.Image.PixelSize.Height * 4),
            document.CachedTileBytes);
        Assert.Equal(document.CachedBitmapBytes + document.CachedTileBytes, document.TotalCachedBitmapBytes);
    }

    private static void SetDpi(Window window, double dpi)
    {
        object impl = window.PlatformImpl!;
        impl.GetType().GetProperty("RenderScaling")!.SetValue(impl, dpi);
        ((Action<double>?)impl.GetType().GetProperty("ScalingChanged")!.GetValue(impl))?.Invoke(dpi);
    }
}
