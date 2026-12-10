using Avalonia;
using Avalonia.VisualTree;
using pdf_fluent.Controls;
using pdf_fluent.ViewModels;

namespace pdf_fluent.Views;

public sealed partial class PdfDocumentView
{
    private void UpdateTileViewports(DocumentTabViewModel document, PdfVirtualizingPanel? panel = null)
    {
        if (!ReferenceEquals(document, DataContext) || _scrollOffsetToRestore is not null || document.Pages.Count == 0) return;
        panel ??= PageItems.GetVisualDescendants().OfType<PdfVirtualizingPanel>().FirstOrDefault();
        if (panel is null || panel.Zoom != document.Zoom) return;
        Size viewport = DocumentScroller.Viewport;
        var window = new Rect(DocumentScroller.Offset.X, DocumentScroller.Offset.Y, viewport.Width, viewport.Height);
        var regions = new Dictionary<PdfPageViewModel, Rect>();
        double scale = DocumentTabViewModel.LayoutScale * document.Zoom;
        foreach (var container in PageItems.GetRealizedContainers())
        {
            if (container.DataContext is not PdfPageViewModel page) continue;
            double left = ReadingPageLeft(panel, page, document.Zoom, viewport.Width);
            double top = panel.Padding.Top + panel.ItemTopAt(page.PageIndex, document.Zoom);
            Rect clip = window.Intersect(new Rect(left, top,
                PdfPageViewModel.PageWidthAt(page, document.Zoom), PdfPageViewModel.PageHeightAt(page, document.Zoom)));
            if (clip.Width <= 0 || clip.Height <= 0) continue;
            regions[page] = new Rect((clip.X - left) / scale, (clip.Y - top) / scale, clip.Width / scale, clip.Height / scale);
        }
        document.SyncTileViewports(regions);
    }
}
