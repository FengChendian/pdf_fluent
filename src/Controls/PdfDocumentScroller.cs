using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using pdf_fluent.ViewModels;

namespace pdf_fluent.Controls;

/// <summary>Distinguishes continuous scrolling from explicit navigation and zoom anchoring.</summary>
public sealed class PdfDocumentScroller : ScrollViewer
{
    private Vector? _navigationOffset;

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    internal void NavigateTo(Vector target)
    {
        if (DataContext is DocumentTabViewModel document) document.EndScrollPreview();
        Vector previous = Offset;
        Offset = target;
        // ScrollChanged is delivered after layout. Remember the actual clamped
        // offset so an intervening user scroll to a different position still counts.
        if (Offset != previous) _navigationOffset = Offset;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        _navigationOffset = null;
        base.OnDataContextChanged(e);
    }

    protected override void OnScrollChanged(ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta != default || e.ViewportDelta != default)
        {
            // A resize, sidebar transition or zoom changes the reference frame
            // for velocity, even when the vertical offset stays the same.
            _navigationOffset = null;
            if (DataContext is DocumentTabViewModel document) document.EndScrollPreview();
        }
        else if (e.OffsetDelta != default)
        {
            bool navigation = _navigationOffset == Offset;
            _navigationOffset = null;
            if (!navigation && DataContext is DocumentTabViewModel document)
                document.TrackScroll(e.OffsetDelta.Y, Viewport.Height, Stopwatch.GetTimestamp());
        }
        base.OnScrollChanged(e);
    }
}
