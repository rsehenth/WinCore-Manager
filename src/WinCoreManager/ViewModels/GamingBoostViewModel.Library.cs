using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.ViewModels;

/// <summary>One game of the library as the page shows it. Missing information is an empty text, never a guess.</summary>
public sealed class LibraryGameRow : ObservableObject
{
    private readonly GamingBoostViewModel _page;
    private bool _isOpen;

    internal LibraryGameRow(LibraryGame game, GamingBoostViewModel page) => (Game, _page) = (game, page);

    internal LibraryGame Game { get; }

    /// <summary>Editing the title never changes which game this is. An unusable title is refused and the old one returns.</summary>
    public string Name
    {
        get => Game.Name;
        set => _page.Rename(this, value);
    }

    public string StoreText => GamingBoostGameRow.TextOf(Game.Store);
    public string Folder => Game.Root;
    public string? ExecutablePath => Game.Executable;
    public string ExecutableText => Game.Executable is not { } path ? Text("GamingBoost.Library.NoExecutable")
        : GameLibrary.IsInside(Game.Root, path) ? Path.GetRelativePath(Game.Root, path) : path;
    public bool HasExecutable => Game.Executable is not null;
    public string ProfileText => _page.ProfileNameOf(Game);
    public string UnhobbleXText => _page.UnhobbleXOf(Game) is { } row ? row.StateText : Text("GamingBoost.Library.UnhobbleXUnknown");
    public string LastSessionText => Game.LastSession is { } last
        ? last.LocalDateTime.ToString("g", LocalizationService.Current.Culture) : Text("GamingBoost.Library.NeverPlayed");
    public string PlayedText => GamingBoostViewModel.DurationText(TimeSpan.FromSeconds(Game.PlayedSeconds));

    /// <summary>What the last look at the open programs said; it is taken when the page opens, not watched.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        internal set { if (SetProperty(ref _isOpen, value)) RefreshText(); }
    }

    public string StateText => _page.IsInSession(Game) ? Text("GamingBoost.Library.InSession") : IsOpen ? Text("GamingBoost.Library.Open") : "";
    public string AccessibleName => string.Join(", ", new[] { Name, StoreText, StateText, ProfileText }.Where(part => part.Length > 0));
    public override string ToString() => Name;

    internal void RefreshText() => OnPropertyChanged(string.Empty);
    private static string Text(string key) => LocalizationService.Current[key];
}

/// <summary>A choice of a drop-down list; Key is stable and Name follows the display language.</summary>
public sealed record GamingBoostOption(string Key, string Name)
{
    public override string ToString() => Name;
}

public sealed partial class GamingBoostViewModel
{
    private GameLibrary? _library;
    private ListCollectionView? _libraryView;

    // Read on the first visit, so a start of WinCore Manager that never opens this page does not pay for it.
    private GameLibrary Library => _library ??= new(_settings.DataDirectory);

    internal Func<string?>? PickExecutable { get; set; }

    public ObservableCollection<LibraryGameRow> LibraryGames { get; } = [];

    /// <summary>The searched and filtered list. The game selectors of the other tabs keep showing every game.</summary>
    public ICollectionView LibraryView => _libraryView ??= new ListCollectionView(LibraryGames) { Filter = item => Matches((LibraryGameRow)item) };

