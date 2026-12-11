using System.Text;
using Avalonia.Media;
using PDFiumCore;
using pdf_fluent.Models;

namespace pdf_fluent.Services;

public partial class PDFiumService
{
    // Highlights use the existing editable collection, avoiding duplicate/stale sidebar entries.
    public IReadOnlyList<PdfAnnotation> GetPageAnnotations(string filePath, int pageNumber,
        CancellationToken cancellationToken = default)
    {
        lock (_pageLock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = fpdfview.FPDF_LoadPage(GetOrLoadDocument(filePath), pageNumber)
                ?? throw new InvalidOperationException("无法读取批注页面。");
            try
            {
                var result = new List<PdfAnnotation>();
                for (int i = 0; i < fpdf_annot.FPDFPageGetAnnotCount(page); i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var annotation = fpdf_annot.FPDFPageGetAnnot(page, i);
                    if (annotation is null) continue;
                    try
                    {
                        int subtype = fpdf_annot.FPDFAnnotGetSubtype(annotation);
                        // Exclude links, popups, widgets and highlights. Popups duplicate their parent note.
                        if (subtype is 0 or 2 or 9 or 16 or 20 or 21 or 22) continue;
                        using var rect = new FS_RECTF_();
                        if (fpdf_annot.FPDFAnnotGetRect(annotation, rect) == 0) continue;
                        uint r = 142, g = 146, b = 155, a = 255;
                        fpdf_annot.FPDFAnnotGetColor(annotation, FPDFANNOT_COLORTYPE.FPDFANNOT_COLORTYPE_Color,
                            ref r, ref g, ref b, ref a);
                        string kind = subtype switch
                        {
                            1 => "便笺", 3 => "文本批注", 4 => "直线", 5 => "矩形", 6 => "椭圆",
                            7 => "多边形", 8 => "折线", 10 => "下划线", 11 => "波浪线",
                            12 => "删除线", 13 => "图章", 14 => "插入标记", 15 => "手绘", 17 => "附件",
                            _ => "批注",
                        };
                        result.Add(new PdfAnnotation(pageNumber, kind, ReadAnnotationString(annotation, "Contents"),
                            ReadAnnotationString(annotation, "T"), new PdfRect(rect.Left, rect.Top, rect.Right, rect.Bottom),
                            Color.FromArgb((byte)a, (byte)r, (byte)g, (byte)b)));
                    }
                    finally { fpdf_annot.FPDFPageCloseAnnot(annotation); }
                }
                return result;
            }
            finally { fpdfview.FPDF_ClosePage(page); }
        }
    }

    private static string ReadAnnotationString(FpdfAnnotationT annotation, string key)
    {
        ushort first = 0;
        ulong bytes = fpdf_annot.FPDFAnnotGetStringValue(annotation, key, ref first, 0);
        if (bytes <= 2 || bytes > 2 * 1024 * 1024) return string.Empty;
        var buffer = new ushort[(int)((bytes + 1) / 2)];
        fpdf_annot.FPDFAnnotGetStringValue(annotation, key, ref buffer[0], bytes);
        return Encoding.Unicode.GetString(System.Runtime.InteropServices.MemoryMarshal.AsBytes(buffer.AsSpan()))
            .TrimEnd('\0');
    }

    private static void SetAnnotationString(FpdfAnnotationT annotation, string key, string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        ushort[] buffer = (value + '\0').Select(c => (ushort)c).ToArray();
        fpdf_annot.FPDFAnnotSetStringValue(annotation, key, ref buffer[0]);
    }
}
