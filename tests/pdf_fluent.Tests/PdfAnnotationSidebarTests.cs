using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using pdf_fluent.Models;
using pdf_fluent.Services;
using pdf_fluent.ViewModels;
using pdf_fluent.Views;
using Xunit;
using static pdf_fluent.Tests.PdfTestHelpers;

namespace pdf_fluent.Tests;

public sealed class PdfAnnotationSidebarTests
{
    [AvaloniaFact]
    public async Task AnnotationsAreLazyAndScanOutwardsFromCurrentPageAndTrackHighlightUndo()
    {
        using var service = new FakePdfDocumentService(7);
        service.AnnotationPages[1] = [new PdfAnnotation(1, "便笺", "Review this", "Author", new PdfRect(10, 700, 30, 680), Colors.Gold)];
        var highlight = new PdfHighlight(3, [new PdfRect(19, 751, 51, 737)], Colors.Yellow);
        service.InitialHighlights.Add(highlight);
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        document.CurrentPage = 4;
        document.IsTableOfContentsOpen = true;
        Assert.Empty(service.RequestedAnnotationPages);
        document.IsAnnotationsPaneSelected = true;
        await WaitUntilAsync(() => !document.IsLoadingAnnotations);
        Assert.Equal(new[] { 3, 2, 4, 1, 5, 0, 6 }, service.RequestedAnnotationPages);
        Assert.Equal(new[] { 1, 3 }, document.Annotations.Select(a => a.PageIndex));
        Assert.Equal("PDF", document.Annotations[1].Contents);
        Assert.Same(highlight, document.Annotations[1].Highlight);
        Assert.Equal(new[] { 3 }, service.TextPages); // Empty pages never extract text for the sidebar.
        Assert.True(document.RemoveHighlight(highlight));
        Assert.Single(document.Annotations);
        document.Undo();
        Assert.Equal(2, document.Annotations.Count);
        document.IsAnnotationsPaneSelected = false;
        document.IsAnnotationsPaneSelected = true;
        await WaitUntilAsync(() => !document.IsLoadingAnnotations);
        Assert.Equal(7, service.RequestedAnnotationPages.Length);
        Assert.Equal(2, document.Annotations.Count);
    }

    [AvaloniaFact]
    public async Task ClosingSidebarCancelsTheInFlightScanAndReopeningResumesFromCurrentPage()
    {
        using var service = new FakePdfDocumentService(5);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.AnnotationLoader = (_, token) =>
        {
            started.TrySetResult();
            try { token.WaitHandle.WaitOne(); token.ThrowIfCancellationRequested(); }
            finally { canceled.TrySetResult(); }
            return [];
        };
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        document.CurrentPage = 3;
        document.IsAnnotationsPaneSelected = true;
        Assert.Empty(service.RequestedAnnotationPages);
        document.IsTableOfContentsOpen = true;
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        document.IsTableOfContentsOpen = false;
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(document.IsLoadingAnnotations);
        Assert.Equal(new[] { 2 }, service.RequestedAnnotationPages);
        Assert.Empty(document.Annotations);
        service.AnnotationLoader = null;
        document.CurrentPage = 5;
        document.IsTableOfContentsOpen = true;
        await WaitUntilAsync(() => !document.IsLoadingAnnotations);
        Assert.Equal(new[] { 2, 4, 3, 2, 1, 0 }, service.RequestedAnnotationPages);
    }

