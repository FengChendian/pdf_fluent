using Avalonia;
using PDFiumCore;
using pdf_fluent.Models;

namespace pdf_fluent.Services;

public partial class PDFiumService
{
    private static TextExtractionCopy? CreateTextExtractionCopyIfNeeded(
        FpdfDocumentT source, FpdfPageT page, int pageIndex, CancellationToken cancellation,
        out Dictionary<IntPtr, ActualTextGeometry>? geometry)
    {
        if (InspectActualText(page, cancellation, out geometry).Count == 0) return null;

        // ActualText can deliberately replace ligatures or accessible text.
        // Recover only single ASCII replacements spanning several visible
        // lines. Work on a private one-page copy: rendering, saving annotations
        // and the source document must retain the original marked content.
        FpdfDocumentT document = fpdf_edit.FPDF_CreateNewDocument()
            ?? throw new InvalidOperationException("无法创建文本提取副本。");
        FpdfPageT? copiedPage = null;
        try
        {
            int index = pageIndex;
            if (fpdf_ppo.FPDF_ImportPagesByIndex(document, source, ref index, 1, 0) == 0)
                throw new InvalidOperationException("无法复制文本提取页面。");
            copiedPage = fpdfview.FPDF_LoadPage(document, 0)
                ?? throw new InvalidOperationException("无法加载文本提取副本。");
            // Object handles belong to the page used to load the text page.
            foreach (MarkedTextSpan span in InspectActualText(copiedPage, cancellation, out geometry))
            {
                if (fpdf_edit.FPDFPageObjMarkRemoveParam(span.FirstObject, span.Mark, "ActualText") == 0)
                    throw new InvalidOperationException("无法恢复异常替代文本中的字符。");
                geometry?.Remove(span.FirstObject.__Instance);
            }
            return new TextExtractionCopy(document, copiedPage);
        }
        catch
        {
            if (copiedPage is not null) fpdfview.FPDF_ClosePage(copiedPage);
            fpdfview.FPDF_CloseDocument(document);
            throw;
        }
    }

    private static List<MarkedTextSpan> InspectActualText(FpdfPageT page, CancellationToken cancellation,
        out Dictionary<IntPtr, ActualTextGeometry>? geometry)
    {
        Dictionary<IntPtr, ActualTextGeometry>? corrections = null;
        Dictionary<IntPtr, MarkedTextSpan>? spans = null;
        using var matrix = new FS_MATRIX_();
        int count = fpdf_edit.FPDFPageCountObjects(page);
        Matrix? identity = Matrix.Identity;
        for (int index = 0; index < count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            Visit(fpdf_edit.FPDFPageGetObject(page, index), identity, 0);
        }
        geometry = corrections;
        return spans?.Values.Where(span => span.IsMalformed).ToList() ?? [];

        // Copy each result before recursing so the whole walk can share one
        // native output buffer, including sibling forms with different matrices.
        Matrix? ReadMatrix(FpdfPageobjectT obj) =>
            fpdf_edit.FPDFPageObjGetMatrix(obj, matrix) != 0
                ? new Matrix(matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F)
                : null;

        void Visit(FpdfPageobjectT? obj, in Matrix? toPage, int depth)
        {
            if (obj is null || depth > 16) return;
            const int textObjectType = 1;
            const int formObjectType = 5;
            int type = fpdf_edit.FPDFPageObjGetType(obj);
            if (type == textObjectType)
            {
                int markCount = fpdf_edit.FPDFPageObjCountMarks(obj);
                if (markCount > 0) InspectMarks(obj, markCount, toPage);
            }
            else if (type == formObjectType)
            {
                // A missing parent transform invalidates the entire chain.
                Matrix? childToPage = ReadMatrix(obj) * toPage;
                int children = fpdf_edit.FPDFFormObjCountObjects(obj);
                for (int i = 0; i < children; i++)
                {
                    if ((i & 127) == 0) cancellation.ThrowIfCancellationRequested();
                    Visit(fpdf_edit.FPDFFormObjGetObject(obj, (ulong)i), childToPage, depth + 1);
                }
            }
        }

        void InspectMarks(FpdfPageobjectT obj, int markCount, in Matrix? toPage)
        {
            PdfRect bounds = default;
            for (int i = 0; i < markCount; i++)
            {
                var mark = fpdf_edit.FPDFPageObjGetMark(obj, (ulong)i);
                if (mark is null) continue;
                ushort first = 0;
                ulong bytes = 0;
                // Use key presence for geometry. PDFium can report just
                // the terminator (2 bytes) even for a real U+81EA mark.
                if (fpdf_edit.FPDFPageObjMarkGetParamStringValue(
                        mark, "ActualText", ref first, 0, ref bytes) == 0) continue;

                // Read geometry once, only after finding an ActualText mark.
                if (bounds == default)
                {
                    float left = 0, bottom = 0, right = 0, top = 0;
                    if (fpdf_edit.FPDFPageObjGetBounds(obj, ref left, ref bottom, ref right, ref top) == 0 ||
                        right <= left || top <= bottom) return;
                    bounds = new PdfRect(left, top, right, bottom);
                    if (toPage is { IsIdentity: false } transform && ReadMatrix(obj) is { } local)
                        (corrections ??= new())[obj.__Instance] =
                            new ActualTextGeometry(bounds, local.Transform(default(Point)), transform);
                }
                if (bytes != 4 || !HasSingleAsciiActualText(mark)) continue;
                spans ??= new();
                if (!spans.TryGetValue(mark.__Instance, out MarkedTextSpan? span))
                {
                    span = new MarkedTextSpan(obj, mark);
                    spans.Add(mark.__Instance, span);
                }
                span.Include(bounds);
            }
        }
    }

