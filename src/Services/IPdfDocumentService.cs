using Avalonia.Media.Imaging;
using pdf_fluent.Models;

namespace pdf_fluent.Services;

public interface IPdfDocumentService
{
    (double Width, double Height)[] GetPageSizes(string filePath);

    List<TocItem> GetBookmarks(string filePath);

    /// <summary>Loads link metadata independently of managed character extraction.</summary>
    PdfLinkPage GetPageLinks(string filePath, int pageNumber, CancellationToken cancellationToken = default);

    PdfTextPage GetPageText(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Renders to the requested physical pixel size when supplied. The caller
    /// computes it before converting scale to float so layout and rendering
    /// share the same integer dimensions.
    /// </summary>
    WriteableBitmap RenderPageToWriteableBitmap(
        string filePath,
        int pageNumber = 0,
        float scale = 1f,
        CancellationToken cancellationToken = default,
        Avalonia.PixelSize? targetPixelSize = null);

    /// <summary>Renders only a region of a virtual full-page pixel grid, directly into a region-sized bitmap.</summary>
    WriteableBitmap RenderPageRegionToWriteableBitmap(string filePath, int pageNumber,
        Avalonia.PixelSize pagePixelSize, Avalonia.PixelRect region, CancellationToken cancellationToken = default);

    List<PdfHighlight> LoadHighlights(string filePath, int pageNumber);

    IReadOnlyList<PdfAnnotation> GetPageAnnotations(string filePath, int pageNumber,
        CancellationToken cancellationToken = default);

    void SaveHighlightsToTemp(
        string filePath,
        IReadOnlyList<PdfHighlight> highlights,
        string tempPath,
        IReadOnlySet<int> modifiedPages);

    void ReleaseDocument(string filePath);
}
