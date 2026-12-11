using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

public sealed class PdfPageNavigationTests
{
    [AvaloniaFact]
    public async Task EditingPageNumberDoesNotResizeOrMoveTheViewport()
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            var viewport = Named<Grid>(view, "DocumentViewport");
            Rect before = viewport.Bounds;
            var input = Named<TextBox>(view, "PageJumpTextBox");
            Click(window, input); input.Text = "2"; window.UpdateLayout();
            Assert.True(input.IsFocused);
            Assert.Equal(before, viewport.Bounds);
            Assert.Equal(1, document.CurrentPage);
            Click(window, Named<Button>(view, "SearchButton"));
            Assert.Equal("1", input.Text);
            Assert.Equal(before, viewport.Bounds);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task DisabledPageArrowsDoNotHoverOrFocusTheInlineInput(int pageCount, bool atEnd)
    {
        using var service = new FakePdfDocumentService(pageCount);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            if (atEnd) { view.DocumentScroller.Offset = new Vector(0, view.DocumentScroller.Extent.Height); window.UpdateLayout(); }
            var input = Named<TextBox>(view, "PageJumpTextBox");
            foreach (var arrow in new[] { Named<Button>(view, "PreviousPageButton"), Named<Button>(view, "NextPageButton") })
            {
                var surface = Named<ContentPresenter>(arrow, "PART_ContentPresenter");
                window.MouseMove(Center(arrow, window));
                Assert.Equal(arrow.IsEnabled ? Color.Parse("#0E0F172A") : Colors.Transparent, BrushColor(surface));
                if (!arrow.IsEnabled)
                {
                    int current = document.CurrentPage;
                    Click(window, arrow);
                    Assert.Equal(current, document.CurrentPage);
                    Assert.False(input.IsFocused);
                }
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClampedPageNavigationUsesTheDisplayedPageWhenReversingDirection(bool rapidClicks)
    {
        using var service = new FakePdfDocumentService(pageCount: 5);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        document.Zoom = DocumentTabViewModel.MinZoom;
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 1400, Content = view };

        try
        {
            window.Show();
            window.UpdateLayout();
            var next = Named<Button>(view, "NextPageButton");
            var previous = Named<Button>(view, "PreviousPageButton");

            // Several whole pages fit below the current page at the bottom.
            view.DocumentScroller.Offset = new Vector(0, view.DocumentScroller.Extent.Height);
            window.UpdateLayout();
            Assert.Equal("3 / 5", document.PageIndicator);
            double bottomOffset = view.DocumentScroller.Offset.Y;

            for (int click = 0; click < 6; click++)
            {
                Click(window, next);
                if (!rapidClicks)
                {
                    window.UpdateLayout();
                    Assert.Equal("3 / 5", document.PageIndicator);
                }
            }

            window.UpdateLayout();
            Assert.Equal(bottomOffset, view.DocumentScroller.Offset.Y);
            Assert.Equal("3 / 5", document.PageIndicator);

            Click(window, previous);
            window.UpdateLayout();
            Assert.Equal("2 / 5", document.PageIndicator);
            Assert.True(view.DocumentScroller.Offset.Y < bottomOffset);
            Click(window, previous);
            window.UpdateLayout();
            Assert.Equal("1 / 5", document.PageIndicator);
            Assert.False(previous.IsEnabled);
        }
        finally { window.Close(); }
    }

    private static Color BrushColor(ContentPresenter presenter) =>
        Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color;
}
