using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using pdf_fluent.Models;

namespace pdf_fluent.ViewModels;

public sealed partial class DocumentTabViewModel
{
    [ObservableProperty]
    private int _currentPage = 1;

    [ObservableProperty]
    private bool _isFavorite;

    public Vector ScrollOffset { get; private set; }
    public PdfReadingPosition? ReadingPosition { get; private set; }
    internal PdfReadingPosition? PendingReadingPosition { get; private set; }

    internal void UpdateReadingPosition(PdfReadingPosition position)
    {
        if (position.IsValid) ReadingPosition = position;
    }

    internal void CompleteReadingPositionRestore() => PendingReadingPosition = null;

    public string PageIndicator => $"{CurrentPage} / {PageCount}";
    public string FloatingPageIndicator => $"第 {CurrentPage} 页 / 共 {PageCount} 页";
    public bool CanGoToPreviousPage => PageCount > 0 && CurrentPage > 1;
    public bool CanGoToNextPage => PageCount > 0 && CurrentPage < PageCount;
    public string FavoriteToolTip => IsFavorite ? "取消收藏" : "收藏文档";

    // Measure the widest decimal digit in the actual UI font, so 1,000+ pages
    // and proportional fonts cannot clip a valid page number.
    public double PageNumberTextWidth
    {
        get
        {
            double digitWidth = Enumerable.Range(0, 10).Max(digit => new Avalonia.Media.FormattedText(
                digit.ToString(), System.Globalization.CultureInfo.CurrentCulture, Avalonia.Media.FlowDirection.LeftToRight,
                new Avalonia.Media.Typeface(Avalonia.Media.FontFamily.Default), 12, Avalonia.Media.Brushes.Black).Width);
            return Math.Ceiling(digitWidth * Math.Max(1, PageCount.ToString().Length));
        }
    }
    public double PageNumberFieldWidth => Math.Max(28, PageNumberTextWidth + 12);

    public void UpdateScrollOffset(Vector offset)
    {
        if (!double.IsFinite(offset.X) || !double.IsFinite(offset.Y)) return;
        ScrollOffset = new Vector(Math.Max(0, offset.X), Math.Max(0, offset.Y));
    }

    private void MigrateSavedScrollOffset(IReadOnlyList<PdfPageViewModel> pages)
    {
        if (_savedScrollLayoutVersion >= RecentDocument.CurrentScrollLayoutVersion) return;

        // Legacy records only stored layout offsets, without zoom. Preserve
        // their page-relative position under the existing 100% reopen policy.
        // Page gaps and padding are fixed DIPs and must not be scaled with pages.
        const double oldScale = 1.25;
        const double padding = 24;
        double oldPadding = _savedScrollLayoutVersion == 0 ? 72 : padding;
        double remaining = Math.Max(0, ScrollOffset.Y - oldPadding);
        double y = Math.Min(ScrollOffset.Y, padding);
        foreach (PdfPageViewModel page in pages)
        {
            double oldHeight = page.PointHeight * oldScale;
            if (remaining <= oldHeight)
            {
                y += remaining * LayoutScale / oldScale;
                remaining = 0;
                break;
            }
            remaining -= oldHeight;
            y += page.BaseHeight;
            double gap = Math.Min(remaining, PdfPageViewModel.FooterHeight);
            y += gap;
            remaining -= gap;
            if (remaining == 0) break;
        }
        double x = Math.Min(ScrollOffset.X, padding) +
                   Math.Max(0, ScrollOffset.X - padding) * LayoutScale / oldScale;
        UpdateScrollOffset(new Vector(x, y + remaining));
        _savedScrollLayoutVersion = RecentDocument.CurrentScrollLayoutVersion;
    }

    internal void UpdateCurrentPage(IReadOnlyCollection<PdfPageViewModel> visiblePages)
    {
        if (PageCount == 0) return;
        int pageNumber = visiblePages.Count == 0 ? 1 : visiblePages.Min(page => page.PageIndex) + 1;
        CurrentPage = Math.Clamp(pageNumber, 1, PageCount);
    }

    partial void OnPageCountChanged(int value)
    {
        OnPropertyChanged(nameof(PageNumberTextWidth));
        OnPropertyChanged(nameof(PageNumberFieldWidth));
        CurrentPage = value == 0 ? 1 : Math.Clamp(CurrentPage, 1, value);
        OnPropertyChanged(nameof(PageIndicator));
        OnPropertyChanged(nameof(FloatingPageIndicator));
        OnPropertyChanged(nameof(CanGoToPreviousPage));
        OnPropertyChanged(nameof(CanGoToNextPage));
    }

    partial void OnCurrentPageChanged(int value)
    {
        OnPropertyChanged(nameof(PageIndicator));
        OnPropertyChanged(nameof(FloatingPageIndicator));
        OnPropertyChanged(nameof(CanGoToPreviousPage));
        OnPropertyChanged(nameof(CanGoToNextPage));
    }

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteToolTip));
}
