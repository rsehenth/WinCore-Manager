using System.ComponentModel;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Notifications;

namespace WinCoreManager.ViewModels;

public sealed record EssentialAppCard(EssentialApp App, string Name, string Description, string Category,
    string Origin, string Note, string OpenLabel, EssentialDetection Detection)
{
    public bool CanInstall => Services.Functional.AppCenterCatalog.PackageFor(App.Id) is not null;
    public bool IsInstalled => Detection.State == EssentialState.Installed;
    public bool IsUnverified => Detection.State == EssentialState.NotVerified;
    public string Details => IsInstalled ? Detection.Version ?? "" : LocalizationService.Source(
        App.Id == "directx" ? "Essentials.DirectXUnverified" : "Essentials.CannotVerify");
}

public partial class EssentialsViewModel : ViewModelBase
{
    private readonly Dispatcher? _presentationDispatcher =
        SynchronizationContext.Current is DispatcherSynchronizationContext ? Dispatcher.CurrentDispatcher : null;
    private readonly IEssentialNavigation _navigation;
    private readonly IEssentialInstallationService _installation;
    internal IOperationNotificationService? Notifications { get; set; }
    private IReadOnlyDictionary<string, EssentialDetection> _states = new Dictionary<string, EssentialDetection>();
    [ObservableProperty] private bool _isChecking;

    public EssentialsViewModel(IEssentialNavigation navigation, IEssentialInstallationService? installation = null)
    {
        _navigation = navigation;
        _installation = installation ?? new EssentialInstallationService();
        Title = LocalizationService.Source("Message.Essentials");
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
        TrackAppCenterActivity();
        UpdateResults();
    }

    public IReadOnlyList<EssentialAppCard> Results { get; private set; } = [];
    public bool IsEmpty => Results.Count == 0;

    internal IEnumerable<EssentialAppCard> AllCards => EssentialAppCatalog.Apps.Select(app =>
        new EssentialAppCard(app, app.Name, app.Description, app.CategoryLabel, app.Publisher ?? app.OriginLabel,
            app.NoteLabel, app.OpenLabel, DetectionFor(app.Id)));

    [ObservableProperty]
    private AppCategory _category;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private bool _openFailed;

    partial void OnSearchTextChanged(string value) => UpdateResults();
    partial void OnCategoryChanged(AppCategory value) => UpdateResults();

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_presentationDispatcher is not { } dispatcher || dispatcher.CheckAccess())
            UpdateResults();
        else if (!dispatcher.HasShutdownStarted)
            _ = dispatcher.InvokeAsync(UpdateResults);
    }

    private void UpdateResults()
    {
        var compareInfo = LocalizationService.Current.Culture.CompareInfo;
        var words = SearchText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Results = AllCards.Where(card => Category == AppCategory.All || card.App.Category == Category)
            .Where(card => words.All(word => Matches(card.Name, word) || Matches(card.Description, word) || Matches(card.Category, word) ||
                Services.Functional.AppCenterCatalog.PackageFor(card.App.Id) is { } package && Matches(package.Id, word)))
            .ToArray();
        OnPropertyChanged(nameof(Results));
        OnPropertyChanged(nameof(IsEmpty));
        OpenFailed = false;

        bool Matches(string text, string word) =>
            compareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    private EssentialDetection DetectionFor(string id)
    {
        var local = _states.GetValueOrDefault(id);
        var catalog = _catalogStates.GetValueOrDefault(id);
        return catalog ?? local ?? new(EssentialState.NotVerified);
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken token)
    {
        IsChecking = true;
        try
        {
            _states = await _installation.DetectAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            IsChecking = false;
            UpdateResults();
        }
    }

    [RelayCommand]
    private void OpenPage(string id) => OpenFailed = !_navigation.OpenAppPage(id);
}
