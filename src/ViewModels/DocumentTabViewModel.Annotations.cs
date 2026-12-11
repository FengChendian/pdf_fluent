using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using pdf_fluent.Models;

namespace pdf_fluent.ViewModels;

public sealed partial class DocumentTabViewModel
{
    private readonly Dictionary<int, IReadOnlyList<PdfAnnotation>> _annotationPages = [];
    private CancellationTokenSource? _annotationCancellation;
    private bool _readerToolsActive = true;
    public ObservableCollection<PdfAnnotation> Annotations { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOutlinePaneSelected))]
    private bool _isAnnotationsPaneSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AnnotationStatus))]
    private bool _isLoadingAnnotations;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AnnotationStatus))]
    private string? _annotationError;

    public bool IsOutlinePaneSelected => !IsAnnotationsPaneSelected;
    public string AnnotationStatus => AnnotationError ?? (IsLoadingAnnotations
        ? $"正在读取批注… {_annotationPages.Count} / {PageCount} 页"
        : Annotations.Count == 0 ? "此文档暂无批注" : $"共 {Annotations.Count} 条批注");

    partial void OnIsAnnotationsPaneSelectedChanged(bool value) => UpdateAnnotationScanning();
    partial void OnIsTableOfContentsOpenChanged(bool value) => UpdateAnnotationScanning();

    private void UpdateAnnotationScanning()
    {
        _annotationCancellation?.Cancel();
        _annotationCancellation = null;
        IsLoadingAnnotations = false;
        if (_disposed || !_readerToolsActive || !IsAnnotationsPaneSelected || !IsTableOfContentsOpen) return;
        _annotationCancellation = new CancellationTokenSource();
        _ = ScanAnnotationsAsync(Math.Clamp(CurrentPage - 1, 0, Math.Max(0, PageCount - 1)), _annotationCancellation);
    }

    internal void SetReaderToolsActive(bool active)
    {
        if (_readerToolsActive == active) return;
        _readerToolsActive = active;
        UpdateAnnotationScanning();
        if (!active)
        {
            PauseSearch();
        }
        else if (IsSearchPanelVisible) ResumeSearch();
    }

    internal static IEnumerable<int> AnnotationScanOrder(int currentPageIndex, int pageCount)
    {
        for (int distance = 0; distance < pageCount; distance++)
        {
            int before = currentPageIndex - distance, after = currentPageIndex + distance;
            if (before >= 0) yield return before;
            if (distance > 0 && after < pageCount) yield return after;
        }
    }

    private async Task ScanAnnotationsAsync(int start, CancellationTokenSource cancellation)
    {
        CancellationToken cancellationToken = cancellation.Token;
        IsLoadingAnnotations = true;
        AnnotationError = null;
        try
        {
            foreach (int pageIndex in AnnotationScanOrder(start, PageCount))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_annotationPages.ContainsKey(pageIndex)) continue;
                PdfPageViewModel page = Pages[pageIndex];
                IReadOnlyList<PdfAnnotation> notes = await Task.Run(() =>
                    _pdfService.GetPageAnnotations(FilePath, pageIndex, cancellationToken), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                await EnsurePageHighlightsAsync(pageIndex).WaitAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsCurrentPage(page)) return;
                // Only annotation-bearing pages need text extraction for highlighted quotations.
                if (GetHighlights(pageIndex).Count > 0) await GetTextPageAsync(pageIndex).WaitAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsCurrentPage(page)) return;
                _annotationPages[pageIndex] = notes;
                RefreshAnnotationPage(pageIndex);
                OnPropertyChanged(nameof(AnnotationStatus));
                // Return to the dispatcher between pages even with cached native results.
                await Task.Delay(1, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            AnnotationError = $"批注读取中断：{ex.Message}";
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested) IsLoadingAnnotations = false;
            if (ReferenceEquals(_annotationCancellation, cancellation)) _annotationCancellation = null;
            cancellation.Dispose();
        }
    }

    private void RefreshAnnotationPage(int pageIndex)
    {
        if (!_annotationPages.TryGetValue(pageIndex, out var notes)) return;
        foreach (var entry in Annotations.Where(a => a.PageIndex == pageIndex).ToArray()) Annotations.Remove(entry);
        var entries = notes.Concat(GetHighlights(pageIndex).Select(highlight =>
        {
            PdfTextPage? text = GetLoadedText(pageIndex);
            string quote = text is null ? string.Empty : string.Concat(text.Characters
                .Where(c => highlight.Rects.Any(r => r.Contains(c.LooseBounds.CenterX, c.LooseBounds.CenterY)))
                .Select(c => text.GetText(c.Index, 1))).Trim();
            string contents = string.IsNullOrWhiteSpace(highlight.Contents) ? quote : highlight.Contents;
            return new PdfAnnotation(pageIndex, "高亮", contents, highlight.Author,
                highlight.Rects[0], highlight.Color, highlight);
        })).OrderByDescending(a => a.Bounds.T).ToArray();
        int insertion = 0;
        while (insertion < Annotations.Count && Annotations[insertion].PageIndex < pageIndex) insertion++;
        foreach (var entry in entries) Annotations.Insert(insertion++, entry);
        OnPropertyChanged(nameof(AnnotationStatus));
    }

    private void ResetAnnotations()
    {
        _annotationCancellation?.Cancel();
        _annotationCancellation = null;
        _annotationPages.Clear();
        Annotations.Clear();
        IsLoadingAnnotations = false;
        AnnotationError = null;
    }
}
