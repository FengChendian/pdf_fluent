using Avalonia.Media;

namespace pdf_fluent.Models;

public sealed class PdfHighlight(int pageIndex, IReadOnlyList<PdfRect> rects, Color color,
    string contents = "", string author = "")
{
    public int PageIndex { get; } = pageIndex;
    public IReadOnlyList<PdfRect> Rects { get; } = rects;
    public Color Color { get; } = color;
    public byte Alpha => Color.A;
    public string Contents { get; } = contents;
    public string Author { get; } = author;
}
