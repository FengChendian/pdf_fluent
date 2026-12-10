using PDFiumCore;
using pdf_fluent.Models;

namespace pdf_fluent.Services;

public partial class PDFiumService
{
    private static TextExtractionCopy? CreateTextExtractionCopyIfNeeded(
        FpdfDocumentT source, FpdfPageT page, int pageIndex, CancellationToken cancellation)
    {
        if (FindMalformedActualTextSpans(page, cancellation).Count == 0) return null;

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
            foreach (MarkedTextSpan span in FindMalformedActualTextSpans(copiedPage, cancellation))
            {
                if (fpdf_edit.FPDFPageObjMarkRemoveParam(span.FirstObject, span.Mark, "ActualText") == 0)
                    throw new InvalidOperationException("无法恢复异常替代文本中的字符。");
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

    private static List<MarkedTextSpan> FindMalformedActualTextSpans(FpdfPageT page, CancellationToken cancellation)
    {
        var spans = new Dictionary<IntPtr, MarkedTextSpan>();
        int count = fpdf_edit.FPDFPageCountObjects(page);
        for (int index = 0; index < count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (FpdfPageobjectT textObject in EnumerateTextObjects(fpdf_edit.FPDFPageGetObject(page, index), 0))
            {
                float left = 0, bottom = 0, right = 0, top = 0;
                if (fpdf_edit.FPDFPageObjGetBounds(textObject, ref left, ref bottom, ref right, ref top) == 0 ||
                    right <= left || top <= bottom) continue;
                int markCount = fpdf_edit.FPDFPageObjCountMarks(textObject);
                for (int markIndex = 0; markIndex < markCount; markIndex++)
                {
                    var mark = fpdf_edit.FPDFPageObjGetMark(textObject, (ulong)markIndex);
                    if (mark is null || !HasSingleAsciiActualText(mark)) continue;
                    if (!spans.TryGetValue(mark.__Instance, out MarkedTextSpan? span))
                    {
                        span = new MarkedTextSpan(textObject, mark);
                        spans.Add(mark.__Instance, span);
                    }
                    span.Include(new PdfRect(left, top, right, bottom));
                }
            }
        }
        return spans.Values.Where(span => span.IsMalformed).ToList();
    }

    private static bool HasSingleAsciiActualText(FpdfPageobjectmarkT mark)
    {
        ushort first = 0;
        ulong bytes = 0;
        if (fpdf_edit.FPDFPageObjMarkGetParamStringValue(mark, "ActualText", ref first, 0, ref bytes) == 0 ||
            bytes != 4) return false;
        var buffer = new ushort[2];
        return fpdf_edit.FPDFPageObjMarkGetParamStringValue(mark, "ActualText", ref buffer[0], 4, ref bytes) != 0 &&
               char.IsAsciiLetterOrDigit((char)buffer[0]);
    }

    private static IEnumerable<FpdfPageobjectT> EnumerateTextObjects(FpdfPageobjectT? pageObject, int depth)
    {
        if (pageObject is null || depth > 16) yield break;
        const int textObjectType = 1;
        const int formObjectType = 5;
        int type = fpdf_edit.FPDFPageObjGetType(pageObject);
        if (type == textObjectType)
            yield return pageObject;
        else if (type == formObjectType)
        {
            int count = fpdf_edit.FPDFFormObjCountObjects(pageObject);
            for (int index = 0; index < count; index++)
            foreach (FpdfPageobjectT child in EnumerateTextObjects(
                         fpdf_edit.FPDFFormObjGetObject(pageObject, (ulong)index), depth + 1))
                yield return child;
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
