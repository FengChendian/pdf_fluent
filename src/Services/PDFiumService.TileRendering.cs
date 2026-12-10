using PDFiumCore;

namespace pdf_fluent.Services;

public partial class PDFiumService
{
    // A single render page reuses PDFium's parsing/image cache across tiles.
    // Keep this separate from text-page caching, so tiled rendering does not
    // populate image caches in all eight retained text pages. Guarded by _pageLock.
    private TileRenderPage? _tileRenderPage;
    internal int NativeTilePageLoadCount { get; private set; }
    internal int CachedNativeTilePageCount { get { lock (_pageLock) return _tileRenderPage is null ? 0 : 1; } }

    private TileRenderPage GetTileRenderPage(string filePath, int pageNumber, FpdfDocumentT document)
    {
        if (_tileRenderPage is { } cached && cached.FilePath == filePath && cached.PageNumber == pageNumber)
            return cached;
        ReleaseTileRenderPage();
        var page = fpdfview.FPDF_LoadPage(document, pageNumber)
            ?? throw new InvalidOperationException($"无法加载 PDF 第 {pageNumber + 1} 页。");
        try
        {
            HideHighlightAnnotations(page);
            _tileRenderPage = new TileRenderPage(filePath, pageNumber, page,
                fpdf_edit.FPDFPageHasTransparency(page) != 0);
            NativeTilePageLoadCount++;
            return _tileRenderPage;
        }
        catch { fpdfview.FPDF_ClosePage(page); throw; }
    }

    private void ReleaseTileRenderPage()
    {
        if (_tileRenderPage is not { } cached) return;
        _tileRenderPage = null;
        fpdfview.FPDF_ClosePage(cached.Page);
    }

    private sealed record TileRenderPage(string FilePath, int PageNumber, FpdfPageT Page, bool HasTransparency);
}
