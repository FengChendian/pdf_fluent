using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

public sealed class PdfSearchLifecycleTests
{
    [AvaloniaFact]
    public async Task RebindingReaderWithExpandedFindDoesNotNavigateBackToTheActiveMatch()
    {
        using var firstService = new FakePdfDocumentService(8);
        using var secondService = new FakePdfDocumentService(8);
        using var first = new DocumentTabViewModel("first.pdf", firstService);
        using var second = new DocumentTabViewModel("second.pdf", secondService);
        await first.LoadAsync();
        await second.LoadAsync();
        var view = new PdfDocumentView { DataContext = first };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            first.ShowSearch();
            first.IsSearchContextVisible = true;
            first.SearchQuery = "PDF";
            await WaitUntilAsync(() => !first.IsSearching && first.SearchResults.Count == 8);
            first.GoToSearchResult(first.SearchResults[1]);
            window.UpdateLayout();
            view.DocumentScroller.Offset = new Vector(0, 2400);
            window.UpdateLayout();
            double savedOffset = view.DocumentScroller.Offset.Y;
            int savedPage = first.CurrentPage;
            var active = first.ActiveSearchResult;
            Assert.True(savedPage > active!.PageNumber);
            view.DataContext = second; window.UpdateLayout();
            view.DataContext = first; window.UpdateLayout();
            Assert.False(first.IsSearching);
            Assert.Same(active, first.ActiveSearchResult);
            Assert.Equal(savedPage, first.CurrentPage);
            Assert.Equal(savedOffset, view.DocumentScroller.Offset.Y, 1);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CompletedSearchRetainsActiveResultWhenReturningToTabOrReopeningFind()
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        document.ShowSearch();
        document.SearchQuery = "text";
        await WaitUntilAsync(() => !document.IsSearching && document.SearchResults.Count == 3);
        var result = document.SearchResults[1];
        document.GoToSearchResult(result);
        var selection = document.Selection;

        document.SetReaderToolsActive(false);
        document.SetReaderToolsActive(true);
        Assert.False(document.IsSearching);
        Assert.Equal(2, document.CurrentPage);
        Assert.Same(result, document.ActiveSearchResult);
        Assert.Equal(selection, document.Selection);
        document.HideSearch();
        document.ShowSearch();
        Assert.False(document.IsSearching);
        Assert.Equal(3, document.SearchResults.Count);
        Assert.Same(result, document.ActiveSearchResult);
        Assert.Equal(2, document.CurrentPage);
    }

    [AvaloniaFact]
    public async Task InterruptedSearchResumesWithoutDuplicatingResultsOrLosingTheActiveMatch()
    {
        using var service = new FakePdfDocumentService(4);
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.BeforeTextLoad = page =>
        {
            if (page != 2) return;
            service.BlockTextLoads();
            blocked.TrySetResult();
        };
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        document.ShowSearch();
        document.SearchQuery = "text";
        await blocked.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await WaitUntilAsync(() => document.SearchResults.Count == 2);
        var first = document.SearchResults[0];
        var active = document.SearchResults[1];
        document.GoToSearchResult(active);
        document.SetReaderToolsActive(false);
        Assert.False(document.IsSearching);
        Assert.Equal(2, document.SearchResults.Count);
        document.SetReaderToolsActive(true);
        Assert.Equal(2, document.SearchResults.Count);
        service.AllowTextLoads();
        await WaitUntilAsync(() => !document.IsSearching && document.SearchResults.Count == 4);
        Assert.Same(first, document.SearchResults[0]);
        Assert.Same(active, document.ActiveSearchResult);
        Assert.Equal(2, document.CurrentPage);
        Assert.Equal(new[] { 0, 1, 2, 3 }, service.TextPages);
        document.SearchQuery = string.Empty;
        Assert.Empty(document.SearchResults);
        Assert.False(document.HasSelection);
    }

    [AvaloniaFact]
    public async Task ReloadDoesNotReusePendingTextOrSearchResultsFromPreviousPageModels()
    {
        using var service = new FakePdfDocumentService(3);
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool blockOnce = true;
        service.BeforeTextLoad = page =>
        {
            if (page != 2 || !blockOnce) return;
            blockOnce = false;
            service.BlockTextLoads();
            blocked.TrySetResult();
        };
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        document.ShowSearch();
        document.SearchQuery = "text";
        await blocked.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await WaitUntilAsync(() => document.SearchResults.Count == 2);
        var oldPage = document.Pages[2];
        var oldResult = document.SearchResults[0];
        await document.LoadAsync();
        Assert.Empty(document.SearchResults);
        await WaitUntilAsync(() => service.TextLoadCancellationCount > 0);
        service.AllowTextLoads();
        await WaitUntilAsync(() => !document.IsSearching && document.SearchResults.Count == 3);
        Assert.Null(oldPage.Text);
        Assert.NotNull(document.Pages[2].Text);
        Assert.Equal(2, service.TextPages.Count(page => page == 2));
        Assert.NotSame(oldResult, document.SearchResults[0]);
        Assert.Equal(new[] { 1, 2, 3 }, document.SearchResults.Select(result => result.PageNumber));
    }
}