    private static bool HasSingleAsciiActualText(FpdfPageobjectmarkT mark)
    {
        ulong bytes = 0;
        Span<ushort> buffer = stackalloc ushort[2];
        return fpdf_edit.FPDFPageObjMarkGetParamStringValue(mark, "ActualText", ref buffer[0], 4, ref bytes) != 0 &&
               char.IsAsciiLetterOrDigit((char)buffer[0]);
    }

    // PDFium's ProcessMarkedContent splits the text object's local rectangle
    // horizontally for ActualText, but omits the enclosing Form transforms
    // on both the resulting boxes and the origin. Ordinary glyphs already
    // use page space. Only correct boxes that still match the local slices.
    private readonly record struct ActualTextGeometry(PdfRect Local, Point Origin, Matrix ToPage)
    {
        public bool IsLocalSlice(PdfRect box, double x, double y) =>
            Math.Abs(x - Origin.X) < 0.001 && Math.Abs(y - Origin.Y) < 0.001 &&
            Math.Abs(box.T - Local.T) < 0.001 && Math.Abs(box.B - Local.B) < 0.001 &&
            box.L >= Local.L - 0.001 && box.R <= Local.R + 0.001;

        public PdfRect Transform(PdfRect box)
        {
            Rect result = new Rect(box.L, box.B, box.Width, box.Height).TransformToAABB(ToPage);
            return new PdfRect(result.Left, result.Bottom, result.Right, result.Top);
        }
    }

    private sealed class MarkedTextSpan(FpdfPageobjectT firstObject, FpdfPageobjectmarkT mark)
    {
        public FpdfPageobjectT FirstObject { get; } = firstObject;
        public FpdfPageobjectmarkT Mark { get; } = mark;
        private PdfRect _bounds;
        private double _maxHeight;
        private double _maxWidth;
        private int _count;

        public void Include(PdfRect bounds)
        {
            _bounds = _count++ == 0 ? bounds : _bounds.Union(bounds);
            _maxHeight = Math.Max(_maxHeight, bounds.Height);
            _maxWidth = Math.Max(_maxWidth, bounds.Width);
        }

        public bool IsMalformed => _count > 1 && _bounds.Height > _maxHeight * 2 && _maxWidth > _maxHeight * 3;
    }

    private sealed class TextExtractionCopy(FpdfDocumentT document, FpdfPageT page) : IDisposable
    {
        public FpdfPageT Page { get; } = page;

        public void Dispose()
        {
            fpdfview.FPDF_ClosePage(Page);
            fpdfview.FPDF_CloseDocument(document);
        }
    }
}