    [AvaloniaTheory]
    [InlineData(0, 400)]
    [InlineData(1, 450)]
    [InlineData(2, 380)]
    [InlineData(3, 130)]
    public async Task SidebarContainsOnlyOutlineAndAnnotationsAndNavigatesWithoutCharacterExtraction(int rotation, double noteTop)
    {
        using var service = new FakePdfDocumentService(6);
        service.PageSizes = Enumerable.Range(0, 6)
            .Select(page => page == 4 && (rotation & 1) != 0 ? (800d, 600d) : (600d, 800d)).ToArray();
        service.LinkPages[4] = new PdfLinkPage(4, new PdfRect(0, 800, 600, 0), [], rotation);
        service.AnnotationPages[4] = [new PdfAnnotation(4, "便笺", "A note", "", new PdfRect(450, 400, 470, 380), Colors.Gold)];
        service.BlockTextLoads();
        using var document = new DocumentTabViewModel("unused.pdf", service);
        await document.LoadAsync();
        var view = new PdfDocumentView { DataContext = document };
        var window = new Window { Width = 1200, Height = 900, Content = view };
        try
        {
            window.Show(); window.UpdateLayout();
            Click(window, Named<ToggleButton>(view, "TableOfContentsButton"));
            await Task.Delay(280); window.UpdateLayout();
            var sidebar = Named<Grid>(view, "TableOfContentsOverlay");
            Assert.Equal(new[] { "目录", "批注" }, sidebar.GetVisualDescendants().OfType<ToggleButton>()
                .Where(b => b.Classes.Contains("sidebar-segment")).Select(b => b.Content));
            Click(window, Named<ToggleButton>(view, "AnnotationsPaneButton"));
            await WaitUntilAsync(() => !document.IsLoadingAnnotations);
            window.UpdateLayout();
            var list = Named<ListBox>(view, "AnnotationsList");
            Assert.Single(list.Items);
            var item = list.GetVisualDescendants().OfType<ListBoxItem>().Single();
            Click(window, item);
            double expectedOffset = 24 + 4 * (800 + PdfPageViewModel.FooterHeight)
                + noteTop - view.DocumentScroller.Bounds.Height / 3;
            await WaitUntilAsync(() => Math.Abs(view.DocumentScroller.Offset.Y - expectedOffset) < 0.1);
            Assert.Null(document.GetLoadedText(4));
            Assert.True(document.IsTableOfContentsOpen);
        }
        finally { window.Close(); service.AllowTextLoads(); }
    }

    [AvaloniaFact]
    public void PdfiumReadsUnicodeNotesAndSkipsNavigationAndDuplicatePopupAnnotations()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".pdf");
        string output = file + ".saved.pdf";
        try
        {
            static string PdfString(string value) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value)) + ">";
            WritePdf(file,
            [
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Annots [4 0 R 5 0 R 6 0 R 7 0 R 8 0 R] >>",
                $"<< /Type /Annot /Subtype /Text /Rect [10 100 30 120] /Contents {PdfString("中文便笺 📝")} /T {PdfString("审阅者")} /C [1 0.8 0.2] >>",
                "<< /Type /Annot /Subtype /Underline /Rect [10 60 80 75] /Contents (underlined) /QuadPoints [10 75 80 75 10 60 80 60] /C [0 0 1] >>",
                "<< /Type /Annot /Subtype /Link /Rect [10 30 80 45] /A << /S /URI /URI (https://example.com) >> >>",
                "<< /Type /Annot /Subtype /Popup /Rect [30 100 100 170] /Parent 4 0 R >>",
                $"<< /Type /Annot /Subtype /Highlight /Rect [10 10 80 25] /QuadPoints [10 25 80 25 10 10 80 10] /Contents {PdfString("高亮备注")} /T {PdfString("作者")} /C [1 1 0] >>",
            ]);
            using var service = new PDFiumService();
            var notes = service.GetPageAnnotations(file, 0);
            Assert.Equal(2, notes.Count);
            Assert.Equal("中文便笺 📝", notes[0].Contents);
            Assert.Equal("审阅者", notes[0].Author);
            Assert.Equal("下划线", notes[1].Kind);
            var highlight = Assert.Single(service.LoadHighlights(file, 0));
            Assert.Equal("高亮备注", highlight.Contents);
            service.SaveHighlightsToTemp(file, [highlight], output, new HashSet<int> { 0 });
            var saved = Assert.Single(service.LoadHighlights(output, 0));
            Assert.Equal(highlight.Contents, saved.Contents);
            Assert.Equal(highlight.Author, saved.Author);
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
            if (File.Exists(output)) File.Delete(output);
        }
    }

    private static void WritePdf(string file, string[] objects)
    {
        using var stream = File.Create(file);
        void Write(string text) { byte[] bytes = Encoding.ASCII.GetBytes(text); stream.Write(bytes); }
        Write("%PDF-1.7\n");
        var offsets = new List<long>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(stream.Position);
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        long xref = stream.Position;
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (long offset in offsets) Write($"{offset:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
}
