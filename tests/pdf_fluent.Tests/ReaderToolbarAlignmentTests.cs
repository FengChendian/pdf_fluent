using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

/// <summary>
/// 紧凑工具栏的常规图标按钮与页码导航同高，缩放组与页码输入背景同高。
/// 颜色弹层的锚点位置另由 PdfHighlightPaletteTests 覆盖。
/// </summary>
public sealed class ReaderToolbarAlignmentTests
{
    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public async Task HeaderToolButtonsAndCompactInputSurfacesHaveAlignedHeights(double scaling)
    {
        using var service = new FakePdfDocumentService(pageCount: 3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };

        try
        {
            window.Show();
            SetScaling(window, scaling);
            window.UpdateLayout();

            var header = Named<Border>(view, "ReaderHeader");
            var navigation = Named<Border>(view, "PageNavigation");
            double expectedBottom = Bottom(navigation, view);

            Button[] tools = header.GetVisualDescendants()
                .OfType<Button>()
                .Where(button => button.Classes.Contains("tool-button") && button.IsVisible && !button.Classes.Contains("zoom-button"))
                .ToArray();

            Assert.NotEmpty(tools);
            foreach (Button tool in tools)
            {
                // 同排图标按钮维持一致的正方形点击区域。
                Assert.Equal(navigation.Bounds.Height, tool.Bounds.Height, precision: 1);
                Assert.Equal(tool.Bounds.Height, tool.Bounds.Width, precision: 1);
                Assert.Equal(expectedBottom, Bottom(tool, view), precision: 1);
            }

            var zoomBackground = Named<Border>(view, "ZoomControlsBackground");
            var input = Named<TextBox>(view, "PageJumpTextBox");
            var inputSurface = Named<Border>(input, "PART_BorderElement");
            Assert.Equal(26, zoomBackground.Bounds.Height, precision: 1);
            Assert.Equal(zoomBackground.Bounds.Height, inputSurface.Bounds.Height, precision: 1);
            Assert.InRange(Math.Abs(Center(zoomBackground, view).Y - Center(inputSurface, view).Y), 0, 1 / scaling);
            Assert.True(zoomBackground.Bounds.Height < navigation.Bounds.Height);

            foreach (string name in new[] { "ZoomOutButton", "ResetZoomButton", "ZoomInButton" })
            {
                var button = Named<Button>(view, name);
                window.MouseMove(Center(button, window));
                window.UpdateLayout();
                var surface = Named<ContentPresenter>(button, "PART_ContentPresenter");
                Assert.Equal(zoomBackground.Bounds.Height, surface.Bounds.Height, precision: 1);
                Assert.Equal(Avalonia.Media.Color.Parse("#0E0F172A"),
                    Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(surface.Background).Color);
                Assert.InRange(Math.Abs(Center(surface, view).Y - Center(zoomBackground, view).Y), 0, 1 / scaling);
            }
        }
        finally { window.Close(); }
    }

