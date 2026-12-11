using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;
using Path = Avalonia.Controls.Shapes.Path;

namespace pdf_fluent.Tests;

public sealed class PdfDocumentViewTests
{
    [AvaloniaFact]
    public async Task ToolbarAndCtrlWheelReachFiveHundredPercentAndRespectBothLimits()
    {
        using ZoomTestHarness harness = await ZoomTestHarness.CreateAsync();
        Button zoomIn = Named<Button>(harness.View, "ZoomInButton");
        Button zoomOut = Named<Button>(harness.View, "ZoomOutButton");
        TextBlock percentage = Assert.IsType<TextBlock>(Named<Button>(harness.View, "ResetZoomButton").Content);

        harness.SetZoomImmediately(4.75);
        Click(harness.Window, zoomIn);
        harness.Zoom.FinishAnimation();
        harness.UpdateLayout();
        Assert.Equal(5.0, harness.Document.Zoom);
        Assert.Equal("500%", percentage.Text);
        Assert.Equal(3000, harness.Document.Pages[0].PageWidth);

        Point pointer = harness.ToWindow(new Point(400, 300));
        harness.Window.MouseWheel(pointer, new Vector(0, 1), RawInputModifiers.Control);
        harness.Zoom.FinishAnimation();
        Assert.Equal(5.0, harness.Document.Zoom);
        Click(harness.Window, zoomIn);
        harness.Zoom.FinishAnimation();
        Assert.Equal(5.0, harness.Document.Zoom);

        harness.SetZoomImmediately(0.5);
        Click(harness.Window, zoomOut);
        harness.Zoom.FinishAnimation();
        Assert.Equal(0.5, harness.Document.Zoom);
    }

