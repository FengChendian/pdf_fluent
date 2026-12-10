using Avalonia;
using Avalonia.VisualTree;
using pdf_fluent.Controls;
using pdf_fluent.Models;
using pdf_fluent.ViewModels;

namespace pdf_fluent.Views;

public sealed partial class PdfDocumentView
{
    private void CaptureReadingPosition(DocumentTabViewModel document)
    {
        Size viewport = DocumentScroller.Viewport;
        if (!ReferenceEquals(document, DataContext) || _scrollOffsetToRestore is not null ||
            document.PendingReadingPosition is not null || document.Pages.Count == 0 ||
            viewport.Width <= 0 || viewport.Height <= 0) return;
        var panel = PageItems.GetVisualDescendants().OfType<PdfVirtualizingPanel>().FirstOrDefault();
        if (panel is null || panel.Zoom != document.Zoom) return;

        Vector offset = DocumentScroller.Offset;
        // Find the first visible paper rather than relying on a ScrollChanged
        // event's potentially stale effective viewport or CurrentPage value.
        int low = 0, high = document.Pages.Count - 1;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (panel.Padding.Top + panel.ItemTopAt(middle + 1, document.Zoom) <= offset.Y)
                low = middle + 1;
            else high = middle;
        }
        if (low + 1 < document.Pages.Count &&
            panel.Padding.Top + panel.ItemTopAt(low, document.Zoom) +
                PdfPageViewModel.PageHeightAt(document.Pages[low], document.Zoom) <= offset.Y)
            low++;

        PdfPageViewModel page = document.Pages[low];
        double scale = DocumentTabViewModel.LayoutScale * document.Zoom;
        double left = ReadingPageLeft(panel, page, document.Zoom, viewport.Width);
        double top = panel.Padding.Top + panel.ItemTopAt(low, document.Zoom);
        double x = Math.Clamp((offset.X + viewport.Width / 2 - left) / scale, 0, page.PointWidth);
        double y = Math.Clamp((offset.Y - top) / scale, 0, page.PointHeight);
        document.UpdateScrollOffset(offset);
        document.UpdateReadingPosition(new PdfReadingPosition
        {
            PageNumber = low + 1,
            PageX = x,
            PageY = y,
            Zoom = document.Zoom,
            ViewportAnchorX = (left + x * scale - offset.X) / viewport.Width,
            ViewportAnchorY = (top + y * scale - offset.Y) / viewport.Height,
        });
    }

    private bool TryGetReadingPositionOffset(DocumentTabViewModel document, out Vector offset)
    {
        // Page-size loading may already have migrated a legacy layout offset.
        offset = document.ScrollOffset;
        if (document.PendingReadingPosition is not { } position) return true;
        Size viewport = DocumentScroller.Viewport;
        var panel = PageItems.GetVisualDescendants().OfType<PdfVirtualizingPanel>().FirstOrDefault();
        if (panel is null || panel.Zoom != document.Zoom || viewport.Width <= 0 || viewport.Height <= 0)
            return false;

        int index = Math.Clamp(position.PageNumber - 1, 0, document.Pages.Count - 1);
        PdfPageViewModel page = document.Pages[index];
        double scale = DocumentTabViewModel.LayoutScale * document.Zoom;
        offset = new Vector(
            ReadingPageLeft(panel, page, document.Zoom, viewport.Width) +
                Math.Clamp(position.PageX, 0, page.PointWidth) * scale - viewport.Width * position.ViewportAnchorX,
            panel.Padding.Top + panel.ItemTopAt(index, document.Zoom) +
                Math.Clamp(position.PageY, 0, page.PointHeight) * scale - viewport.Height * position.ViewportAnchorY);
        return true;
    }

    private static double ReadingPageLeft(PdfVirtualizingPanel panel, PdfPageViewModel page, double zoom, double viewportWidth)
    {
        double contentWidth = Math.Max(viewportWidth - panel.Padding.Left - panel.Padding.Right, panel.MaxItemWidthAt(zoom));
        return panel.Padding.Left + PdfVirtualizingPanel.HorizontalItemOffset(contentWidth, PdfPageViewModel.PageWidthAt(page, zoom));
    }
}