    private static double Bottom(Control control, Visual relativeTo) =>
        control.TranslatePoint(default, relativeTo)!.Value.Y + control.Bounds.Height;

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public async Task SidebarLabelsStayCenteredInTheActualTemplateWhenSelectedAndHovered(double scaling)
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show();
            SetScaling(window, scaling);
            window.UpdateLayout();
            Click(window, Named<ToggleButton>(view, "TableOfContentsButton"));
            await WaitUntilAsync(() =>
            {
                window.UpdateLayout();
                return Named<Grid>(view, "TableOfContentsOverlay").Bounds.Width == 264;
            });
            var buttons = new[] { Named<ToggleButton>(view, "OutlinePaneButton"), Named<ToggleButton>(view, "AnnotationsPaneButton") };
            foreach (ToggleButton selected in buttons)
            {
                Click(window, selected);
                window.UpdateLayout();
                Assert.True(selected.IsChecked);
                foreach (ToggleButton button in buttons)
                {
                    window.MouseMove(Center(button, window));
                    window.UpdateLayout();
                    var presenter = Named<ContentPresenter>(button, "PART_ContentPresenter");
                    var text = presenter.GetVisualDescendants().OfType<TextBlock>().Single();
                    Point labelCenter = Center(text, view), buttonCenter = Center(button, view);
                    Assert.InRange(Math.Abs(labelCenter.X - buttonCenter.X), 0, 0.51 / scaling);
                    Assert.InRange(Math.Abs(labelCenter.Y - buttonCenter.Y), 0, 0.51 / scaling);
                }
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(900, 1)]
    [InlineData(1200, 1)]
    [InlineData(900, 1.25)]
    [InlineData(1200, 1.5)]
    [InlineData(1200, 2)]
    public async Task ToolbarAndFindBarHaveBalancedVerticalSpaceAndDistinctButtonGaps(int width, double scaling)
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = width, Height = 900, Content = view };
        try
        {
            window.Show(); SetScaling(window, scaling); window.UpdateLayout();
            var header = Named<Border>(view, "ReaderHeader");
            var search = Named<Button>(view, "SearchButton");
            double topSpace = search.TranslatePoint(default, header)!.Value.Y;
            // Compare against the painted border: at 125%, one DIP rounds to 0.8 DIP.
            double paintedBorderBottom = Math.Round(header.BorderThickness.Bottom * scaling) / scaling;
            double bottomSpace = header.Bounds.Height - paintedBorderBottom - Bottom(search, header);
            Assert.InRange(topSpace, 8.5 - 1 / scaling, 8.5 + 1 / scaling);
            Assert.InRange(bottomSpace, 8.5 - 1 / scaling, 8.5 + 1 / scaling);
            Assert.InRange(Math.Abs(topSpace - bottomSpace), 0, 1 / scaling + 0.01);
            AssertGap(search, view.HighlightButton, view, 8, scaling);
            AssertGap(view.HighlightButton, Named<Button>(view, "FavoriteButton"), view, 8, scaling);
            AssertGap(Named<Button>(view, "ZoomOutButton"), Named<Button>(view, "ResetZoomButton"), view, 4, scaling);
            AssertGap(Named<Button>(view, "ResetZoomButton"), Named<Button>(view, "ZoomInButton"), view, 4, scaling);
            var toolbar = Named<Border>(view, "ReaderToolbar");
            var navigation = Named<Border>(view, "PageNavigation");
            Assert.True(toolbar.TranslatePoint(new Point(toolbar.Bounds.Width, 0), view)!.Value.X <= navigation.TranslatePoint(default, view)!.Value.X);

            Click(window, search); window.UpdateLayout();
            var bar = Named<Grid>(view, "FindBar");
            var panel = Named<Border>(view, "SearchPanel");
            var viewport = Named<Grid>(view, "DocumentViewport");
            Assert.InRange(panel.TranslatePoint(default, viewport)!.Value.Y, 15.5, 16.5);
            Control[] actions =
            [
                Named<ToggleButton>(view, "SearchCaseButton"), Named<ToggleButton>(view, "SearchContextButton"),
                Named<Button>(view, "PreviousMatchButton"), Named<Button>(view, "NextMatchButton"), Named<Button>(view, "CloseSearchButton"),
            ];
            foreach (Control action in actions)
            {
                double top = action.TranslatePoint(default, bar)!.Value.Y;
                double bottom = bar.Bounds.Height - Bottom(action, bar);
                Assert.InRange(top, 7.5, 8.5);
                Assert.InRange(Math.Abs(top - bottom), 0, 1 / scaling);
            }
            for (int index = 1; index < actions.Length; index++) AssertGap(actions[index - 1], actions[index], view, 6, scaling);
        }
        finally { window.Close(); }
    }

    private static void AssertGap(Control left, Control right, Visual root, double expected, double scaling)
    {
        double gap = right.TranslatePoint(default, root)!.Value.X - left.TranslatePoint(new Point(left.Bounds.Width, 0), root)!.Value.X;
        // Allow floating-point noise at the one-device-pixel rounding boundary.
        Assert.InRange(Math.Abs(gap - expected), 0, 1 / scaling + 1e-9);
    }

    private static void SetScaling(Window window, double scaling)
    {
        object impl = window.PlatformImpl!;
        Type type = impl.GetType();
        type.GetProperty("RenderScaling")!.SetValue(impl, scaling);
        ((Action<double>?)type.GetProperty("ScalingChanged")!.GetValue(impl))?.Invoke(scaling);
    }
}