    [ObservableProperty] private string _searchText = "";
    private static readonly GameStore[] Stores = [GameStore.Steam, GameStore.Gog, GameStore.Epic, GameStore.Manual, GameStore.Unknown];
    /// <summary>0 shows everything; the others follow the order of Stores.</summary>
    [ObservableProperty] private int _storeFilter;
    public IReadOnlyList<string> StoreOptions => [Text("GamingBoost.Library.All"), .. Stores.Select(GamingBoostGameRow.TextOf)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGame))]
    [NotifyCanExecuteChangedFor(nameof(RemoveGameCommand), nameof(ChangeExecutableCommand), nameof(OpenGameFolderCommand),
        nameof(StartSessionCommand), nameof(AttachSessionCommand), nameof(NewProfileCommand), nameof(DuplicateProfileCommand))]
    private LibraryGameRow? _selectedGame;

    public bool HasGame => SelectedGame is not null;
    public bool ShowEmptyLibrary => !IsDetecting && LibraryGames.Count == 0;
    public string LibraryProblem => Library.ProblemKey is { } key ? LocalizationService.Current[key] : "";
    public string LibraryCountText => LocalizationService.Current.Format("GamingBoost.Library.Count", LibraryGames.Count);

    partial void OnSearchTextChanged(string value) => LibraryView.Refresh();
    partial void OnStoreFilterChanged(int value) => LibraryView.Refresh();
    partial void OnSelectedGameChanged(LibraryGameRow? value)
    {
        ShowProfiles();
        OnPropertyChanged(nameof(OverlaySummary));
        RefreshOverview();
    }

    private bool Matches(LibraryGameRow row) =>
        (string.IsNullOrWhiteSpace(SearchText) || row.Name.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase)) &&
        (StoreFilter <= 0 || row.Game.Store == Stores[StoreFilter - 1]);

    private void ShowLibrary(LibraryGame? select = null)
    {
        select ??= SelectedGame?.Game;
        var profile = SelectedProfile?.Profile.Id;
        var open = LibraryGames.Where(row => row.IsOpen).Select(row => row.Game).ToHashSet();
        LibraryGames.Clear();
        foreach (var game in Library.Visible.OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase))
            LibraryGames.Add(new(game, this) { IsOpen = open.Contains(game) });
        SelectedGame = LibraryGames.FirstOrDefault(row => row.Game == select) ?? LibraryGames.FirstOrDefault();
        // A search that ends while a profile is being edited does not take the user away from it.
        if (SelectedGame?.Game == select && Profiles.FirstOrDefault(row => row.Profile.Id == profile) is { } edited) SelectedProfile = edited;
        OnPropertyChanged(nameof(ShowEmptyLibrary));
        OnPropertyChanged(nameof(LibraryCountText));
    }

    private async Task FindGamesAsync(IReadOnlyList<StoreRecord> others, CancellationToken cancellation)
    {
        var known = Library.Data.Games.Where(game => game.Executable is not null).ToLookup(game => game.Id, game => game.Executable!);
        var (found, unread) = await Task.Run(() =>
        {
            var records = _locator.FindInstalled(others, cancellation);
            return (records, records.Where(record => !known[GameLibrary.IdOf(record)].Any(File.Exists)).ToArray());
        }, cancellation);
        // The games appear first. Reading their folders for the program can take seconds on a hard disk and is needed once per game.
        Library.Merge(found, (_, _) => null);
        ShowLibrary();
        var programs = await Task.Run(() =>
        {
            var picked = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var record in unread)
            {
                cancellation.ThrowIfCancellationRequested();
                picked[record.Folder] = GameExecutable.Find(record.Folder, record.Name ?? Path.GetFileName(record.Folder));
            }
            return picked;
        }, cancellation);
        Library.Merge(found, (folder, _) => programs.GetValueOrDefault(folder));
        SaveLibrary();
        ShowLibrary();
    }

    private void SaveLibrary()
    {
        Library.Save();
        OnPropertyChanged(nameof(LibraryProblem));
    }

    // One look at the programs that have a window. Only a session follows a game after this.
    private async Task MarkOpenGamesAsync()
    {
        var open = await Task.Run(() => _system.Apps(CancellationToken.None).Select(app => app.Path).ToHashSet(StringComparer.OrdinalIgnoreCase));
        foreach (var row in LibraryGames) row.IsOpen = row.ExecutablePath is { } path && open.Contains(path);
    }

    /// <summary>Every folder where UnhobbleX could have been turned on: remembered ones first, then those of the library.</summary>
    private string[] UnhobbleXFolders() => Library.Data.UnhobbleXFolders.Concat(Library.Data.Games.SelectMany(game =>
        game.Executable is { } path ? new[] { Path.GetDirectoryName(path)!, game.Root } : [game.Root])).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal GamingBoostGameRow? UnhobbleXOf(LibraryGame game) => Games.FirstOrDefault(row =>
        GameLibrary.SamePath(row.Folder, game.Root) || GameLibrary.IsInside(game.Root, row.Folder));

    // ------------------------------------------------------------------ actions

    /// <summary>The user points at the program of a game no store reports, or of one that was hidden.</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task AddGameAsync()
    {
        if (PickExecutable?.Invoke() is not { } executable) return;
        ShowNotice(null);
        await AddToLibraryAsync(Path.GetDirectoryName(executable)!, executable);
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task AddFolderAsync()
    {
        if (PickFolder?.Invoke() is not { } folder) return;
        ShowNotice(null);
        var install = await Task.Run(() => GameLocator.Identify(folder));
        var executable = install is not null ? Path.Combine(install.Directory, install.Game!.Executable)
            // The root of a drive is not a game folder.
            : Path.GetDirectoryName(folder) is null ? null : await Task.Run(() => GameExecutable.Find(folder, Path.GetFileName(folder)));
        if (executable is null) ShowNotice("GamingBoost.FolderUnknown", folder);
        else await AddToLibraryAsync(folder, executable, install);
    }

    private async Task AddToLibraryAsync(string root, string executable, GameInstall? install = null)
    {
        var game = Library.Add(root, executable);
        SaveLibrary();
        ShowLibrary(game);
        install ??= await Task.Run(() => GameLocator.Identify(Path.GetDirectoryName(executable)!));
        if (install is not null && Games.All(row => !GameLibrary.SamePath(row.Folder, install.Directory))) await AddAsync(install);
    }

    internal void Rename(LibraryGameRow row, string? name)
    {
        name = name?.Trim();
        if (GameProfile.IsName(name) && name != row.Game.Name)
        {
            row.Game.Name = name!;
            row.Game.NameEdited = true;
            SaveLibrary();
        }
        row.RefreshText();
    }

    [RelayCommand(CanExecute = nameof(CanEditGame))]
    private void ChangeExecutable()
    {
        if (SelectedGame is not { } row || PickExecutable?.Invoke() is not { } executable) return;
        if (LibraryGames.FirstOrDefault(other => other != row && GameLibrary.SamePath(other.ExecutablePath, executable)) is { } owner)
        {
            ShowNotice("GamingBoost.Library.ExecutableTaken", owner.Name);
            return;
        }
        ShowNotice(null);
        row.Game.Executable = executable;
        row.Game.ExecutableChosen = true;
        SaveLibrary();
        row.RefreshText();
    }

    /// <summary>Takes the entry off the list. The game and its files are not touched.</summary>
    [RelayCommand(CanExecute = nameof(CanEditGame))]
    private void RemoveGame()
    {
        if (SelectedGame is not { } row) return;
        var own = Library.Data.Profiles.Count(profile => profile.GameId == row.Game.Id);
        // Only asked when something the user made would be lost.
        if (own > 0 && Confirm?.Invoke(LocalizationService.Current.Format("GamingBoost.Library.RemoveTitle", row.Name),
                LocalizationService.Current.Format("GamingBoost.Library.RemoveBody", own), "GamingBoost.Library.Remove") != true) return;
        Library.Remove(row.Game);
        SaveLibrary();
        SelectedGame = null;
        ShowLibrary();
    }

    private bool CanEditGame => CanChange && SelectedGame is { } row && !IsInSession(row.Game);

    [RelayCommand(CanExecute = nameof(HasGame))]
    private void OpenGameFolder()
    {
        if (SelectedGame is { } row && !_external.OpenFolder(row.Folder)) ShowNotice("GamingBoost.Library.FolderNotOpened");
    }
}
