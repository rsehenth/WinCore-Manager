using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Functional;

namespace WinCoreManager.ViewModels;

public sealed partial class AppHubPresentation
{
    private IReadOnlyList<AppHubCard> _searchRows = [];
    private readonly Dictionary<string, AppHubCard> _knownPackages = new(StringComparer.OrdinalIgnoreCase);
    private AppCatalogResult? _searchResult;
    private CancellationTokenSource? _searchCancellation;

    [ObservableProperty] private bool _exactIdSearch;
    [ObservableProperty] private string _searchSource = "winget";
    [ObservableProperty] private bool _isSearching;

    internal Task SearchTask { get; private set; } = Task.CompletedTask;
    public bool HasWinGetSearch => _model.Catalog is not null;
    public bool ShowWinGetSearchOptions => HasWinGetSearch && SelectedFilter != AppHubFilter.OfficialLinks;
    public string SearchPlaceholder => L(ShowWinGetSearchOptions ? "AppHub.Search" :
        SelectedFilter == AppHubFilter.OfficialLinks ? "AppHub.SearchLinks" : "AppHub.SearchRecommended");
    public bool ShowSearchResults => SelectedFilter == AppHubFilter.Selected ? HasWinGetSearch : !string.IsNullOrWhiteSpace(SearchText);
    // Catálogo e resultados ocupam a mesma célula: nunca os dois ao mesmo tempo.
    public bool ShowRecommended => !ShowSearchResults;
    private bool QueriesWinGet => HasWinGetSearch && ShowSearchResults && SelectedCategory == AppCategory.All &&
        SelectedFilter is not (AppHubFilter.OfficialLinks or AppHubFilter.Selected);
    public bool ShowRecommendedHeading => ShowRecommended && !IsEmpty && SelectedFilter != AppHubFilter.OfficialLinks;
    public bool CanRetrySearch => !IsSearching && _searchResult?.State is AppCatalogState.Offline or AppCatalogState.CachedOffline
        or AppCatalogState.TimedOut or AppCatalogState.UntrustedSource or AppCatalogState.Failed
        or AppCatalogState.WinGetUnavailable or AppCatalogState.WinGetUserContextUnavailable;
    public IReadOnlyList<AppHubSearchMode> SearchModes =>
        [new(false, L("AppHub.SearchByName")), new(true, L("AppHub.SearchById"))];
    public IReadOnlyList<string> SearchSources => WinGetTrust.AllowedSources;
    public string SearchHeading => L(SelectedFilter == AppHubFilter.Selected ? "AppHub.SearchSelected" : "AppHub.SearchHeading");
    public string? SearchStatus
    {
        get
        {
            if (SelectedFilter == AppHubFilter.Selected)
                return !HasSelection ? L("AppHub.SelectionEmpty") : null;
            if (!ShowSearchResults) return null;
            if (IsSearching) return L("AppHub.Searching");
            if (_searchResult is { State: not AppCatalogState.Ready }) return L($"AppHub.SearchState.{_searchResult.State}");
            var count = SearchRows.Count;
            if (count == 0) return _searchResult is null ? EmptyBody : L("AppHub.SearchFilterEmpty");
            var result = new List<string> { count == 1 ? L("AppHub.SearchCountOne") : F("AppHub.SearchCount", count) };
            if (_searchResult?.HasMore == true) result.Add(L("AppHub.SearchLimit"));
            if (_searchResult?.Partial == true) result.Add(L("AppHub.SearchPartial"));
            return string.Join(" ", result);
        }
    }

    // Recomendados que batem com a pesquisa vêm primeiro, com o termo no nome antes de quem só o cita na descrição;
    // o mesmo pacote vindo do WinGet não se repete.
    public IReadOnlyList<AppHubCard> SearchRows
    {
        get
        {
            if (SelectedFilter == AppHubFilter.Selected) return Selected;
            if (!ShowSearchResults) return [];
            var recommended = _model.Results.Where(Matches)
                .OrderByDescending(card => card.App.Name.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase))
                .Select(card => _cards[card.App.Id]).ToArray();
            var keys = recommended.Select(row => row.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return recommended.Concat(_searchRows.Where(row => !keys.Contains(row.Key) && SelectedFilter switch
            {
                AppHubFilter.Installed => row.Installed,
                AppHubFilter.NotInstalled => row.InstallationState == EssentialState.NotInstalled,
                _ => true
            })).ToArray();
        }
    }

    partial void OnExactIdSearchChanged(bool value) => SearchInputChanged();
    partial void OnSearchSourceChanged(string value) => SearchInputChanged();

