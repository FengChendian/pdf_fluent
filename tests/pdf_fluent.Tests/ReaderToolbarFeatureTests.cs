using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Skia;
using Avalonia.VisualTree;
using pdf_fluent.Controls;
using pdf_fluent.Services;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using SkiaSharp;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

public sealed class ReaderToolbarFeatureTests
{
    [AvaloniaTheory]
    [InlineData(PaperTone.White, "#FFFFFF")]
    [InlineData(PaperTone.Sepia, "#FBF8F1")]
    [InlineData(PaperTone.Dark, "#26282D")]
    public async Task PaperToneChangesRealPagePixelsAndKeepsTheOriginalBitmapAndCache(PaperTone tone, string expected)
    {
        using var scope = (IDisposable)typeof(AvaloniaLocator).GetMethod("EnterScope")!.Invoke(null, null)!;
        SkiaPlatform.Initialize();
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        // Opaque white paper with a black ink square, composed over a magenta exterior.
        var bitmap = new WriteableBitmap(new PixelSize(80, 80), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var buffer = bitmap.Lock())
            for (int y = 0; y < 80; y++)
            for (int x = 0; x < 80; x++)
                Marshal.WriteInt32(buffer.Address + y * buffer.RowBytes + x * 4, x is >= 20 and < 40 && y is >= 20 and < 40 ? unchecked((int)0xFF000000) : -1);
        var displayPage = new PdfPageViewModel(0, 80, 80, 1);
        displayPage.SetImage(bitmap, 1);
        try
        {
            document.PaperTone = tone;
            var control = new PdfPageImage { Page = displayPage, Document = document, Width = 80, Height = 80 };
            control.Measure(new Size(80, 80)); control.Arrange(new Rect(0, 0, 80, 80));
            using var surface = SKSurface.Create(new SKImageInfo(80, 80));
            surface.Canvas.Clear(SKColors.Magenta);
            await Avalonia.Skia.Helpers.DrawingContextHelper.RenderAsync(surface.Canvas, control);
            using var image = surface.Snapshot();
            using var result = SKBitmap.FromImage(image);
            SKColor paper = result.GetPixel(10, 10), ink = result.GetPixel(30, 30);
            Color target = Color.Parse(expected);
            Assert.Equal(target.R, paper.Red); Assert.Equal(target.G, paper.Green); Assert.Equal(target.B, paper.Blue);
            Assert.Equal(255, paper.Alpha);
            if (tone == PaperTone.Dark) Assert.True(ink.Red > 220 && ink.Green > 220 && ink.Blue > 220);
            else Assert.Equal(SKColors.Black, ink);
            Assert.Same(bitmap, displayPage.Image);
            Assert.Equal(0, document.CachedBitmapBytes);
            Assert.Equal(0, service.RenderCallCount);
        }
        finally { displayPage.ClearImage(); }
    }

