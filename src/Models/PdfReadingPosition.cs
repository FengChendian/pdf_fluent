namespace pdf_fluent.Models;

/// <summary>
/// A one-based page number and a point measured from that page's top-left,
/// in PDF points. Viewport anchors are fractions of the logical viewport,
/// independent of its size and monitor DPI. Zoom preserves the reading context.
/// </summary>
public sealed record PdfReadingPosition
{
    public int PageNumber { get; init; } = 1;
    public double PageX { get; init; }
    public double PageY { get; init; }
    public double Zoom { get; init; } = 1;
    public double ViewportAnchorX { get; init; } = 0.5;
    public double ViewportAnchorY { get; init; }

    internal bool IsValid => PageNumber > 0 &&
        double.IsFinite(PageX) && PageX >= 0 &&
        double.IsFinite(PageY) && PageY >= 0 &&
        double.IsFinite(Zoom) && Zoom > 0 &&
        double.IsFinite(ViewportAnchorX) && double.IsFinite(ViewportAnchorY);
}
