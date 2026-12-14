using Avalonia;
using pdf_fluent.Models;

namespace pdf_fluent.ViewModels;

public sealed partial class DocumentTabViewModel
{
    internal const long TilingThresholdBytes = 32L * 1024 * 1024;
    internal const int PreviewEdgePixels = 1024;
    private readonly Dictionary<PdfPageViewModel, Rect> _tileViewports = new();
    private readonly Dictionary<PdfTileKey, PdfPageTile> _tileCache = new();
    private readonly LinkedList<PdfTileKey> _tileLru = new();
    private readonly Dictionary<PdfTileKey, LinkedListNode<PdfTileKey>> _tileNodes = new();
    private readonly Dictionary<PdfTileKey, TileRenderRequest> _tileRequests = new();
    private readonly LinkedList<TileRenderRequest> _visibleTileQueue = new();
    private readonly LinkedList<TileRenderRequest> _prefetchTileQueue = new();
    private readonly HashSet<PdfTileKey> _wantedTiles = new();
    private readonly HashSet<PdfTileKey> _visibleTiles = new();
    private readonly HashSet<PdfTileKey> _failedTiles = new();
    private long _tileBytes;

    internal long CachedTileBytes => _tileBytes;
    internal long TotalCachedBitmapBytes => _cacheBytes + _tileBytes;
    internal int PendingTileCount => _tileRequests.Count;
    internal IReadOnlyCollection<PdfPageTile> CachedTiles => _tileCache.Values;

    private double FullRenderScale(PdfPageViewModel page) => Math.Min(
        Math.Min(MaxRenderScale, LayoutScale * _renderZoom * _renderScaling),
        (int.MaxValue - PdfTileKey.Edge - 1d) / Math.Max(page.PointWidth, page.PointHeight));

    private PixelSize TilePagePixels(PdfPageViewModel page) =>
        PdfPageGeometry.GetPixelSize(page.PointWidth, page.PointHeight, FullRenderScale(page));

    private bool NeedsTiling(PdfPageViewModel page)
    {
        PixelSize size = TilePagePixels(page);
        return size.Width > MaxBitmapEdgePixels || size.Height > MaxBitmapEdgePixels ||
               (double)size.Width * size.Height * 4 > TilingThresholdBytes;
    }

    /// <summary>Viewports are in page-local PDF points, independent of zoom and monitor DPI.</summary>
    internal void SyncTileViewports(IReadOnlyDictionary<PdfPageViewModel, Rect> viewports)
    {
        if (_disposed) return;
        _tileViewports.Clear();
        foreach (var (page, rect) in viewports)
            if (_realizedPages.Contains(page) && rect.Width > 0 && rect.Height > 0)
                _tileViewports[page] = rect;
        ReconcileTiles();
        TrimCache();
    }

