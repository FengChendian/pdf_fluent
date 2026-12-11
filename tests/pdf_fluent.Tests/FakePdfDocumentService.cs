using pdf_fluent.Models;
using pdf_fluent.Services;

namespace pdf_fluent.Tests;

internal sealed class FakePdfDocumentService : IPdfDocumentService, IDisposable
{
    private readonly ManualResetEventSlim _renderGate = new(false);
    private readonly ManualResetEventSlim _textGate = new(true);
    private readonly TaskCompletionSource _renderStarted = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _textLoadStarted = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<int> _renderedPages = new();
    private readonly List<float> _renderScales = new();
    private readonly List<Avalonia.PixelSize> _renderPixelSizes = new();
    private readonly List<int> _textPages = new();
    private readonly List<int> _linkPages = new();
    private readonly ManualResetEventSlim _linkGate = new(true);
    private readonly TaskCompletionSource _linkLoadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _linkCancellationCount;
    public Task LinkLoadStarted => _linkLoadStarted.Task;
    public int LinkCancellationCount => Volatile.Read(ref _linkCancellationCount);
    public Exception? LinkLoadError { get; set; }
    public Dictionary<int, PdfLinkPage> LinkPages { get; } = new();
    public int[] RequestedLinkPages { get { lock (_linkPages) return _linkPages.ToArray(); } }