    [AvaloniaFact]
    public async Task ToolbarFavoriteClickPersistsAndTogglesItsOutlineAndSolidState()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pdf_fluent_tests", Guid.NewGuid().ToString("N"));
        string favorites = Path.Combine(directory, "favorites.json");
        using var service = new FakePdfDocumentService(1);
        using var document = new DocumentTabViewModel("favorite.pdf", service);
        await document.LoadAsync();
        using var main = new MainViewModel(new PDFiumService(), new RecentDocumentsService(Path.Combine(directory, "recent.json")), new FavoriteDocumentsService(favorites));
        main.OpenDocuments.Add(document); main.SelectedDocument = document;
        var window = new MainWindow { DataContext = main };
        try
        {
            window.Show(); window.UpdateLayout();
            var view = window.GetVisualDescendants().OfType<PdfDocumentView>().Single();
            var icon = Named<ReaderIcon>(view, "FavoriteIcon");
            var button = Named<Button>(view, "FavoriteButton");
            Click(window, button);
            Assert.True(document.IsFavorite); Assert.True(icon.Filled);
            Assert.Single(new FavoriteDocumentsService(favorites).Load());
            Click(window, button);
            Assert.False(document.IsFavorite); Assert.False(icon.Filled);
            Assert.Empty(new FavoriteDocumentsService(favorites).Load());
        }
        finally { window.Close(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [AvaloniaFact]
    public async Task FindEnterShiftEnterCaseAndEscapeWorkInCompactMode()
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 900, Height = 700, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            Click(window, Named<Button>(view, "SearchButton"));
            var input = Named<TextBox>(view, "SearchTextBox");
            input.Text = "pdf";
            input.SelectAll();
            var searchText = input.GetVisualDescendants().OfType<TextPresenter>().Single();
            Assert.Equal(Color.Parse("#CFE5FC"), Assert.IsAssignableFrom<ISolidColorBrush>(searchText.SelectionBrush).Color);
            Assert.Equal(Color.Parse("#18181B"), Assert.IsAssignableFrom<ISolidColorBrush>(searchText.SelectionForegroundBrush).Color);
            await WaitUntilAsync(() => !document.IsSearching && document.SearchResults.Count == 3);
            Click(window, Named<ToggleButton>(view, "SearchContextButton"));
            window.UpdateLayout();
            var results = Named<ListBox>(view, "SearchResultsList");
            var selected = results.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.IsSelected);
            var selectedSurface = Named<ContentPresenter>(selected, "PART_ContentPresenter");
            void AssertSelectedSurface()
            {
                Assert.Equal(Color.Parse("#E8F3FE"), Assert.IsAssignableFrom<ISolidColorBrush>(selectedSurface.Background).Color);
                Assert.Equal(new CornerRadius(8), selectedSurface.CornerRadius);
            }
            AssertSelectedSurface();
            window.MouseMove(Center(selected, window));
            AssertSelectedSurface();
            Click(window, selected);
            AssertSelectedSurface();
            Click(window, Named<ToggleButton>(view, "SearchContextButton"));
            input.Focus();
            Assert.Equal(1, document.ActiveSearchResult!.PageNumber);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Assert.Equal(2, document.ActiveSearchResult!.PageNumber);
            window.KeyPress(Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter, null);
            Assert.Equal(1, document.ActiveSearchResult!.PageNumber);
            document.StepSearchResult(-1);
            Assert.Equal(3, document.ActiveSearchResult!.PageNumber);
            var caseButton = Named<ToggleButton>(view, "SearchCaseButton");
            Click(window, caseButton);
            Assert.True(document.SearchMatchCase);
            await WaitUntilAsync(() => !document.IsSearching);
            Assert.Empty(document.SearchResults);
            Click(window, caseButton);
            Assert.False(document.SearchMatchCase);
            await WaitUntilAsync(() => !document.IsSearching && document.SearchResults.Count == 3);
            Click(window, caseButton);
            await WaitUntilAsync(() => !document.IsSearching);
            Assert.Empty(document.SearchResults);
            input.Text = "PDF";
            await WaitUntilAsync(() => !document.IsSearching && document.SearchResults.Count == 3);
            input.Focus(); window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(document.IsSearchPanelVisible);
            Assert.False(document.IsSearchContextVisible);
            Click(window, Named<Button>(view, "SearchButton"));
            Assert.True(document.IsSearchPanelVisible);
            Click(window, Named<Button>(view, "SearchButton"));
            Assert.False(document.IsSearchPanelVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ContextUsesLiteralTextAndHighlightsAllCaseInsensitiveOccurrences()
    {
        var snippet = new SearchContextText { Context = "<PDF> pdf PDF & text", Query = "pdf" };
        Assert.Equal(3, snippet.Inlines!.OfType<Run>().Count(run => run.Background is not null));
        Assert.Equal("<PDF> pdf PDF & text", string.Concat(snippet.Inlines!.OfType<Run>().Select(r => r.Text)));
        snippet.MatchCase = true;
        Assert.Single(snippet.Inlines!.OfType<Run>(), run => run.Background is not null);
        snippet.Query = "missing";
        Assert.DoesNotContain(snippet.Inlines!.OfType<Run>(), run => run.Background is not null);
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(2)]
    public async Task FindTypographyAndCaseButtonRenderTheReferenceStates(double scaling)
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); SetScaling(window, scaling); window.UpdateLayout();
            Click(window, Named<Button>(view, "SearchButton")); window.UpdateLayout();
            var input = Named<TextBox>(view, "SearchTextBox");
            var count = Named<TextBlock>(view, "SearchMatchCountText");
            var button = Named<ToggleButton>(view, "SearchCaseButton");
            var surface = Named<ContentPresenter>(button, "PART_ContentPresenter");
            var label = surface.GetVisualDescendants().OfType<TextBlock>().Single();
            Assert.Equal(12, input.FontSize);
            Assert.Equal(12, label.FontSize);
            Assert.Equal(FontWeight.SemiBold, label.FontWeight);
            Assert.Equal(12, count.FontSize);
            Assert.Equal(FontWeight.Normal, count.FontWeight);
            Assert.Contains("Inter", new Typeface(label.FontFamily, label.FontStyle, label.FontWeight).GlyphTypeface.FamilyName);
            Assert.Contains("Inter", new Typeface(input.FontFamily).GlyphTypeface.FamilyName);
            Assert.NotEmpty(count.FontFeatures!);
            count.SetCurrentValue(TextBlock.TextProperty, "1 / 6"); window.UpdateLayout();
            Assert.Equal(count.TextLayout.HitTestTextPosition(0).Width, count.TextLayout.HitTestTextPosition(4).Width, 3);

            void AssertPaint(string background, string foreground)
            {
                Assert.Equal(Color.Parse(background), Assert.IsAssignableFrom<ISolidColorBrush>(surface.Background).Color);
                Assert.Equal(Color.Parse(foreground), Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
            }
            AssertPaint("Transparent", "#52525B");
            window.MouseMove(Center(button, window));
            AssertPaint("#0E0F172A", "#18181B");
            Click(window, button);
            Assert.True(document.SearchMatchCase);
            AssertPaint("#160F172A", "#18181B");
            window.MouseMove(new Point(300, 300));
            AssertPaint("#160F172A", "#18181B");
            window.MouseDown(Center(button, window), MouseButton.Left);
            AssertPaint("#160F172A", "#18181B");
            window.MouseUp(Center(button, window), MouseButton.Left);
            Assert.False(document.SearchMatchCase);
            window.MouseMove(new Point(300, 300));
            AssertPaint("Transparent", "#52525B");
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public async Task ReaderTextSharesTwelvePointSizeAndAlignedBaselines(double scaling)
    {
        using var scope = (IDisposable)typeof(AvaloniaLocator).GetMethod("EnterScope")!.Invoke(null, null)!;
        SkiaPlatform.Initialize();
        // Other Headless tests may already have cached the synthetic font services.
        var locator = (AvaloniaLocator)typeof(AvaloniaLocator).GetProperty("CurrentMutable")!.GetValue(null)!;
        object PlatformService(Type type) => typeof(AvaloniaLocator).GetMethod("GetService",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(locator, [type])!;
        void Bind<T>(T value)
        {
            object binding = typeof(AvaloniaLocator).GetMethod("Bind", Type.EmptyTypes)!
                .MakeGenericMethod(typeof(T)).Invoke(locator, null)!;
            binding.GetType().GetMethod("ToConstant")!.MakeGenericMethod(typeof(T)).Invoke(binding, [value]);
        }
        Bind(new FontManager((IFontManagerImpl)PlatformService(typeof(IFontManagerImpl))));
        Bind(new Avalonia.Media.TextFormatting.TextShaper(
            (ITextShaperImpl)PlatformService(typeof(ITextShaperImpl))));
        using var service = new FakePdfDocumentService(123);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        document.ShowSearch();
        // Match Program.WithInterFont's inherited font while measuring with real Skia metrics.
        var view = new PdfDocumentView
        {
            DataContext = document,
            FontFamily = new FontFamily("avares://Avalonia.Fonts.Inter/Assets#Inter")
        };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); SetScaling(window, scaling); window.UpdateLayout();
            var input = Named<TextBox>(view, "SearchTextBox");
            var count = Named<TextBlock>(view, "SearchMatchCountText");
            var button = Named<ToggleButton>(view, "SearchCaseButton");
            var label = Named<ContentPresenter>(button, "PART_ContentPresenter")
                .GetVisualDescendants().OfType<TextBlock>().Single();
            var searchText = input.GetVisualDescendants().OfType<TextPresenter>().Single();
            input.Text = "PDF";
            window.UpdateLayout();
            var pageInput = Named<TextBox>(view, "PageJumpTextBox");
            var pageText = pageInput.GetVisualDescendants().OfType<TextPresenter>().Single();
            var total = Named<TextBlock>(view, "TotalPagesText");
            var separator = ((StackPanel)total.Parent!).Children.OfType<TextBlock>().Single(text => text.Text == "/");
            var zoom = Named<Button>(view, "ResetZoomButton").GetVisualDescendants().OfType<TextBlock>().Single();
            Assert.Equal(12, input.FontSize);
            Assert.Equal(12, label.FontSize);
            Assert.Equal(FontWeight.SemiBold, label.FontWeight);
            foreach (var text in new[] { count, total, separator, zoom })
            {
                Assert.Equal(12, text.FontSize);
                Assert.Equal(FontWeight.Normal, text.FontWeight);
                Assert.Contains("Inter", new Typeface(text.FontFamily).GlyphTypeface.FamilyName);
            }
            Assert.Equal(12, pageInput.FontSize);

            // Include template text origins, not just the outer controls' vertical centers.
            double Baseline(Control control, double baseline) => control.TranslatePoint(new Point(0, baseline), view)!.Value.Y;
            void AssertAligned(double expected, double actual) => Assert.True(Math.Abs(expected - actual) * scaling <= 0.01,
                $"Expected baseline {expected}, actual {actual}, scaling {scaling}");
            foreach (string indicator in new[] { "0 / 0", "1 / 6", "123 / 999" })
            {
                count.SetCurrentValue(TextBlock.TextProperty, indicator);
                window.UpdateLayout();
                double countBaseline = Baseline(count, count.TextLayout.Baseline);
                AssertAligned(countBaseline, Baseline(label, label.TextLayout.Baseline));
                AssertAligned(countBaseline, Baseline(searchText, searchText.TextLayout.Baseline));
            }
            double totalBaseline = Baseline(total, total.TextLayout.Baseline);
            AssertAligned(totalBaseline, Baseline(pageText, pageText.TextLayout.Baseline));
            AssertAligned(totalBaseline, Baseline(separator, separator.TextLayout.Baseline));
            AssertAligned(totalBaseline, Baseline(zoom, zoom.TextLayout.Baseline));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(2)]
    public async Task PaperChoicesHavePersistentSelectionAndDistinctTonalHoverColors(double scaling)
    {
        using var service = new FakePdfDocumentService(3);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        MenuFlyout? flyout = null;
        try
        {
            window.Show(); SetScaling(window, scaling); window.UpdateLayout();
            var more = Named<Button>(view, "MoreToolsButton");
            flyout = Assert.IsType<UnselectedMenuFlyout>(more.Flyout);
            string[] backgrounds = ["#FFFFFF", "#FBF8F1", "#26282D"];
            string[] currentBackgrounds = ["#F5F6F8", "#F4EBD8", "#343A44"];
            string[] hoverBackgrounds = ["#E9ECF1", "#EDE1C9", "#414854"];
            string[] currentHoverBackgrounds = ["#E5E9EF", "#E6D5B5", "#4C5665"];
            string[] foregrounds = ["#18181B", "#2C261E", "#E4E4E7"];
            foreach (int selected in new[] { 1, 2, 0, 0 })
            {
                Click(window, more);
                var items = flyout.Items.Cast<MenuItem>().ToArray();
                var presenter = items[0].GetVisualAncestors().OfType<MenuFlyoutPresenter>().Single();
                Assert.Equal(-1, presenter.SelectedIndex); // Synchronous, before the first layout/paint.
                window.UpdateLayout();
                Assert.Equal(-1, presenter.SelectedIndex);
                Assert.Equal(3, items.Length);
                int current = (int)document.PaperTone;
                Assert.Single(items, item => item.Classes.Contains("current"));
                Assert.Contains("current", items[current].Classes);
                Assert.True(items[current].IsChecked);
                Assert.Equal(new Thickness(2), Named<Border>(items[current], "PART_LayoutRoot").BorderThickness);
                double top = items[0].TranslatePoint(default, presenter)!.Value.Y;
                for (int index = 0; index < items.Length; index++)
                {
                    var item = items[index];
                    Assert.Equal(top, item.TranslatePoint(default, presenter)!.Value.Y, 1);
                    Assert.InRange(Math.Abs(item.Bounds.Width - items[0].Bounds.Width), 0, 1 / scaling);
                    Assert.Equal(32, item.Bounds.Height);
                    if (index > 0)
                        Assert.True(item.TranslatePoint(default, presenter)!.Value.X >=
                            items[index - 1].TranslatePoint(new Point(items[index - 1].Bounds.Width, 0), presenter)!.Value.X + 5 / scaling);
                    var surface = Named<Border>(item, "PART_LayoutRoot");
                    var label = surface.GetVisualDescendants().OfType<TextBlock>().Single();
                    Assert.Equal(Color.Parse(index == current ? currentBackgrounds[index] : backgrounds[index]), Assert.IsAssignableFrom<ISolidColorBrush>(surface.Background).Color);
                    Assert.Equal(Color.Parse(foregrounds[index]), Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
                    var mark = Named<Avalonia.Controls.Shapes.Path>(item, "PaperToneSelectedMark");
                    Assert.Equal(index == current, mark.IsVisible);
                    Assert.InRange(Math.Abs(Center(label, presenter).Y - Center(item, presenter).Y), 0, 0.51 / scaling);
                    window.MouseMove(Center(item, window));
                    Assert.Equal(Color.Parse(index == current ? currentHoverBackgrounds[index] : hoverBackgrounds[index]), Assert.IsAssignableFrom<ISolidColorBrush>(surface.Background).Color);
                    Assert.Equal(index == current, mark.IsVisible);
                    Assert.Equal(new Thickness(2), Named<Border>(items[current], "PART_LayoutRoot").BorderThickness);
                }
                Click(window, items[selected]);
                Assert.Equal((PaperTone)selected, document.PaperTone);
                Assert.False(flyout.IsOpen);
            }
        }
        finally { flyout?.Hide(); window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(2)]
    public async Task PageInputKeepsItsBackgroundAndSearchStatusIsLeftAlignedAndVerticallyCentered(double scaling)
    {
        using var service = new FakePdfDocumentService(123);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); SetScaling(window, scaling); window.UpdateLayout();
            var input = Named<TextBox>(view, "PageJumpTextBox");
            var total = Named<TextBlock>(view, "TotalPagesText");
            var text = input.GetVisualDescendants().OfType<TextPresenter>().Single();
            Assert.InRange(Math.Abs(input.Bounds.Height - 26) * scaling, 0, 0.51);
            Assert.True(input.Bounds.Width > input.Bounds.Height);
            Assert.InRange(Math.Abs(Center(input, view).Y - Center(total, view).Y), 0, 0.51 / scaling);
            Assert.True(input.Bounds.Width - input.Padding.Left - input.Padding.Right >= total.Bounds.Width);
            Assert.InRange(input.Bounds.Height - text.TextLayout.Height, 0, 15);
            var percentage = Assert.IsType<TextBlock>(Named<Button>(view, "ResetZoomButton").Content);
            Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(percentage.Foreground).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);
            var pageInputSurface = Named<Border>(input, "PART_BorderElement");
            void AssertPageBackground() => Assert.Equal(Color.Parse("#0E0F172A"),
                Assert.IsAssignableFrom<ISolidColorBrush>(pageInputSurface.Background).Color);
            AssertPageBackground();
            window.MouseMove(Center(input, window));
            AssertPageBackground();
            Click(window, input);
            input.SelectAll();
            Assert.True(input.IsFocused);
            Assert.Equal(input.Text, input.SelectedText);
            Assert.Equal(Color.Parse("#CFE5FC"), Assert.IsAssignableFrom<ISolidColorBrush>(text.SelectionBrush).Color);
            Assert.Equal(Color.Parse("#52525B"), Assert.IsAssignableFrom<ISolidColorBrush>(text.SelectionForegroundBrush).Color);
            AssertPageBackground();
            window.MouseMove(new Point(300, 300));
            Assert.True(input.IsFocused);
            AssertPageBackground();
            view.DocumentScroller.Focus();
            Assert.False(input.IsFocused);
            AssertPageBackground();

            Click(window, Named<Button>(view, "SearchButton"));
            Click(window, Named<ToggleButton>(view, "SearchContextButton"));
            window.UpdateLayout();
            var status = Named<TextBlock>(view, "SearchStatusText");
            var panel = Named<Border>(view, "SearchContextPanel");
            var results = Named<ListBox>(view, "SearchResultsList");
            Assert.False(results.IsVisible); // An empty result list must not reserve padding below the hint.
            foreach (string message in new[] { "输入关键词以搜索全文", "未找到匹配内容", "找到 123 处匹配" })
            {
                status.SetCurrentValue(TextBlock.TextProperty, message);
                window.UpdateLayout();
                var line = Assert.Single(status.TextLayout.TextLines);
                double left = status.TranslatePoint(new Point(line.Start, 0), panel)!.Value.X;
                Assert.InRange(Math.Abs(left - 12), 0, 1 / scaling);
                double textCenter = status.TranslatePoint(new Point(0, status.TextLayout.Height / 2), panel)!.Value.Y;
                double contentCenter = panel.BorderThickness.Top +
                    (panel.Bounds.Height - panel.BorderThickness.Top - panel.BorderThickness.Bottom) / 2;
                Assert.InRange(Math.Abs(textCenter - contentCenter), 0, 0.51 / scaling);
            }
        }
        finally { window.Close(); }
    }

    private static void SetScaling(Window window, double scaling)
    {
        object impl = window.PlatformImpl!;
        Type type = impl.GetType();
        type.GetProperty("RenderScaling")!.SetValue(impl, scaling);
        ((Action<double>?)type.GetProperty("ScalingChanged")!.GetValue(impl))?.Invoke(scaling);
    }
}