    private void ReconcileTiles()
    {
        if (_disposed || _renderingSuspended) return;
        // Keep page-local viewports for a later DPI change, but avoid building
        // tile queues and computing a halo budget for ordinary whole pages.
        if (_wantedTiles.Count == 0 && !_tileViewports.Keys.Any(NeedsTiling)) return;
        var visible = new HashSet<PdfTileKey>();
        var halo = new Dictionary<PdfTileKey, int>();
        foreach (var (page, viewport) in _tileViewports)
        {
            if (!_realizedPages.Contains(page) || !NeedsTiling(page)) continue;
            Rect clip = viewport.Intersect(new Rect(0, 0, page.PointWidth, page.PointHeight));
            if (clip.Width <= 0 || clip.Height <= 0) continue;
            PixelSize pixels = TilePagePixels(page);
            int firstX = Math.Clamp((int)Math.Floor(clip.X * pixels.Width / page.PointWidth) / PdfTileKey.Edge,
                0, (pixels.Width - 1) / PdfTileKey.Edge);
            int lastX = Math.Clamp((int)(Math.Ceiling(clip.Right * pixels.Width / page.PointWidth) - 1) / PdfTileKey.Edge,
                firstX, (pixels.Width - 1) / PdfTileKey.Edge);
            int firstY = Math.Clamp((int)Math.Floor(clip.Y * pixels.Height / page.PointHeight) / PdfTileKey.Edge,
                0, (pixels.Height - 1) / PdfTileKey.Edge);
            int lastY = Math.Clamp((int)(Math.Ceiling(clip.Bottom * pixels.Height / page.PointHeight) - 1) / PdfTileKey.Edge,
                firstY, (pixels.Height - 1) / PdfTileKey.Edge);
            for (int y = Math.Max(0, firstY - 1); y <= Math.Min((pixels.Height - 1) / PdfTileKey.Edge, lastY + 1); y++)
            for (int x = Math.Max(0, firstX - 1); x <= Math.Min((pixels.Width - 1) / PdfTileKey.Edge, lastX + 1); x++)
            {
                var key = new PdfTileKey(page.PageIndex, pixels, x, y);
                int distance = Math.Max(firstX - x, Math.Max(0, x - lastX)) +
                               Math.Max(firstY - y, Math.Max(0, y - lastY));
                if (distance == 0) visible.Add(key);
                else halo[key] = distance;
            }
        }

        _wantedTiles.Clear();
        _wantedTiles.UnionWith(visible);
        _visibleTiles.Clear();
        _visibleTiles.UnionWith(visible);
        // Reserve room for realized overview/full-page images and all visible
        // tiles before admitting the optional halo. Cached cold entries can be
        // evicted, but visible work must never be evicted and rendered in a loop.
        long reserved = visible.Sum(key => key.RequiredBytes);
        foreach (PdfPageViewModel page in _realizedPages)
        {
            PixelSize size = PdfPageGeometry.GetPixelSize(page.PointWidth, page.PointHeight, ComputeRenderScale(page));
            reserved += Math.Max(page.Image is null ? 0 : GetImageBytes(page), (long)size.Width * size.Height * 4);
        }
        foreach (var (key, _) in halo.OrderBy(pair => pair.Value).ThenBy(pair => _scrollDirection * pair.Key.Row))
        {
            if (visible.Contains(key) || reserved + key.RequiredBytes > MaxBitmapCacheBytes) continue;
            _wantedTiles.Add(key);
            reserved += key.RequiredBytes;
        }

        _failedTiles.IntersectWith(_wantedTiles);
        foreach (TileRenderRequest request in _tileRequests.Values.ToArray())
            if (!_wantedTiles.Contains(request.Key)) RemoveTileRequest(request);
        foreach (PdfTileKey key in _wantedTiles)
        {
            if (_tileCache.ContainsKey(key)) TouchTile(key);
            else EnqueueTile(key, visible.Contains(key));
        }
        foreach (PdfPageViewModel page in _realizedPages) RefreshPageTiles(page);
    }

    private void RefreshPageTiles(PdfPageViewModel page)
    {
        bool tiled = NeedsTiling(page);
        PixelSize pixels = tiled ? TilePagePixels(page) : default;
        // Prefetch stays CPU-side until exposed. Publishing halo tiles would
        // needlessly invalidate the page and upload offscreen textures.
        PdfPageTile[] tiles = tiled ? _visibleTiles
            .Where(key => key.PageIndex == page.PageIndex && key.PagePixels == pixels && _tileCache.ContainsKey(key))
            .OrderBy(key => key.Row).ThenBy(key => key.Column).Select(key => _tileCache[key]).ToArray() : [];
        page.SetTiles(tiled, pixels, tiles);
    }

    private void EnqueueTile(PdfTileKey key, bool visible)
    {
        if (_failedTiles.Contains(key)) return;
        if (_tileRequests.TryGetValue(key, out TileRenderRequest? existing))
        {
            if (existing.State == RenderRequestState.Queued && existing.IsVisible != visible)
            {
                existing.Node?.List?.Remove(existing.Node);
                existing.IsVisible = visible;
                existing.Node = (visible ? _visibleTileQueue : _prefetchTileQueue).AddLast(existing);
            }
            return;
        }
        var request = new TileRenderRequest(key, _renderVersion, visible);
        _tileRequests[key] = request;
        request.Node = (visible ? _visibleTileQueue : _prefetchTileQueue).AddLast(request);
        // Keep tracking the current viewport and reusing cached tiles, but
        // don't spend the preview budget on new full-resolution tiles.
        if (!IsScrollPreviewActive) _renderSignal.Release();
    }

    private bool TryDequeueTile(bool visible, out TileRenderRequest request)
    {
        var queue = visible ? _visibleTileQueue : _prefetchTileQueue;
        if (IsScrollPreviewActive || queue.First is not { } node) { request = null!; return false; }
        queue.RemoveFirst();
        request = node.Value;
        request.Node = null;
        request.State = RenderRequestState.Rendering;
        return true;
    }

