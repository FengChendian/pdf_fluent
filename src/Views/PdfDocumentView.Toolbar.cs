using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using pdf_fluent.Controls;
using pdf_fluent.Models;
using pdf_fluent.ViewModels;

namespace pdf_fluent.Views;

public partial class PdfDocumentView
{
    private void OnOutlinePaneClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DocumentTabViewModel document) document.IsAnnotationsPaneSelected = false;
        OutlinePaneButton.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
    }

    private void OnAnnotationsPaneClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DocumentTabViewModel document) document.IsAnnotationsPaneSelected = true;
        AnnotationsPaneButton.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
    }

    private void OnWhitePaperClick(object? sender, RoutedEventArgs e) => SetPaperTone(PaperTone.White);
    private void OnSepiaPaperClick(object? sender, RoutedEventArgs e) => SetPaperTone(PaperTone.Sepia);
    private void OnDarkPaperClick(object? sender, RoutedEventArgs e) => SetPaperTone(PaperTone.Dark);

    private void SetPaperTone(PaperTone tone)
    {
        if (DataContext is DocumentTabViewModel document) document.PaperTone = tone;
    }

    private void OnPreviousMatchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DocumentTabViewModel document) document.StepSearchResult(-1);
    }

    private void OnNextMatchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DocumentTabViewModel document) document.StepSearchResult(1);
    }

    private void OnFindInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not DocumentTabViewModel document) return;
        if (e.Key == Key.Enter) document.StepSearchResult(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
        else if (e.Key == Key.Escape) { document.HideSearch(); DocumentScroller.Focus(); }
        else return;
        e.Handled = true;
    }

    private async void OnAnnotationSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not DocumentTabViewModel document || AnnotationsList.SelectedItem is not PdfAnnotation annotation) return;
        try
        {
            ScrollToPage(annotation.PageIndex);
            PdfLinkPage geometry = await document.GetLinkPageAsync(annotation.PageIndex);
            if (!ReferenceEquals(DataContext, document) || !ReferenceEquals(AnnotationsList.SelectedItem, annotation)) return;
            _zoomController?.FinishAnimation();
            PageItems.UpdateLayout();
            var panel = PageItems.GetVisualDescendants().OfType<PdfVirtualizingPanel>().FirstOrDefault();
            if (panel is null) return;
            var first = PdfLinkCoordinates.ToPage(new Avalonia.Point(annotation.Bounds.L, annotation.Bounds.T), geometry.CropBox, geometry.Rotation);
            var last = PdfLinkCoordinates.ToPage(new Avalonia.Point(annotation.Bounds.R, annotation.Bounds.B), geometry.CropBox, geometry.Rotation);
            double y = panel.Padding.Top + panel.ItemTopAt(annotation.PageIndex, document.Zoom)
                + Math.Min(first.Y, last.Y) * DocumentTabViewModel.LayoutScale * document.Zoom;
            DocumentScroller.NavigateTo(new Avalonia.Vector(DocumentScroller.Offset.X, Math.Max(0, y - DocumentScroller.Bounds.Height / 3)));
            document.SelectedHighlight = annotation.Highlight;
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(DataContext, document) && ReferenceEquals(AnnotationsList.SelectedItem, annotation))
                document.AnnotationError = $"无法定位批注：{ex.Message}";
        }
    }
}
