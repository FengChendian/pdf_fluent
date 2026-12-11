using Avalonia.Media;

namespace pdf_fluent.Models;

/// <summary>One navigable annotation. Highlight refers to the live editable object when applicable.</summary>
public sealed record PdfAnnotation(int PageIndex, string Kind, string Contents, string Author,
    PdfRect Bounds, Color Color, PdfHighlight? Highlight = null)
{
    public int PageNumber => PageIndex + 1;
    public string PageLabel => $"第 {PageNumber} 页 · {Kind}";
    public string DisplayText => string.IsNullOrWhiteSpace(Contents) ? Kind : Contents;
    public IBrush ColorBrush => new SolidColorBrush(Color.FromRgb(Color.R, Color.G, Color.B));
}