    public PdfLinkPage GetPageLinks(string filePath, int pageNumber, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_linkPages) _linkPages.Add(pageNumber);
        _linkLoadStarted.TrySetResult();
        try { _linkGate.Wait(cancellationToken); }
        catch (OperationCanceledException) { Interlocked.Increment(ref _linkCancellationCount); throw; }
        if (LinkLoadError is { } error) throw error;
        return LinkPages.GetValueOrDefault(pageNumber) ?? new PdfLinkPage(
            pageNumber, new PdfRect(0, 800 + pageNumber % 3 * 100, 600, 0), []);
    }
    private int _textLoadCancellationCount;
    private readonly bool _scaleRenderSize;
    private readonly bool _useRequestedPixelSize;
    private readonly int _pageCount;
    private readonly int _renderWidth;
    private readonly int _renderHeight;

    public FakePdfDocumentService(
        int pageCount,
        int renderWidth = 1,
        int renderHeight = 1,
        bool scaleRenderSize = false,
        bool useRequestedPixelSize = false)
    {
        _pageCount = pageCount;
        _renderWidth = renderWidth;
        _renderHeight = renderHeight;
        _scaleRenderSize = scaleRenderSize;
        _useRequestedPixelSize = useRequestedPixelSize;
    }

    public Task RenderStarted => _renderStarted.Task;
    public int RenderCallCount
    {
        get
        {
            lock (_renderedPages) return _renderedPages.Count;
        }
    }

    public int[] RenderedPages
    {
        get
        {
            lock (_renderedPages) return _renderedPages.ToArray();
        }
    }

    /// <summary>Render scales (device pixels per PDF point) of every render call.</summary>
    public float[] RenderScales
    {
        get
        {
            lock (_renderedPages) return _renderScales.ToArray();
        }
    }

    public Avalonia.PixelSize[] RenderPixelSizes
    {
        get { lock (_renderedPages) return _renderPixelSizes.ToArray(); }
    }

    public int[] TextPages
    {
        get
        {
            lock (_textPages) return _textPages.ToArray();
        }
    }

    public Task TextLoadStarted => _textLoadStarted.Task;
    public Action<int>? BeforeTextLoad { get; set; }
    public int TextLoadCancellationCount => Volatile.Read(ref _textLoadCancellationCount);

    public (double Width, double Height)[] GetPageSizes(string filePath) =>
        PageSizes ?? Enumerable.Range(0, _pageCount)
            .Select(index => ((double)600, (double)(800 + index % 3 * 100)))
            .ToArray();

    public List<TocItem> Bookmarks { get; set; } = [];
    public (double Width, double Height)[]? PageSizes { get; set; }

    public List<TocItem> GetBookmarks(string filePath) => Bookmarks;

    private readonly List<(int Page, Avalonia.PixelSize Grid, Avalonia.PixelRect Region)> _tileCalls = new();
    public (int Page, Avalonia.PixelSize Grid, Avalonia.PixelRect Region)[] TileCalls
    {
        get { lock (_tileCalls) return _tileCalls.ToArray(); }
    }
    public Func<int, Avalonia.PixelSize, Avalonia.PixelRect, CancellationToken, Avalonia.Media.Imaging.WriteableBitmap>? TileRenderer { get; set; }

    public Avalonia.Media.Imaging.WriteableBitmap RenderPageRegionToWriteableBitmap(string filePath, int pageNumber,
        Avalonia.PixelSize pagePixelSize, Avalonia.PixelRect region, CancellationToken cancellationToken = default)
    {
        lock (_tileCalls) _tileCalls.Add((pageNumber, pagePixelSize, region));
        if (TileRenderer is { } render) return render(pageNumber, pagePixelSize, region, cancellationToken);
        _renderGate.Wait(cancellationToken);
        return new Avalonia.Media.Imaging.WriteableBitmap(region.Size, new Avalonia.Vector(96, 96),
            Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
    }

    public Avalonia.Media.Imaging.WriteableBitmap RenderPageToWriteableBitmap(
        string filePath,
        int pageNumber = 0,
        float scale = 1f,
        CancellationToken cancellationToken = default,
        Avalonia.PixelSize? targetPixelSize = null)
    {
        lock (_renderedPages)
        {
            _renderedPages.Add(pageNumber);
            _renderScales.Add(scale);
        }
        _renderStarted.TrySetResult();
        _renderGate.Wait(cancellationToken);

        // Real PDFium bitmaps grow with the render scale; tests that model the
        // bitmap cache budget enable this so a re-render at a higher zoom
        // produces a bigger bitmap instead of the same fixed-size one.
        int width = _scaleRenderSize ? Math.Max(1, (int)Math.Round(_renderWidth * scale)) : _renderWidth;
        int height = _scaleRenderSize ? Math.Max(1, (int)Math.Round(_renderHeight * scale)) : _renderHeight;
        if (_useRequestedPixelSize && targetPixelSize is { } requested)
        {
            width = requested.Width;
            height = requested.Height;
        }
        lock (_renderedPages) _renderPixelSizes.Add(new Avalonia.PixelSize(width, height));
        return new Avalonia.Media.Imaging.WriteableBitmap(
            new Avalonia.PixelSize(width, height),
            new Avalonia.Vector(96, 96),
            Avalonia.Platform.PixelFormat.Bgra8888,
            Avalonia.Platform.AlphaFormat.Premul);
    }

    public PdfTextPage GetPageText(
        string filePath,
        int pageNumber,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_textPages) _textPages.Add(pageNumber);
        BeforeTextLoad?.Invoke(pageNumber);
        _textLoadStarted.TrySetResult();
        try
        {
            _textGate.Wait(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _textLoadCancellationCount);
            throw;
        }
        double height = 800 + pageNumber % 3 * 100;
        const string text = "PDF text";
        PdfTextCharacter[] characters = text.Select((character, index) => new PdfTextCharacter(
            index,
            character,
            new PdfRect(20 + index * 10, 750, 30 + index * 10, 738),
            new PdfRect(19 + index * 10, 751, 31 + index * 10, 737))).ToArray();
        return new PdfTextPage(
            pageNumber,
            new PdfRect(0, height, 600, 0),
            characters);
    }

    public List<PdfHighlight> InitialHighlights { get; } = [];
    public Dictionary<int, IReadOnlyList<PdfAnnotation>> AnnotationPages { get; } = [];
    private readonly List<int> _requestedAnnotationPages = [];
    public int[] RequestedAnnotationPages { get { lock (_requestedAnnotationPages) return _requestedAnnotationPages.ToArray(); } }
    public Func<int, CancellationToken, IReadOnlyList<PdfAnnotation>>? AnnotationLoader { get; set; }

    public IReadOnlyList<PdfAnnotation> GetPageAnnotations(string filePath, int pageNumber,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_requestedAnnotationPages) _requestedAnnotationPages.Add(pageNumber);
        return AnnotationLoader?.Invoke(pageNumber, cancellationToken) ?? AnnotationPages.GetValueOrDefault(pageNumber) ?? [];
    }
    public int SaveCallCount { get; private set; }
    public Action? BeforeSaveHighlights { get; set; }
    public List<int> LoadedHighlightPages { get; } = [];
    public IReadOnlySet<int>? LastModifiedHighlightPages { get; private set; }

    public List<PdfHighlight> LoadHighlights(string filePath, int pageNumber)
    {
        LoadedHighlightPages.Add(pageNumber);
        return InitialHighlights.Where(highlight => highlight.PageIndex == pageNumber).ToList();
    }

    public void SaveHighlightsToTemp(
        string filePath,
        IReadOnlyList<PdfHighlight> highlights,
        string tempPath,
        IReadOnlySet<int> modifiedPages)
    {
        SaveCallCount++;
        BeforeSaveHighlights?.Invoke();
        LastModifiedHighlightPages = modifiedPages;
        File.WriteAllBytes(tempPath, []);
    }

    public void ReleaseDocument(string filePath)
    {
    }

    public void BlockRenders() => _renderGate.Reset();
    public void AllowRenders() => _renderGate.Set();
    public void BlockTextLoads() => _textGate.Reset();
    public void AllowTextLoads() => _textGate.Set();
    public void BlockLinkLoads() => _linkGate.Reset();
    public void AllowLinkLoads() => _linkGate.Set();

    public void Dispose()
    {
        _renderGate.Set();
        _textGate.Set();
        _linkGate.Set();
        _renderGate.Dispose();
        _textGate.Dispose();
        _linkGate.Dispose();
    }
}