    private bool CanAcceptTile(TileRenderRequest request) => !_disposed && !_renderingSuspended &&
        !request.IsCanceled && request.Version == _renderVersion && _wantedTiles.Contains(request.Key) &&
        _realizedPages.Contains(Pages[request.Key.PageIndex]) &&
        _tileRequests.TryGetValue(request.Key, out TileRenderRequest? current) && ReferenceEquals(current, request);

    private async Task RenderTileAsync(TileRenderRequest request)
    {
        try
        {
            var bitmap = await Task.Run(() => _pdfService.RenderPageRegionToWriteableBitmap(
                FilePath, request.Key.PageIndex, request.Key.PagePixels, request.Key.RenderBounds, request.Token), request.Token);
            if (!CanAcceptTile(request)) { bitmap.Dispose(); return; }
            if (bitmap.PixelSize != request.Key.RenderBounds.Size)
            {
                bitmap.Dispose();
                throw new InvalidOperationException("PDF 瓦片像素尺寸与请求不符。");
            }
            RemoveTile(request.Key);
            var tile = new PdfPageTile(request.Key, bitmap);
            _tileCache[request.Key] = tile;
            _tileBytes += tile.Bytes;
            _tileNodes[request.Key] = _tileLru.AddFirst(request.Key);
            RefreshPageTiles(Pages[request.Key.PageIndex]);
            TrimCache();
        }
        catch (OperationCanceledException) when (request.IsCanceled) { }
        catch (Exception ex)
        {
            if (CanAcceptTile(request))
            {
                _failedTiles.Add(request.Key);
                PdfPageViewModel page = Pages[request.Key.PageIndex];
                if (page.Image is null && page.Tiles.Count == 0) page.ErrorMessage = ex.Message;
            }
        }
        finally
        {
            if (_tileRequests.TryGetValue(request.Key, out TileRenderRequest? current) && ReferenceEquals(current, request))
                _tileRequests.Remove(request.Key);
            request.Dispose();
        }
    }

    private void RemoveTileRequest(TileRenderRequest request)
    {
        request.Node?.List?.Remove(request.Node);
        _tileRequests.Remove(request.Key);
        request.Cancel();
        if (request.State == RenderRequestState.Queued) request.Dispose();
    }

    private void CancelTileRenders()
    {
        foreach (TileRenderRequest request in _tileRequests.Values.ToArray()) RemoveTileRequest(request);
        _failedTiles.Clear();
    }

    private void TouchTile(PdfTileKey key)
    {
        if (!_tileNodes.TryGetValue(key, out var node)) return;
        _tileLru.Remove(node);
        _tileLru.AddFirst(node);
    }

    private bool TrimOneTile()
    {
        var node = _tileLru.Last;
        while (node is not null && _wantedTiles.Contains(node.Value)) node = node.Previous;
        if (node is null) return false;
        RemoveTile(node.Value);
        return true;
    }

    private void RemoveTile(PdfTileKey key)
    {
        if (!_tileCache.Remove(key, out PdfPageTile? tile)) return;
        if (_tileNodes.Remove(key, out var node)) _tileLru.Remove(node);
        _tileBytes -= tile.Bytes; // Bytes recorded on insertion, never read from a replacement bitmap.
        RefreshPageTiles(Pages[key.PageIndex]); // Drop draw-list references before disposing the image.
        tile.Image.Dispose();
    }

    private void ClearTileCache()
    {
        foreach (PdfPageViewModel page in Pages) page.SetTiles(false, default, []);
        foreach (PdfPageTile tile in _tileCache.Values) tile.Image.Dispose();
        _tileCache.Clear();
        _tileNodes.Clear();
        _tileLru.Clear();
        _tileBytes = 0;
    }

    private sealed class TileRenderRequest(PdfTileKey key, int version, bool visible) : IDisposable
    {
        private readonly CancellationTokenSource _cancellation = new();
        public PdfTileKey Key { get; } = key;
        public int Version { get; } = version;
        public bool IsVisible { get; set; } = visible;
        public RenderRequestState State { get; set; }
        public LinkedListNode<TileRenderRequest>? Node { get; set; }
        public CancellationToken Token => _cancellation.Token;
        public bool IsCanceled => _cancellation.IsCancellationRequested;
        public void Cancel() => _cancellation.Cancel();
        public void Dispose() => _cancellation.Dispose();
    }
}
