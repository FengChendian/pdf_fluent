using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using pdf_fluent.Models;
using pdf_fluent.Services;

namespace pdf_fluent.ViewModels;

public sealed partial class DocumentTabViewModel
{
    private static readonly TimeSpan SearchDebounce = TimeSpan.FromMilliseconds(220);
    private CancellationTokenSource? _searchCancellation;
    private int _nextSearchPageIndex;

    public event Action<PdfSearchResult>? SearchResultNavigationRequested;

    [ObservableProperty]
    private bool _isSearchPanelVisible;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    private PdfSearchResult? _activeSearchResult;

    [ObservableProperty]
    private string? _searchErrorMessage;

    [ObservableProperty]
    private bool _isSearchContextVisible;

    [ObservableProperty]
    private bool _searchMatchCase;

    public bool HasSearchResults => SearchResults.Count > 0;
    public string SearchMatchIndicator => IsSearching && SearchResults.Count == 0 ? "搜索中…"
        : $"{(ActiveSearchResult is null ? 0 : SearchResults.IndexOf(ActiveSearchResult) + 1)} / {SearchResults.Count}";

    public ObservableCollection<PdfSearchResult> SearchResults { get; } = [];

    public string SearchStatus => IsSearching
        ? "正在搜索…"
        : SearchErrorMessage ?? (SearchResults.Count == 0
            ? string.IsNullOrWhiteSpace(SearchQuery) ? "输入关键词以搜索全文" : "未找到匹配内容"
            : $"找到 {SearchResults.Count} 处匹配");

    public void ShowSearch() => IsSearchPanelVisible = true;

    public void HideSearch() => IsSearchPanelVisible = false;

    public void StepSearchResult(int direction)
    {
        if (SearchResults.Count == 0) return;
        int index = ActiveSearchResult is null ? (direction > 0 ? -1 : 0) : SearchResults.IndexOf(ActiveSearchResult);
        GoToSearchResult(SearchResults[(index + direction + SearchResults.Count) % SearchResults.Count]);
    }

    partial void OnSearchMatchCaseChanged(bool value) => RestartSearch();
    partial void OnActiveSearchResultChanged(PdfSearchResult? value) => OnPropertyChanged(nameof(SearchMatchIndicator));

    partial void OnSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(SearchStatus));
        RestartSearch();
    }

    partial void OnIsSearchingChanged(bool value)
    {
        OnPropertyChanged(nameof(SearchStatus));
        OnPropertyChanged(nameof(SearchMatchIndicator));
    }

    partial void OnSearchErrorMessageChanged(string? value) => OnPropertyChanged(nameof(SearchStatus));

    partial void OnIsSearchPanelVisibleChanged(bool value)
    {
        if (value) ResumeSearch();
        else PauseSearch();
    }

    private void RestartSearch()
    {
        ResetSearchResults();
        ResumeSearch();
    }

    private void PauseSearch()
    {
        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        _searchCancellation = null;
        IsSearching = false;
    }

    private void ResetSearchResults()
    {
        PauseSearch();
        _nextSearchPageIndex = 0;
        if (ActiveSearchResult is not null) ClearSelection();
        SearchResults.Clear();
        NotifySearchResultsChanged();
        ActiveSearchResult = null;
        SearchErrorMessage = null;
        OnPropertyChanged(nameof(SearchStatus));
    }

    private void ResumeSearch()
    {
        if (_disposed || IsLoading || !_readerToolsActive || IsSearching ||
            string.IsNullOrWhiteSpace(SearchQuery) || _nextSearchPageIndex >= Pages.Count) return;
        _searchCancellation?.Dispose();
        _searchCancellation = new CancellationTokenSource();
        SearchErrorMessage = null;
        _ = SearchAsync(SearchQuery.Trim(), SearchMatchCase, _nextSearchPageIndex, _searchCancellation.Token);
    }

    private async Task SearchAsync(string query, bool matchCase, int startPageIndex, CancellationToken cancellationToken)
    {
        IsSearching = true;
        try
        {
            await Task.Delay(SearchDebounce, cancellationToken);
            for (int pageIndex = startPageIndex; pageIndex < Pages.Count; pageIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PdfTextPage page = await GetTextPageAsync(pageIndex).WaitAsync(cancellationToken);
                IReadOnlyList<PdfSearchResult> matches = await Task.Run(
                    () => PdfTextSearch.SearchPage(page, query, matchCase), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                foreach (PdfSearchResult match in matches) SearchResults.Add(match);
                _nextSearchPageIndex = pageIndex + 1;
                NotifySearchResultsChanged();
                if (ActiveSearchResult is null && SearchResults.Count > 0) GoToSearchResult(SearchResults[0]);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            SearchErrorMessage = $"搜索中断：{ex.Message}";
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested) IsSearching = false;
        }
    }

    private void NotifySearchResultsChanged()
    {
        OnPropertyChanged(nameof(SearchStatus));
        OnPropertyChanged(nameof(SearchMatchIndicator));
        OnPropertyChanged(nameof(HasSearchResults));
    }

    public void GoToSearchResult(PdfSearchResult result)
    {
        ActiveSearchResult = result;
        CurrentPage = result.PageNumber;
        SetSelection(new PdfTextRange(
            new PdfTextPosition(result.PageIndex, result.CharacterIndex),
            new PdfTextPosition(result.PageIndex, result.CharacterIndex + result.CharacterCount)));
        SearchResultNavigationRequested?.Invoke(result);
    }
}