    private void SearchInputChanged() => SearchTask = ScheduleSearchAsync();

    internal void RefreshSearchInventory()
    {
        if (QueriesWinGet) SearchTask = ScheduleSearchAsync(immediate: true);
    }

    [RelayCommand]
    private void ReturnToRecommended()
    {
        SearchText = "";
        SelectedCategory = AppCategory.All;
        SelectedFilter = AppHubFilter.All;
    }

    [RelayCommand]
    private async Task RetrySearchAsync()
    {
        if (_searchResult?.State == AppCatalogState.WinGetUnavailable) await _model.RetryWinGetAsync();
        await (SearchTask = ScheduleSearchAsync(immediate: true, refresh: true));
    }

    private async Task ScheduleSearchAsync(bool immediate = false, bool refresh = false)
    {
        _searchCancellation?.Cancel();
        _searchCancellation = null;
        ReadPackageDetailsCommand.Cancel();
        _searchRows = [];
        _searchResult = null;
        IsSearching = false;
        if (_model.Catalog is not { } catalog || !QueriesWinGet)
        {
            NotifySearch();
            return;
        }

        var query = new AppCatalogQuery(SearchText.Trim(), SearchSource, ExactIdSearch);
        if (!query.IsValid)
        {
            _searchResult = new(AppCatalogState.InvalidQuery, []);
            NotifySearch();
            return;
        }

        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;
        IsSearching = true;
        NotifySearch();
        try
        {
            if (!immediate) await Task.Delay(320, cancellation.Token);
            var result = await catalog.SearchAsync(query, cancellation.Token, refresh);
            if (!ReferenceEquals(_searchCancellation, cancellation)) return;
            _searchResult = result;
            _searchRows = result.Packages.Select(entry => new AppHubCard(_model, entry, Remember)).ToArray();
            foreach (var row in _searchRows.Where(row => row.IsSelected)) Remember(row);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_searchCancellation, cancellation))
            {
                _searchCancellation = null;
                IsSearching = false;
                NotifySearch();
                OnPropertyChanged(nameof(Selected));
                InstallCommand.NotifyCanExecuteChanged();
            }
            cancellation.Dispose();
        }
    }

    [RelayCommand]
    private async Task ReadPackageDetailsAsync(AppHubCard card, CancellationToken token)
    {
        if (card.Package is not { } package || _model.Catalog is not { } catalog) return;
        try
        {
            card.UpdateDetail(new(null, AppCatalogState.Loading));
            var detail = await catalog.ReadDetailAsync(AppPackageIdentity.From(package), token);
            token.ThrowIfCancellationRequested();
            card.UpdateDetail(detail);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { card.ClearDetail(); }
    }

    private AppHubCard CardFor(string id)
    {
        if (_cards.TryGetValue(id, out var curated)) return curated;
        if (_knownPackages.TryGetValue(id, out var known)) return known;
        if (_searchRows.FirstOrDefault(row => row.Key.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } match) return match;
        var package = AppCenterCatalog.PackageForSelection(id) ?? throw new InvalidOperationException("Invalid App Center selection.");
        return new(_model, new AppCatalogEntry(package, new(EssentialState.NotVerified)), Remember);
    }

    private void Remember(AppHubCard row)
    {
        if (row.Card is null && !_cards.ContainsKey(row.Key)) _knownPackages[row.Key] = row;
    }

    private void PruneKnownPackages()
    {
        var keep = _model.SelectedAppIds.Concat(_model.InstallationProgress.Select(row => row.AppId)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in _knownPackages.Keys.Where(key => !keep.Contains(key)).ToArray()) _knownPackages.Remove(key);
    }

    internal void MarkInstalled(string key, string? version)
    {
        CardFor(key).MarkInstalled(version);
        foreach (var row in _searchRows.Where(row => row.Key.Equals(key, StringComparison.OrdinalIgnoreCase))) row.MarkInstalled(version);
        NotifySearch();
    }

    private void NotifySearch()
    {
        foreach (var property in new[] { nameof(ShowSearchResults), nameof(ShowRecommended), nameof(ShowRecommendedHeading), nameof(SearchStatus),
            nameof(SearchRows), nameof(SearchHeading), nameof(CanRetrySearch), nameof(ShowWinGetSearchOptions), nameof(SearchPlaceholder) })
            OnPropertyChanged(property);
    }
}

public sealed record AppHubSearchMode(bool Exact, string Label)
{
    public override string ToString() => Label;
}