    [AvaloniaFact]
    public async Task CtrlWheelChangesZoomWhilePlainWheelDoesNot()
    {
        using var service = new FakePdfDocumentService(pageCount: 3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();

        var view = new PdfDocumentView { DataContext = document };
        var window = new Window
        {
            Width = 1200,
            Height = 900,
            Content = view,
        };

        try
        {
            window.Show();
            window.UpdateLayout();

            window.MouseWheel(new Point(500, 500), new Vector(0, 1), RawInputModifiers.None);
            Assert.Equal(100, document.ZoomPercent);

            window.MouseWheel(new Point(500, 500), new Vector(0, 1), RawInputModifiers.Control);
            view.ZoomController!.FinishAnimation();
            Assert.Equal(125, document.ZoomPercent);

            window.MouseWheel(new Point(500, 500), new Vector(0, -1), RawInputModifiers.Control);
            view.ZoomController!.FinishAnimation();
            Assert.Equal(100, document.ZoomPercent);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ZoomControlsAreCenteredAndEvenlySpacedWithoutRenderingLabels()
    {
        using var service = new FakePdfDocumentService(pageCount: 1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();

        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };

        try
        {
            window.Show();
            window.UpdateLayout();

            Grid documentSurface = Assert.IsType<Grid>(view.Content);
            Assert.Equal(
                Avalonia.Media.Color.Parse("#EEF1F8"),
                Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(documentSurface.Background).Color);
            Grid zoomControls = view.GetVisualDescendants()
                .OfType<Grid>()
                .Single(grid => grid.Name == "ZoomControls");
            Button zoomOut = zoomControls.Children.OfType<Button>().Single(button => button.Name == "ZoomOutButton");
            Button zoomIn = zoomControls.Children.OfType<Button>().Single(button => button.Name == "ZoomInButton");
            TextBlock percentage = Assert.IsType<TextBlock>(Named<Button>(view, "ResetZoomButton").Content);
            double[] centers = new Control[] { zoomOut, percentage, zoomIn }
                .Select(control => control.TranslatePoint(
                    new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), zoomControls)!.Value.X)
                .ToArray();

            Assert.Equal(43, centers[1] - centers[0], precision: 1);
            Assert.Equal(43, centers[2] - centers[1], precision: 1);
            Assert.Equal(58, (centers[0] + centers[2]) / 2, precision: 1);

            Point zoomOutCenter = zoomOut.TranslatePoint(
                new Point(zoomOut.Bounds.Width / 2, zoomOut.Bounds.Height / 2), window)!.Value;
            window.MouseMove(zoomOutCenter);
            Assert.Equal(
                Avalonia.Media.Color.Parse("#0E0F172A"),
                Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(zoomOut.Background).Color);
            Avalonia.Controls.Presenters.ContentPresenter zoomOutSurface = zoomOut.GetVisualChildren()
                .OfType<Avalonia.Controls.Presenters.ContentPresenter>()
                .Single();
            Assert.Equal(
                Avalonia.Media.Color.Parse("#0E0F172A"),
                Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(zoomOutSurface.Background).Color);

            var minus = Assert.IsAssignableFrom<pdf_fluent.Controls.ReaderIcon>(zoomOut.Content);
            Assert.Equal("Minus", minus.Kind);
            Assert.Equal(14, minus.Width);
            Assert.NotNull(minus.Foreground);

            foreach (Button button in new[] { zoomOut, zoomIn })
            {
                var icon = Assert.IsAssignableFrom<Control>(button.Content);
                Point iconCenter = icon.TranslatePoint(
                    new Point(icon.Bounds.Width / 2, icon.Bounds.Height / 2), button)!.Value;
                Assert.InRange(iconCenter.X, button.Bounds.Width / 2 - 0.75, button.Bounds.Width / 2 + 0.75);
                Assert.InRange(iconCenter.Y, button.Bounds.Height / 2 - 0.75, button.Bounds.Height / 2 + 0.75);
            }

            string?[] labels = view.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
            Assert.DoesNotContain("连续滚动", labels);
            Assert.DoesNotContain("按需渲染", labels);
            Assert.DoesNotContain("页面将在滚动时按需渲染", labels);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ReaderChromeUsesAContinuousSurfaceAndSeparateViewport()
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 968, Height = 652, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            var header = Named<Border>(view, "ReaderHeader");
            var viewport = Named<Grid>(view, "DocumentViewport");
            Assert.Equal(48, header.Bounds.Height);
            Assert.Equal(new Thickness(0, 0, 0, 1), header.BorderThickness);
            Assert.Equal(Avalonia.Media.Colors.White, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(header.Background).Color);
            Assert.Equal(header.Bounds.Bottom, viewport.TranslatePoint(default, view)!.Value.Y);
            Assert.True(viewport.ClipToBounds);
            var toolbar = Named<Border>(view, "ReaderToolbar");
            var navigation = Named<Border>(view, "PageNavigation");
            Assert.True(toolbar.TranslatePoint(new Point(toolbar.Bounds.Width, 0), view)!.Value.X <= navigation.TranslatePoint(default, view)!.Value.X);
            var tocButton = Named<Avalonia.Controls.Primitives.ToggleButton>(view, "TableOfContentsButton");
            var nextButton = Named<Button>(view, "MoreToolsButton");
            double leftInset = tocButton.TranslatePoint(default, view)!.Value.X;
            double rightInset = view.Bounds.Width -
                nextButton.TranslatePoint(new Point(nextButton.Bounds.Width, 0), view)!.Value.X;
            Assert.Equal(16, leftInset, precision: 1);
            Assert.Equal(leftInset, rightInset, precision: 1);
            view.DocumentScroller.Offset = new Vector(0, 900);
            window.UpdateLayout();
            Assert.Equal(48, viewport.TranslatePoint(default, view)!.Value.Y);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ReaderToolbarAndPdfPageShareTheSameHorizontalCenter()
    {
        using var service = new FakePdfDocumentService(pageCount: 1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };

        try
        {
            window.Show();
            window.UpdateLayout();

            Border toolbar = view.GetVisualDescendants().OfType<Border>()
                .Single(border => border.Name == "ReaderToolbar");
            Border page = view.GetVisualDescendants().OfType<Border>()
                .First(border => border.Classes.Contains("page-surface"));
            double toolbarCenter = toolbar.TranslatePoint(
                new Point(toolbar.Bounds.Width / 2, 0), view)!.Value.X;
            double pageCenter = page.TranslatePoint(new Point(page.Bounds.Width / 2, 0), view)!.Value.X;

            Assert.Equal(pageCenter, toolbarCenter, precision: 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FloatingPageIndicatorSitsBottomRightWithoutChangingTheViewport()
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            Size before = view.DocumentScroller.Viewport;
            view.ShowPageIndicator(); window.UpdateLayout();
            var indicator = Named<Border>(view, "PageIndicatorOverlay");
            Point bottomRight = indicator.TranslatePoint(
                new Point(indicator.Bounds.Width, indicator.Bounds.Height), view)!.Value;
            Assert.True(indicator.IsVisible);
            Assert.Equal(16, indicator.CornerRadius.TopLeft);
            Assert.Equal(view.Bounds.Width - 20, bottomRight.X, precision: 1);
            Assert.Equal(view.Bounds.Height - 20, bottomRight.Y, precision: 1);
            Assert.True(bottomRight.Y > view.Bounds.Height / 2);
            Assert.Equal(before, view.DocumentScroller.Viewport);
            view.HidePageIndicator(); window.UpdateLayout();
            Assert.Equal(before, view.DocumentScroller.Viewport);
            Assert.False(view.IsPageIndicatorVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task PageGapIsHalfOfItsOriginalHeight()
    {
        using var service = new FakePdfDocumentService(pageCount: 2);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };

        try
        {
            window.Show();
            window.UpdateLayout();
            var panel = view.GetVisualDescendants()
                .OfType<pdf_fluent.Controls.PdfVirtualizingPanel>()
                .Single();
            double firstPageBottom = panel.ItemTopAt(0, panel.Zoom) +
                                     PdfPageViewModel.PageHeightAt(document.Pages[0], panel.Zoom);
            double secondPageTop = panel.ItemTopAt(1, panel.Zoom);

            Assert.Equal(16.5, secondPageTop - firstPageBottom, precision: 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FloatingPageIndicatorShowsOnlyWhenThePageChangesAndHidesAfterTheDelay()
    {
        using var service = new FakePdfDocumentService(pageCount: 3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        var view = new PdfDocumentView { DataContext = document };
        Assert.Equal(TimeSpan.FromMilliseconds(800), view.PageIndicatorAutoHideDelay);
        view.PageIndicatorAutoHideDelay = TimeSpan.FromMilliseconds(60);
        var window = new Window { Width = 1200, Height = 900, Content = view };

        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.False(view.IsPageIndicatorVisible);

            await document.LoadAsync();
            window.UpdateLayout();
            Assert.False(view.IsPageIndicatorVisible);

            Button next = view.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "NextPageButton");
            next.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.Equal(2, document.CurrentPage);
            Assert.True(view.IsPageIndicatorVisible);

            await Task.Delay(180);
            Assert.False(view.IsPageIndicatorVisible);

            next.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.Equal(3, document.CurrentPage);
            Assert.True(view.IsPageIndicatorVisible);

            await Task.Delay(180);
            Assert.False(view.IsPageIndicatorVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PageNavigationChangesTheCurrentPageAndScrollsTheDocument()
    {
        using var service = new FakePdfDocumentService(pageCount: 3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };

        try
        {
            window.Show();
            window.UpdateLayout();
            Button next = view.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "NextPageButton");
            Button previous = view.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "PreviousPageButton");

            Assert.False(previous.IsEnabled);
            Assert.True(next.IsEnabled);
            next.Command?.Execute(null);
            Point nextCenter = next.TranslatePoint(new Point(next.Bounds.Width / 2, next.Bounds.Height / 2), window)!.Value;
            window.MouseDown(nextCenter, MouseButton.Left);
            window.MouseUp(nextCenter, MouseButton.Left);
            window.UpdateLayout();

            Assert.Equal(2, document.CurrentPage);
            Assert.Equal("2 / 3", document.PageIndicator);
            Assert.True(previous.IsEnabled);
            Assert.True(view.IsPageIndicatorVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PageNavigationSupportsConsecutiveNextAndPreviousClicks()
    {
        using var service = new FakePdfDocumentService(pageCount: 4);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 800, Content = view };

        try
        {
            window.Show();
            window.UpdateLayout();
            Button next = view.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "NextPageButton");
            Button previous = view.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "PreviousPageButton");

            for (int expectedPage = 2; expectedPage <= 4; expectedPage++)
            {
                Point center = next.TranslatePoint(
                    new Point(next.Bounds.Width / 2, next.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                window.UpdateLayout();
                Assert.Equal(expectedPage, document.CurrentPage);
            }

            Assert.False(next.IsEnabled);
            for (int expectedPage = 3; expectedPage >= 1; expectedPage--)
            {
                Point center = previous.TranslatePoint(
                    new Point(previous.Bounds.Width / 2, previous.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                window.UpdateLayout();
                Assert.Equal(expectedPage, document.CurrentPage);
            }

            Assert.False(previous.IsEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ConsecutivePageClicksIgnoreStaleLayoutPageUpdates()
    {
        using var service = new FakePdfDocumentService(pageCount: 4);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };

        try
        {
            window.Show();
            window.UpdateLayout();
            Button next = view.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "NextPageButton");
            next.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, document.CurrentPage);

            document.SyncRealizedPages([document.Pages[0]], [document.Pages[0]]);
            Assert.Equal(1, document.CurrentPage);

            next.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(3, document.CurrentPage);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task CurrentPageChangesAfterCrossingHalfOfThePageGap()
    {
        using var service = new FakePdfDocumentService(pageCount: 3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };

        try
        {
            window.Show();
            window.UpdateLayout();
            var panel = view.GetVisualDescendants()
                .OfType<pdf_fluent.Controls.PdfVirtualizingPanel>()
                .Single();
            double secondPageTop = panel.Padding.Top + panel.ItemTopAt(1, panel.Zoom);
            double halfGap = PdfPageViewModel.FooterHeight / 2;

            view.DocumentScroller.Offset = new Vector(0, secondPageTop - halfGap - 1);
            window.UpdateLayout();
            Assert.Equal(1, document.CurrentPage);

            view.DocumentScroller.Offset = new Vector(0, secondPageTop - halfGap + 1);
            window.UpdateLayout();
            Assert.Equal(2, document.CurrentPage);

            view.DocumentScroller.Offset = new Vector(0, secondPageTop);
            window.UpdateLayout();
            Assert.Equal(2, document.CurrentPage);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ToolbarHasNoPlaceholderActionsAndDisabledArrowsUseQuietOutlineIcons()
    {
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), b => b.Name is "AnnotationButton" or "DownloadButton");
            foreach (string name in new[] { "PreviousPageButton", "NextPageButton" })
            {
                Button button = Named<Button>(view, name);
                Assert.False(button.IsEnabled);
                Assert.Equal(1, button.Opacity);
                var icon = Assert.IsAssignableFrom<pdf_fluent.Controls.ReaderIcon>(button.Content);
                Assert.Equal(Avalonia.Media.Color.Parse("#C4C8D2"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(icon.Foreground).Color);
                window.MouseMove(Center(button, window));
                var surface = Named<Avalonia.Controls.Presenters.ContentPresenter>(button, "PART_ContentPresenter");
                Assert.Equal(Avalonia.Media.Colors.Transparent, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(surface.Background).Color);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task FavoriteLivesInToolbarAndPaperMenuHasNoInitialSelection()
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        MenuFlyout? flyout = null;
        try
        {
            window.Show(); window.UpdateLayout();
            var favorite = Named<Button>(view, "FavoriteButton");
            var icon = Named<pdf_fluent.Controls.ReaderIcon>(view, "FavoriteIcon");
            Assert.False(icon.Filled);
            document.IsFavorite = true;
            Assert.True(icon.Filled);
            Assert.Equal(Avalonia.Media.Color.Parse("#B78332"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(icon.Foreground).Color);
            Assert.Equal("取消收藏", ToolTip.GetTip(favorite));
            document.IsFavorite = false;
            Assert.False(icon.Filled);

            var more = Named<Button>(view, "MoreToolsButton");
            flyout = Assert.IsAssignableFrom<MenuFlyout>(more.Flyout);
            Click(window, more);
            var items = flyout.Items.Cast<MenuItem>().ToArray();
            var presenter = items[0].GetVisualAncestors().OfType<MenuFlyoutPresenter>().Single();
            Assert.Equal(-1, presenter.SelectedIndex);
            window.UpdateLayout();
            Assert.Equal(-1, presenter.SelectedIndex);
            Assert.Equal(new CornerRadius(12), presenter.CornerRadius);
            Assert.Equal(Avalonia.Media.Colors.White, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(presenter.Background).Color);
            Assert.Equal(new Thickness(1), presenter.BorderThickness);
            Assert.Equal(new Thickness(8, 10, 8, 12), presenter.Padding);
            Assert.Contains(presenter.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "纸张色调");
            Assert.Equal(new[] { "纯白", "护眼", "深色" }, items.Select(i => i.Header).ToArray());
            Assert.All(items, item =>
            {
                Assert.Equal(new CornerRadius(6), item.CornerRadius);
                Assert.Equal(new Thickness(4, 5), item.Padding);
                Assert.Equal(new Thickness(3, 0), item.Margin);
            });
            window.MouseMove(Center(items[1], window));
            var itemSurface = Named<Border>(items[1], "PART_LayoutRoot");
            Assert.Equal(Avalonia.Media.Color.Parse("#EDE1C9"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(itemSurface.Background).Color);
            Click(window, items[1]);
            Assert.Equal(PaperTone.Sepia, document.PaperTone);
            Assert.True(document.IsSepiaPaper);
            Assert.False(document.IsWhitePaper);
        }
        finally { flyout?.Hide(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task InlinePageInputSharesTheHeaderWithoutInterferingWithArrows()
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            TextBox input = Named<TextBox>(view, "PageJumpTextBox");
            Assert.Equal("1", input.Text);
            Click(window, Named<Button>(view, "NextPageButton")); window.UpdateLayout();
            Assert.Equal(2, document.CurrentPage);
            Assert.Equal("2", input.Text);
            Click(window, input);
            input.Text = "bad";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Assert.Equal("2", input.Text);
            Assert.False(input.IsFocused);
            Assert.Equal(2, document.CurrentPage);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task InlinePageInputNavigatesOnEnterAndExplainsInvalidValues()
    {
        using var service = new FakePdfDocumentService(4);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            TextBox input = Named<TextBox>(view, "PageJumpTextBox");
            Click(window, input); input.Text = "3";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            window.UpdateLayout();
            Assert.Equal(3, document.CurrentPage);
            Assert.Equal("3", input.Text);
            Assert.True(view.DocumentScroller.Offset.Y > 0);
            foreach (string invalid in new[] { "0", "5", "-1", "abc", "", "9999999999999999999" })
            {
                Click(window, input); input.Text = invalid;
                input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal(3, document.CurrentPage);
                Assert.True(Named<Border>(view, "PageInputErrorPanel").IsVisible);
                Assert.Equal("请输入 1 到 4 之间的页码", Named<TextBlock>(view, "PageJumpError").Text);
                Assert.True(input.IsFocused);
            }
            input.Text = "2";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            window.UpdateLayout();
            Assert.Equal(2, document.CurrentPage);
            Assert.False(Named<Border>(view, "PageInputErrorPanel").IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(9)]
    [InlineData(100)]
    [InlineData(12345)]
    public async Task InlinePageInputFitsTheLargestPageNumber(int pageCount)
    {
        using var service = new FakePdfDocumentService(pageCount);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 900, Height = 700, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            var input = Named<TextBox>(view, "PageJumpTextBox");
            var total = Named<TextBlock>(view, "TotalPagesText");
            Assert.True(input.Bounds.Width - input.Padding.Left - input.Padding.Right >= total.Bounds.Width);
            Click(window, input); input.Text = pageCount.ToString();
            Assert.Equal(pageCount.ToString(), input.Text);
            Assert.True(input.Bounds.Width >= document.PageNumberTextWidth + 8);
            var toolbar = Named<Border>(view, "ReaderToolbar");
            var navigation = Named<Border>(view, "PageNavigation");
            Assert.True(toolbar.TranslatePoint(new Point(toolbar.Bounds.Width, 0), view)!.Value.X <= navigation.TranslatePoint(default, view)!.Value.X);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ReaderSearchStartsCompactAndExpandsHighlightedContextsOnRequest()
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
            Rect bounds = viewport.Bounds;
            Click(window, Named<Button>(view, "SearchButton")); window.UpdateLayout();
            var panel = Named<Border>(view, "SearchPanel");
            Assert.True(panel.IsVisible);
            Assert.Equal(new CornerRadius(10), panel.CornerRadius);
            Assert.Equal(bounds, viewport.Bounds);
            double compactHeight = panel.Bounds.Height;
            Assert.False(document.IsSearchContextVisible);
            document.SearchQuery = "text";
            await WaitUntilAsync(() => !document.IsSearching && document.SearchResults.Count == 3);
            window.UpdateLayout();
            Assert.Equal(compactHeight, panel.Bounds.Height);
            Assert.NotNull(document.ActiveSearchResult);
            Click(window, Named<Button>(view, "NextMatchButton"));
            Assert.Equal(2, document.ActiveSearchResult!.PageNumber);
            Click(window, Named<Avalonia.Controls.Primitives.ToggleButton>(view, "SearchContextButton"));
            window.UpdateLayout();
            Assert.True(panel.Bounds.Height > compactHeight);
            var snippets = view.GetVisualDescendants().OfType<pdf_fluent.Controls.SearchContextText>().ToArray();
            Assert.NotEmpty(snippets);
            Assert.All(snippets, snippet => Assert.Contains(snippet.Inlines!.OfType<Avalonia.Controls.Documents.Run>(),
                run => run.Text == "text" && run.Background is Avalonia.Media.ISolidColorBrush brush && brush.Color == Avalonia.Media.Color.Parse("#FEF08A")));
            document.SearchQuery = "no matching phrase";
            await WaitUntilAsync(() => !document.IsSearching);
            Assert.Equal("未找到匹配内容", document.SearchStatus);
            Click(window, Named<Button>(view, "CloseSearchButton"));
            Assert.False(document.IsSearchPanelVisible);
        }
        finally { window.Close(); }
    }
}
