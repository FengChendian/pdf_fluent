using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using pdf_fluent.Controls;
using pdf_fluent.Models;
using pdf_fluent.Services;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;

namespace pdf_fluent.Tests;

public sealed class ReadingPositionTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PagePositionsPreserveTopPaddingAndPageGapsAtFiveHundredPercent(bool atGap)
    {
        PdfReadingPosition saved;
        double expectedOffset;
        using (var service = new FakePdfDocumentService(12))
        using (var document = new DocumentTabViewModel("saved.pdf", service) { Zoom = 5 })
        {
            await document.LoadAsync();
            var reader = new PdfDocumentView { DataContext = document };
            var window = new Window { Content = reader, Width = 1000, Height = 800 };
            try
            {
                window.Show();
                window.UpdateLayout();
                var panel = reader.PageItems.GetVisualDescendants().OfType<PdfVirtualizingPanel>().Single();
                expectedOffset = atGap ? panel.Padding.Top + panel.ItemTopAt(4, 5) - 8 : 0;
                reader.DocumentScroller.Offset = new Vector(0, expectedOffset);
                window.UpdateLayout();
                saved = Assert.IsType<PdfReadingPosition>(document.ReadingPosition);
                Assert.Equal(atGap ? 5 : 1, saved.PageNumber);
                Assert.Equal(0, saved.PageY);
            }
            finally { window.Close(); }
        }
        using var reopenedService = new FakePdfDocumentService(12);
        using var reopened = new DocumentTabViewModel("saved.pdf", reopenedService, readingPosition: saved);
        await reopened.LoadAsync();
        var reopenedReader = new PdfDocumentView { DataContext = reopened };
        var reopenedWindow = new Window { Content = reopenedReader, Width = 1000, Height = 800 };
        try
        {
            reopenedWindow.Show();
            reopenedWindow.UpdateLayout();
            Assert.Equal(expectedOffset, reopenedReader.DocumentScroller.Offset.Y, 3);
            Assert.Equal(saved.PageNumber, reopened.ReadingPosition!.PageNumber);
            Assert.Equal(0, reopened.ReadingPosition.PageY);
        }
        finally { reopenedWindow.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0.75, 1000, 1.0)]
    [InlineData(1.75, 1200, 1.5)]
    [InlineData(3.25, 1000, 2.0)]
    [InlineData(5.0, 1000, 1.0)]
    [InlineData(5.0, 1200, 2.0)]
    public async Task ClosingAndReopeningUsesThePagePointAtTheSavedZoom(double zoom, double newWidth, double newDpi)
    {
        string directory = Path.Combine(Path.GetTempPath(), "pdf_fluent-tests", Guid.NewGuid().ToString("N"));
        string recentPath = Path.Combine(directory, "recent.json");
        string filePath = PdfTestHelpers.SamplePdfPath();
        try
        {
            PdfReadingPosition saved;
            {
                using var service = new PDFiumService();
                using var model = new MainViewModel(service, new RecentDocumentsService(recentPath),
                    new FavoriteDocumentsService(Path.Combine(directory, "favorites.json")));
                var window = new MainWindow { DataContext = model, Width = 1000, Height = 800 };
                try
                {
                    window.Show();
                    await model.OpenDocumentAsync(filePath);
                    window.UpdateLayout();
                    PdfDocumentView reader = Reader(window);
                    reader.EnsureZoomController();
                    reader.ZoomController!.ZoomTo(zoom, null, animate: false);
                    window.UpdateLayout();
                    var panel = reader.PageItems.GetVisualDescendants().OfType<PdfVirtualizingPanel>().Single();
                    reader.DocumentScroller.Offset = new Vector(zoom >= 1.75 ? 321.25 : 0,
                        panel.Padding.Top + panel.ItemTopAt(4, zoom) + 235.75 * zoom);
                    window.UpdateLayout();
                    DocumentTabViewModel document = model.SelectedDocument!;
                    saved = Assert.IsType<PdfReadingPosition>(document.ReadingPosition);
                    Assert.Equal(5, saved.PageNumber);
                    Assert.Equal(235.75, saved.PageY, 3);
                    Assert.Equal(zoom, saved.Zoom);

                    model.ShowHomeCommand.Execute(null);
                    window.UpdateLayout();
                    model.SelectedDocument = document;
                    window.UpdateLayout();
                    Assert.Equal(saved.PageNumber, document.ReadingPosition!.PageNumber);
                    Assert.Equal(saved.PageY, document.ReadingPosition.PageY, 3);
                    await model.CloseDocumentCommand.ExecuteAsync(document);
                    Assert.Equal(saved, Assert.Single(new RecentDocumentsService(recentPath).Load()).ReadingPosition);
                }
                finally { window.Close(); }
            }

            // Discard the legacy offsets: the page point must be sufficient,
            // including after restarting the app with another viewport/DPI.
            var history = new RecentDocumentsService(recentPath);
            RecentDocument stored = Assert.Single(history.Load());
            stored.ScrollOffsetX = stored.ScrollOffsetY = 0;
            history.Save([stored]);
            using var reopenedService = new PDFiumService();
            using var reopenedModel = new MainViewModel(reopenedService, history,
                new FavoriteDocumentsService(Path.Combine(directory, "favorites.json")));
            var reopenedWindow = new MainWindow { DataContext = reopenedModel, Width = newWidth, Height = 900 };
            try
            {
                reopenedWindow.Show();
                object impl = reopenedWindow.PlatformImpl!;
                impl.GetType().GetProperty("RenderScaling")!.SetValue(impl, newDpi);
                ((Action<double>?)impl.GetType().GetProperty("ScalingChanged")!.GetValue(impl))?.Invoke(newDpi);
                await reopenedModel.OpenRecentCommand.ExecuteAsync(reopenedModel.RecentDocuments.Single());
                reopenedWindow.UpdateLayout();
                PdfDocumentView reader = Reader(reopenedWindow);
                DocumentTabViewModel document = reopenedModel.SelectedDocument!;
                PdfReadingPosition restored = Assert.IsType<PdfReadingPosition>(document.ReadingPosition);
                Assert.Null(document.PendingReadingPosition);
                Assert.Equal(zoom, document.Zoom);
                Assert.Equal(saved.PageNumber, restored.PageNumber);
                bool canScrollHorizontally = reader.DocumentScroller.Extent.Width > reader.DocumentScroller.Viewport.Width;
                if (canScrollHorizontally) Assert.Equal(saved.PageX, restored.PageX, 3);
                Assert.Equal(saved.PageY, restored.PageY, 3);
                Assert.Equal(newDpi, document.RenderScaling, 3);

                // Check the actual page visual, not only the persisted fields.
                reader.EnsureZoomController();
                var image = reader.PageItems.GetRealizedContainers()
                    .SelectMany(container => container.GetVisualDescendants().OfType<PdfPageImage>())
                    .Single(control => control.Page!.PageNumber == saved.PageNumber);
                Point point = image.TranslatePoint(new Point(saved.PageX * zoom, saved.PageY * zoom),
                    reader.ZoomController!.InputSource)!.Value;
                if (canScrollHorizontally)
                    Assert.InRange(point.X, saved.ViewportAnchorX * reader.DocumentScroller.Viewport.Width - 1,
                        saved.ViewportAnchorX * reader.DocumentScroller.Viewport.Width + 1);
                else
                    // A widened viewport centres paper that now fits. The saved
                    // point stays visible even when horizontal scrolling clamps.
                    Assert.InRange(point.X, 0, reader.DocumentScroller.Viewport.Width);
                Assert.InRange(point.Y, saved.ViewportAnchorY * reader.DocumentScroller.Viewport.Height - 1,
                    saved.ViewportAnchorY * reader.DocumentScroller.Viewport.Height + 1);
            }
            finally { reopenedWindow.Close(); }
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [AvaloniaFact]
    public async Task SavedPagePointsAreClampedWhenTheDocumentHasChanged()
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("saved.pdf", service, readingPosition: new PdfReadingPosition
        {
            PageNumber = 999, PageX = 100000, PageY = 100000, Zoom = 100,
        });
        await document.LoadAsync();
        var reader = new PdfDocumentView { DataContext = document };
        var window = new Window { Content = reader, Width = 1000, Height = 800 };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Equal(5, document.Zoom);
            Assert.Null(document.PendingReadingPosition);
            PdfReadingPosition restored = Assert.IsType<PdfReadingPosition>(document.ReadingPosition);
            Assert.Equal(3, restored.PageNumber);
            Assert.InRange(restored.PageX, 0, document.Pages[2].PointWidth);
            Assert.InRange(restored.PageY, 0, document.Pages[2].PointHeight);
            Assert.InRange(reader.DocumentScroller.Offset.Y, 0,
                reader.DocumentScroller.Extent.Height - reader.DocumentScroller.Viewport.Height);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(1, double.NaN)]
    public async Task InvalidPagePointsFallBackToTheLegacyOffset(int page, double zoom)
    {
        using var service = new FakePdfDocumentService(12);
        using var document = new DocumentTabViewModel("saved.pdf", service, new Vector(0, 2400),
            readingPosition: new PdfReadingPosition { PageNumber = page, Zoom = zoom });
        await document.LoadAsync();
        Assert.Null(document.PendingReadingPosition);
        Assert.Equal(1, document.Zoom);
        Assert.Equal(2400, document.ScrollOffset.Y);
    }

    [AvaloniaFact]
    public async Task FailedLegacyDocumentLoadKeepsItsSavedLayoutVersion()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pdf_fluent-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string filePath = Path.Combine(directory, "invalid.pdf");
        string recentPath = Path.Combine(directory, "recent.json");
        File.WriteAllText(filePath, "This is not a PDF.");
        new RecentDocumentsService(recentPath).Save([new RecentDocument
        {
            FilePath = filePath,
            ScrollLayoutVersion = 1,
            ScrollOffsetY = 1165.5,
        }]);
        try
        {
            using var model = new MainViewModel(new PDFiumService(), new RecentDocumentsService(recentPath),
                new FavoriteDocumentsService(Path.Combine(directory, "favorites.json")));
            await model.OpenRecentCommand.ExecuteAsync(model.RecentDocuments.Single());
            DocumentTabViewModel document = Assert.IsType<DocumentTabViewModel>(model.SelectedDocument);
            Assert.NotNull(document.ErrorMessage);
            await model.CloseDocumentCommand.ExecuteAsync(document);
            RecentDocument stored = Assert.Single(new RecentDocumentsService(recentPath).Load());
            Assert.Equal(1, stored.ScrollLayoutVersion);
            Assert.Equal(1165.5, stored.ScrollOffsetY);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [AvaloniaTheory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 1032.5, 832.5)] // In the fixed-size gap after page 0.
    [InlineData(1, 1165.5, 940.5)] // 100 pt into page 1, whose height differs from page 0.
    [InlineData(2, 1165.5, 1165.5)]
    public async Task SavedLayoutMigrationKeepsPageGapsAndRunsOnlyOnce(int version, double oldY, double expectedY)
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("saved.pdf", service, new Vector(149, oldY),
            savedScrollLayoutVersion: version);
        await document.LoadAsync();
        Assert.Equal(expectedY, document.ScrollOffset.Y, 6);
        Assert.Equal(version < 2 ? 124 : 149, document.ScrollOffset.X, 6);

        await document.LoadAsync();
        Assert.Equal(expectedY, document.ScrollOffset.Y, 6);
        Assert.Equal(version < 2 ? 124 : 149, document.ScrollOffset.X, 6);
    }

    [AvaloniaFact]
    public async Task OpeningAtSavedOffsetOnlyRendersTheRestoredViewport()
    {
        using var service = new FakePdfDocumentService(20);
        using var document = new DocumentTabViewModel("saved.pdf", service, new Vector(0, 6000));
        await document.LoadAsync();
        service.AllowRenders();
        var reader = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1000, Height = 800, Content = reader };
        try
        {
            window.Show();
            window.UpdateLayout();
            await PdfTestHelpers.WaitUntilAsync(() => service.RenderCallCount > 0 && document.PendingRenderCount == 0);
            int[] realized = reader.PageItems.GetRealizedContainers()
                .Select(container => ((PdfPageViewModel)container.DataContext!).PageIndex).ToArray();
            Assert.Equal(6000, reader.DocumentScroller.Offset.Y, precision: 1);
            Assert.DoesNotContain(0, service.RenderedPages);
            Assert.All(service.RenderedPages, index => Assert.Contains(index, realized));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task SwitchingTabsAndHomeReusesBitmapsAndClosingReleasesOnlyThatTab()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pdf_fluent-tests", Guid.NewGuid().ToString("N"));
        using var viewModel = new MainViewModel(
            new PDFiumService(),
            new RecentDocumentsService(Path.Combine(directory, "recent.json")),
            new FavoriteDocumentsService(Path.Combine(directory, "favorites.json")));
        using var firstService = new FakePdfDocumentService(8, 640, 800);
        using var secondService = new FakePdfDocumentService(8, 640, 800);
        var first = new DocumentTabViewModel("first.pdf", firstService);
        var second = new DocumentTabViewModel("second.pdf", secondService);
        await first.LoadAsync();
        await second.LoadAsync();
        firstService.AllowRenders();
        secondService.AllowRenders();
        viewModel.OpenDocuments.Add(first);
        viewModel.OpenDocuments.Add(second);
        viewModel.SelectedDocument = first;
        var window = new MainWindow { DataContext = viewModel };

        try
        {
            async Task WaitForPagesAsync()
            {
                window.UpdateLayout();
                await PdfTestHelpers.WaitUntilAsync(() =>
                    Reader(window).PageItems.GetRealizedContainers()
                        .Select(container => container.DataContext as PdfPageViewModel)
                        .OfType<PdfPageViewModel>()
                        .All(page => page.Image is not null) &&
                    viewModel.SelectedDocument!.PendingRenderCount == 0);
            }

            window.Show();
            await WaitForPagesAsync();
            ScrollToPage(window, first, 2);
            await WaitForPagesAsync();
            var firstBitmaps = first.Pages.Where(page => page.Image is not null)
                .ToDictionary(page => page, page => page.Image!);
            Assert.NotEmpty(firstBitmaps);
            int firstRenderCount = firstService.RenderCallCount;

            viewModel.SelectedDocument = second;
            await WaitForPagesAsync();
            ScrollToPage(window, second, 4);
            await WaitForPagesAsync();
            var secondBitmaps = second.Pages.Where(page => page.Image is not null)
                .ToDictionary(page => page, page => page.Image!);
            Assert.NotEmpty(secondBitmaps);
            int secondRenderCount = secondService.RenderCallCount;

            for (int iteration = 0; iteration < 2; iteration++)
            {
                viewModel.ShowHomeCommand.Execute(null);
                window.UpdateLayout();
                foreach (DocumentTabViewModel document in new[] { first, second })
                {
                    viewModel.SelectedDocument = document;
                    await WaitForPagesAsync();
                }
            }

            Assert.Equal(firstRenderCount, firstService.RenderCallCount);
            Assert.Equal(secondRenderCount, secondService.RenderCallCount);
            Assert.All(firstBitmaps, entry => Assert.Same(entry.Value, entry.Key.Image));
            Assert.All(secondBitmaps, entry => Assert.Same(entry.Value, entry.Key.Image));
            Assert.Equal(PdfTestHelpers.LiveBitmapBytes(first), first.CachedBitmapBytes);
            Assert.Equal(PdfTestHelpers.LiveBitmapBytes(second), second.CachedBitmapBytes);

            await viewModel.CloseDocumentCommand.ExecuteAsync(first);
            window.UpdateLayout();

            Assert.Same(second, viewModel.SelectedDocument);
            Assert.DoesNotContain(first, viewModel.OpenDocuments);
            Assert.Equal(0, first.CachedBitmapBytes);
            Assert.Equal(0, first.CachedPageCount);
            Assert.All(firstBitmaps, entry =>
            {
                Assert.Null(entry.Key.Image);
                Assert.Throws<ObjectDisposedException>(() => entry.Value.Lock());
            });
            Assert.All(secondBitmaps, entry => Assert.Same(entry.Value, entry.Key.Image));
            Assert.Equal(secondRenderCount, secondService.RenderCallCount);
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task SwitchingTabsAndHomeRestoresAndPersistsEachScrollOffset()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pdf_fluent-tests", Guid.NewGuid().ToString("N"));
        string recentPath = Path.Combine(directory, "recent.json");
        using var viewModel = new MainViewModel(
            new PDFiumService(),
            new RecentDocumentsService(recentPath),
            new FavoriteDocumentsService(Path.Combine(directory, "favorites.json")));
        using var firstService = new FakePdfDocumentService(8);
        using var secondService = new FakePdfDocumentService(8);
        var first = new DocumentTabViewModel("first.pdf", firstService);
        var second = new DocumentTabViewModel("second.pdf", secondService);
        await first.LoadAsync();
        await second.LoadAsync();
        viewModel.OpenDocuments.Add(first);
        viewModel.OpenDocuments.Add(second);
        viewModel.RecentDocuments.Add(new RecentDocumentViewModel(new RecentDocument
        {
            FilePath = first.FilePath,
            PageCount = first.PageCount,
        }));
        viewModel.RecentDocuments.Add(new RecentDocumentViewModel(new RecentDocument
        {
            FilePath = second.FilePath,
            PageCount = second.PageCount,
        }));
        viewModel.SelectedDocument = first;
        var window = new MainWindow { DataContext = viewModel };

        try
        {
            window.Show();
            window.UpdateLayout();
            ScrollToPage(window, first, 2);
            Vector firstOffset = first.ScrollOffset;
            Assert.True(firstOffset.Y > 0);

            viewModel.SelectedDocument = second;
            window.UpdateLayout();
            ScrollToPage(window, second, 4);
            Vector secondOffset = second.ScrollOffset;
            Assert.True(secondOffset.Y > firstOffset.Y);

            viewModel.ShowHomeCommand.Execute(null);
            window.UpdateLayout();
            viewModel.SelectedDocument = first;
            window.UpdateLayout();
            Assert.Equal(firstOffset.Y, Reader(window).DocumentScroller.Offset.Y, precision: 1);

            viewModel.ShowHomeCommand.Execute(null);
            window.UpdateLayout();
            viewModel.SelectedDocument = second;
            window.UpdateLayout();
            Assert.Equal(secondOffset.Y, Reader(window).DocumentScroller.Offset.Y, precision: 1);

            RecentDocument[] stored = new RecentDocumentsService(recentPath).Load()
                .OrderBy(document => document.FilePath)
                .ToArray();
            Assert.Equal(2, stored.Length);
            Assert.Equal(firstOffset.Y, stored[0].ScrollOffsetY, precision: 1);
            Assert.Equal(secondOffset.Y, stored[1].ScrollOffsetY, precision: 1);
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task OpeningFromRecentDocumentsJumpsToThePersistedOffset(int layoutVersion)
    {
        string directory = Path.Combine(Path.GetTempPath(), "pdf_fluent-tests", Guid.NewGuid().ToString("N"));
        string recentPath = Path.Combine(directory, "recent.json");
        string filePath = PdfTestHelpers.SamplePdfPath();
        using var service = new PDFiumService();
        var sizes = service.GetPageSizes(filePath);
        double precedingHeight = sizes.Take(2).Sum(size => size.Height);
        double oldScale = layoutVersion < 2 ? 1.25 : 1;
        double savedOffset = (layoutVersion == 0 ? 72 : 24) +
            (precedingHeight + 100) * oldScale + 2 * PdfPageViewModel.FooterHeight;
        double expectedOffset = 24 + precedingHeight + 100 + 2 * PdfPageViewModel.FooterHeight;
        new RecentDocumentsService(recentPath).Save([
            new RecentDocument
            {
                FilePath = filePath,
                ScrollOffsetY = savedOffset,
                ScrollLayoutVersion = layoutVersion,
                LastOpened = DateTimeOffset.Now,
            },
        ]);
        using var viewModel = new MainViewModel(
            service,
            new RecentDocumentsService(recentPath),
            new FavoriteDocumentsService(Path.Combine(directory, "favorites.json")));
        var window = new MainWindow { DataContext = viewModel };

        try
        {
            window.Show();
            await viewModel.OpenRecentCommand.ExecuteAsync(viewModel.RecentDocuments.Single());
            window.UpdateLayout();

            DocumentTabViewModel document = Assert.IsType<DocumentTabViewModel>(viewModel.SelectedDocument);
            Assert.Equal(expectedOffset, document.ScrollOffset.Y, precision: 1);
            Assert.Equal(expectedOffset, Reader(window).DocumentScroller.Offset.Y, precision: 1);
            Assert.Equal(3, document.CurrentPage);
            RecentDocument stored = Assert.Single(new RecentDocumentsService(recentPath).Load());
            Assert.Equal(RecentDocument.CurrentScrollLayoutVersion, stored.ScrollLayoutVersion);
            Assert.Equal(expectedOffset, stored.ScrollOffsetY, precision: 1);
            PdfReadingPosition position = Assert.IsType<PdfReadingPosition>(stored.ReadingPosition);
            Assert.Equal(3, position.PageNumber);
            Assert.Equal(100, position.PageY, 3);
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static PdfDocumentView Reader(Window window) =>
        window.GetVisualDescendants().OfType<PdfDocumentView>().Single();

    private static void ScrollToPage(Window window, DocumentTabViewModel document, int pageIndex)
    {
        PdfDocumentView reader = Reader(window);
        var panel = reader.GetVisualDescendants().OfType<PdfVirtualizingPanel>().Single();
        reader.DocumentScroller.Offset = new Vector(0, panel.Padding.Top + panel.ItemTopAt(pageIndex, document.Zoom));
        window.UpdateLayout();
    }
}
