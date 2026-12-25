using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services.GamingBoost;

namespace WinCoreManager.ViewModels;

/// <summary>One profile of the selected game, or the global one. Templates are read-only; every edit of the others is saved at once.</summary>
public sealed class GameProfileRow : ObservableObject
{
    private readonly GamingBoostViewModel _page;

    internal GameProfileRow(GameProfile profile, GamingBoostViewModel page) => (Profile, _page) = (profile, page);

    internal GameProfile Profile { get; set; }
    public bool IsTemplate => Profile.IsTemplate;
    public bool IsGlobal => Profile.Id == GameProfile.GlobalId;
    /// <summary>The global profile is also listed among the choices of a game. It is only edited in its own place.</summary>
    public bool CanEdit => !IsTemplate && (!IsGlobal || _page.GlobalProfile == this);

    public string Name
    {
        get => GamingBoostViewModel.NameOf(Profile);
        set => _page.RenameProfile(this, value);
    }

    /// <summary>Identifier of the power plan, or empty to leave it alone. A drop-down list that is being refilled reports null.</summary>
    public string PlanKey
    {
        get => Profile.PowerPlan?.ToString("D") ?? "";
        set { if (value is not null && value != PlanKey) _page.SaveProfile(this, Profile with { PowerPlan = value.Length == 0 ? null : Guid.Parse(value) }); }
    }

    public int PriorityIndex
    {
        get => (int)Profile.Priority;
        set { if (value >= 0 && value != PriorityIndex) _page.SaveProfile(this, Profile with { Priority = (GamePriority)value }); }
    }

    public string Art => Profile.Id switch { GameProfile.DefaultId or GameProfile.NothingId => "gamepad", GameProfile.PerformanceId => "perf", GameProfile.GlobalId => "session", _ => "sliders" };
    public string GameText => _page.SelectedGame?.Name ?? "";
    public bool IsAssigned => _page.AssignedProfile == this;
    public bool CanUse => !IsAssigned;
    public string AccessibleName => IsAssigned ? $"{Name}, {LocalizationService.Current["GamingBoost.Profile.Active"]}" : Name;
    public IReadOnlyList<string> CloseApps => Profile.CloseApps;
    public IReadOnlyList<string> Changes => _page.ChangesOf(Profile);
    public string DescriptionText => LocalizationService.Current[Profile.Id switch
    {
        GameProfile.DefaultId => "GamingBoost.Profile.DefaultBody",
        GameProfile.PerformanceId => "GamingBoost.Profile.PerformanceBody",
        GameProfile.NothingId => "GamingBoost.Profile.NothingBody",
        GameProfile.GlobalId => "GamingBoost.Profile.GlobalBody",
        _ => "GamingBoost.Profile.CustomBody",
    }];
    public override string ToString() => Name;

    internal void RefreshText() => OnPropertyChanged(string.Empty);
}

/// <summary>A program with a window, offered for the user to pick.</summary>
public sealed class RunningAppRow
{
    internal RunningAppRow(RunningApp app) => App = app;
    internal RunningApp App { get; }
    public string Name => App.Executable;
    public string Folder => Path.GetDirectoryName(App.Path) ?? "";
    public override string ToString() => $"{Name} · {Folder}";
}

/// <summary>What a profile file says, shown before anything is saved.</summary>
public sealed class ProfileImportPreview : ObservableObject
{
    private readonly GamingBoostViewModel _page;
    private LibraryGameRow? _target;

    internal ProfileImportPreview(ImportedProfile imported, LibraryGameRow? target, GamingBoostViewModel page) => (Imported, _target, _page) = (imported, target, page);

    internal ImportedProfile Imported { get; }
    public string Name => Imported.Profile.Name;
    public string GameText => LocalizationService.Current.Format("GamingBoost.Import.MadeFor", Imported.Game.Name, LibraryGameRow.TextOf(Imported.Game.Store));
    public IReadOnlyList<string> Changes => _page.ChangesOf(Imported.Profile);
    public string IgnoredText => Imported.Ignored.Count == 0 ? "" : LocalizationService.Current.Format("GamingBoost.Import.Ignored", string.Join(", ", Imported.Ignored));

    /// <summary>The installed game that receives the profile. The user can choose another one.</summary>
    public LibraryGameRow? Target
    {
        get => _target;
        set
        {
            if (!SetProperty(ref _target, value)) return;
            RefreshText();
            _page.ConfirmImportCommand.NotifyCanExecuteChanged();
        }
    }

    public string TargetText => Target is null ? LocalizationService.Current["GamingBoost.Import.ChooseGame"]
        : LocalizationService.Current.Format("GamingBoost.Import.SavedAs", _page.UniqueProfileName(Target.Game, Name));

    internal void RefreshText() => OnPropertyChanged(string.Empty);
}

public sealed partial class GamingBoostViewModel
{
    private const string KnownHighPerformanceName = "GamingBoost.Plan.HighPerformance";
    private IReadOnlyList<PowerPlanChoice>? _plans;

    /// <summary>Suggested file name in, chosen path out.</summary>
    internal Func<string, string?>? PickExportFile { get; set; }
    internal Func<string?>? PickImportFile { get; set; }

    /// <summary>Templates and own profiles of the selected game.</summary>
    public ObservableCollection<GameProfileRow> Profiles { get; } = [];
    public ObservableCollection<RunningAppRow> RunningApps { get; } = [];

    /// <summary>The Profiles tab edits the profile of every game, or the ones of the chosen game.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProfilesForGame), nameof(EditedProfile), nameof(HasEditedProfile), nameof(PlanOptions), nameof(OverlayLookText), nameof(OverlayMeasureText))]
    [NotifyCanExecuteChangedFor(nameof(AddCloseAppCommand))]
    private bool _profilesForAll = true;
    public bool ProfilesForGame { get => !ProfilesForAll; set => ProfilesForAll = !value; }

    private GameProfileRow? _globalRow;
    public GameProfileRow GlobalProfile => _globalRow ??= new(Library.Data.GlobalProfile ?? GameProfile.EmptyGlobal, this);
    /// <summary>The profile whose options are on the page.</summary>
    public GameProfileRow? EditedProfile => ProfilesForAll ? GlobalProfile : SelectedProfile;
    public bool HasEditedProfile => EditedProfile is not null;

    /// <summary>Only decides what the next sessions use. Nothing in Windows changes here.</summary>
    public bool UseGlobalProfile
    {
        get => Library.Data.UseGlobalProfile;
        set
        {
            if (value == UseGlobalProfile) return;
            Library.Data.UseGlobalProfile = value;
            SaveLibrary();
            GlobalProfileChanged();
        }
    }

    /// <summary>How many games the global profile reaches, and which ones have a choice that replaces it.</summary>
    public string GlobalReachText
    {
        get
        {
            if (!UseGlobalProfile) return Text("GamingBoost.Global.Off");
            var own = LibraryGames.Where(row => Library.ProfileOf(row.Game).Id != GameProfile.GlobalId).ToArray();
            var reach = LocalizationService.Current.Format("GamingBoost.Global.Reach", LibraryGames.Count - own.Length, LibraryGames.Count);
            return own.Length == 0 ? reach : reach + Environment.NewLine +
                LocalizationService.Current.Format("GamingBoost.Global.Own", string.Join(", ", own.Select(row => $"{row.Name} ({row.ProfileText})")));
        }
    }

    /// <summary>Why the chosen game uses the profile it uses. Without a global profile there is nothing to explain.</summary>
    public string ProfileReasonText => SelectedGame is not { } game || !UseGlobalProfile ? ""
        : Text(Library.ProfileOf(game.Game).Id == GameProfile.GlobalId ? "GamingBoost.Global.Follows" : "GamingBoost.Global.Replaced");

    private void GlobalProfileChanged()
    {
        ShowProfiles(SelectedProfile?.Profile.Id);
        foreach (var row in LibraryGames) row.RefreshText();
        RefreshGlobalText();
    }

    private void RefreshGlobalText()
    {
        foreach (var name in new[] { nameof(UseGlobalProfile), nameof(GlobalReachText), nameof(ProfileReasonText) }) OnPropertyChanged(name);
    }

    [RelayCommand]
    private void FillGlobalProfile() => SaveProfile(GlobalProfile,
        GlobalProfile.Profile with { PowerPlan = GameProfile.Performance.PowerPlan, Priority = GameProfile.Performance.Priority });

    [RelayCommand] private void ClearGlobalProfile() => SaveProfile(GlobalProfile, GameProfile.EmptyGlobal);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlanOptions), nameof(EditedProfile), nameof(HasEditedProfile))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateProfileCommand), nameof(DeleteProfileCommand), nameof(UseProfileCommand), nameof(ExportProfileCommand), nameof(AddCloseAppCommand))]
    private GameProfileRow? _selectedProfile;

    [ObservableProperty] private RunningAppRow? _appToClose;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImport))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmImportCommand))]
    private ProfileImportPreview? _import;

    public bool HasImport => Import is not null;

    /// <summary>The profile the next session of the selected game uses.</summary>
    public GameProfileRow? AssignedProfile
    {
        get => SelectedGame is { } game ? Profiles.FirstOrDefault(row => row.Profile.Id == game.Game.ProfileId) ?? Profiles.FirstOrDefault() : null;
        set
        {
            // Following the global profile is the absence of a choice, so turning it off later leaves nothing behind.
            var id = value is { IsGlobal: true } ? GameProfile.DefaultId : value?.Profile.Id;
            if (id is null || SelectedGame is not { } game || game.Game.ProfileId == id) return;
            game.Game.ProfileId = id;
            SaveLibrary();
            game.RefreshText();
            foreach (var row in Profiles) row.RefreshText();
            OnPropertyChanged();
            RefreshGlobalText();
        }
    }

    private OverlaySettings EditedOverlay => ProfilesForGame && SelectedGame is { } game ? OverlayOf(game.Game) : DefaultOverlay;
    public string OverlayLookText => Library.Data.OverlayTemplates.FirstOrDefault(item => item.Id == EditedOverlay.Template)?.Name ??
        Text($"GamingBoost.Overlay.Preset.{EditedOverlay.Preset}");
    public string OverlayMeasureText => Text(InGames(EditedOverlay).MeasureInSession ? "GamingBoost.Profile.Measure.Auto" : "GamingBoost.Profile.Measure.Manual");

    [RelayCommand]
    private void UseProfileRow(GameProfileRow? row)
    {
        if (row is null) return;
        SelectedProfile = row;
        AssignedProfile = row;
    }

    [RelayCommand(CanExecute = nameof(HasGame))]
    private void RestoreDefaultProfile()
    {
        if (Profiles.FirstOrDefault() is { } row) UseProfileRow(row);
    }

    public IReadOnlyList<GamingBoostOption> PlanOptions
    {
        get
        {
            var options = new List<GamingBoostOption> { new("", Text("GamingBoost.Plan.Unchanged")) };
            options.AddRange((_plans ?? []).Select(plan => new GamingBoostOption(plan.Id.ToString("D"), plan.Name)));
            // A plan that is not on this PC stays visible, otherwise the list would look as if nothing were chosen.
            if (EditedProfile?.Profile.PowerPlan is { } wanted && options.All(option => option.Key != wanted.ToString("D")))
                options.Add(new(wanted.ToString("D"), PlanName(wanted)));
            return options;
        }
    }

    internal static string NameOf(GameProfile profile) => profile.IsNamedByApp ? Text(profile.Name) : profile.Name;
    internal string ProfileNameOf(LibraryGame game) => NameOf(Library.ProfileOf(game));
    internal string UniqueProfileName(LibraryGame game, string name) => GameProfile.UniqueName(name, Library.ProfilesFor(game).Select(NameOf));

    private string PlanName(Guid id) => _plans?.FirstOrDefault(plan => plan.Id == id)?.Name ??
        LocalizationService.Current.Format("GamingBoost.Plan.Missing", id == GameProfile.HighPerformancePlan ? Text(KnownHighPerformanceName) : id.ToString("D"));

    /// <summary>Everything a session with this profile would try to change, one line each.</summary>
    internal IReadOnlyList<string> ChangesOf(GameProfile profile)
    {
        if (profile.ChangesNothing) return [Text("GamingBoost.Change.Nothing")];
        var lines = new List<string>();
        if (profile.PowerPlan is { } plan) lines.Add(LocalizationService.Current.Format("GamingBoost.Change.PowerPlan", PlanName(plan)));
        if (profile.Priority != GamePriority.Unchanged)
            lines.Add(LocalizationService.Current.Format("GamingBoost.Change.Priority", Text($"GamingBoost.Priority.{profile.Priority}")));
        if (profile.CloseApps.Count > 0) lines.Add(LocalizationService.Current.Format("GamingBoost.Change.CloseApps", string.Join(", ", profile.CloseApps)));
        return lines;
    }

    private void ShowProfiles(string? select = null)
    {
        Profiles.Clear();
        if (SelectedGame is { } game)
            foreach (var profile in Library.ProfilesFor(game.Game)) Profiles.Add(new(profile, this));
        OnPropertyChanged(nameof(AssignedProfile));
        SelectedProfile = Profiles.FirstOrDefault(row => row.Profile.Id == select) ?? AssignedProfile;
    }

    private async Task LoadPlansAsync()
    {
        try { _plans = await Task.Run(_system.PowerPlans); }
        catch (System.ComponentModel.Win32Exception error)
        {
            Services.DiagnosticTrace.Operation("gamingboost.plans", error, "power plans not listed");
            return;
        }
        OnPropertyChanged(nameof(PlanOptions));
        foreach (var row in Profiles) row.RefreshText();
        GlobalProfile.RefreshText();
    }

    internal void SaveProfile(GameProfileRow row, GameProfile changed)
    {
        if (!row.CanEdit) return;
        if (row.IsGlobal)
        {
            Library.Data.GlobalProfile = row.Profile = changed;
            SaveLibrary();
            row.RefreshText();
            GlobalProfileChanged();
            return;
        }
        var index = Library.Data.Profiles.FindIndex(profile => profile.Id == changed.Id);
        if (index < 0) return;
        Library.Data.Profiles[index] = row.Profile = changed;
        SaveLibrary();
        row.RefreshText();
        SelectedGame?.RefreshText();
    }

    internal void RenameProfile(GameProfileRow row, string? name)
    {
        name = name?.Trim();
        if (row is { CanEdit: true, IsGlobal: false } && GameProfile.IsName(name) && name != row.Profile.Name)
            SaveProfile(row, row.Profile with
            {
                Name = GameProfile.UniqueName(name!, Profiles.Where(other => other != row).Select(other => other.Name)),
            });
        else row.RefreshText();
    }

    // ------------------------------------------------------------------ actions

    private void AddProfile(LibraryGame game, GameProfile profile)
    {
        Library.Data.Profiles.Add(profile with { Id = Guid.NewGuid().ToString("N"), GameId = game.Id });
        SaveLibrary();
        ShowProfiles(Library.Data.Profiles[^1].Id);
    }

    [RelayCommand(CanExecute = nameof(HasGame))]
    private void NewProfile()
    {
        if (SelectedGame is { } game) AddProfile(game.Game, new() { Name = UniqueProfileName(game.Game, Text("GamingBoost.Profile.Custom")) });
    }

    [RelayCommand(CanExecute = nameof(HasProfile))]
    private void DuplicateProfile()
    {
        if (SelectedGame is { } game && SelectedProfile is { } row) AddProfile(game.Game, row.Profile with
            { Name = UniqueProfileName(game.Game, row.Profile.Id is GameProfile.GlobalId or GameProfile.NothingId ? Text("GamingBoost.Profile.Custom") : row.Name) });
    }

    private bool HasProfile => SelectedGame is not null && SelectedProfile is not null;
    private bool CanEditProfile => SelectedProfile?.CanEdit == true;
    private bool CanEditOptions => EditedProfile?.CanEdit == true;

    [RelayCommand(CanExecute = nameof(CanEditProfile))]
    private void DeleteProfile()
    {
        if (SelectedGame is not { } game || SelectedProfile is not { IsTemplate: false } row) return;
        if (Confirm?.Invoke(LocalizationService.Current.Format("GamingBoost.Profile.DeleteTitle", row.Name),
                Text("GamingBoost.Profile.DeleteBody"), "GamingBoost.Profile.Delete") != true) return;
        Library.Data.Profiles.RemoveAll(profile => profile.Id == row.Profile.Id);
        if (game.Game.ProfileId == row.Profile.Id) game.Game.ProfileId = GameProfile.DefaultId;
        SaveLibrary();
        ShowProfiles();
        game.RefreshText();
        RefreshGlobalText();
    }

    [RelayCommand(CanExecute = nameof(HasProfile))]
    private void UseProfile() => AssignedProfile = SelectedProfile;

    /// <summary>Fills the list of open programs when the user opens one of the selectors.</summary>
    internal async Task ListAppsAsync()
    {
        var apps = await Task.Run(() => _system.Apps(CancellationToken.None));
        RunningApps.Clear();
        foreach (var app in apps.DistinctBy(app => app.Path, StringComparer.OrdinalIgnoreCase).OrderBy(app => app.Executable, StringComparer.OrdinalIgnoreCase))
            RunningApps.Add(new(app));
    }

    [RelayCommand(CanExecute = nameof(CanEditOptions))]
    private void AddCloseApp()
    {
        if (EditedProfile is not { CanEdit: true } row || AppToClose is not { } app) return;
        if (!GameProfile.IsAppName(app.Name) || row.CloseApps.Contains(app.Name, StringComparer.OrdinalIgnoreCase) ||
            row.CloseApps.Count >= GameProfile.MaximumApps) return;
        SaveProfile(row, row.Profile with { CloseApps = [.. row.CloseApps, app.Name] });
        AppToClose = null;
    }

    [RelayCommand]
    private void RemoveCloseApp(string? app)
    {
        if (EditedProfile is { CanEdit: true } row) SaveProfile(row, row.Profile with { CloseApps = [.. row.CloseApps.Where(item => item != app)] });
    }

    [RelayCommand(CanExecute = nameof(HasProfile))]
    private void ExportProfile()
    {
        if (SelectedGame is not { } game || SelectedProfile is not { } row) return;
        var suggested = string.Concat($"{game.Name} - {row.Name}".Select(letter => Path.GetInvalidFileNameChars().Contains(letter) ? '_' : letter));
        if (PickExportFile?.Invoke(suggested + ".json") is not { } path) return;
        try
        {
            File.WriteAllText(path, ProfileFile.Export(row.Profile, row.Name, game.Game));
            ShowNotice("GamingBoost.Export.Done", Path.GetFileName(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Services.DiagnosticTrace.Operation("gamingboost.export", error, "profile not written");
            ShowNotice("GamingBoost.Export.Failed");
        }
    }

    /// <summary>Reads the file and shows it. Nothing is saved before the user confirms, and nothing runs in either case.</summary>
    [RelayCommand]
    private void ImportProfile()
    {
        if (PickImportFile?.Invoke() is not { } path) return;
        Import = null;
        ShowNotice(null);
        try
        {
            var imported = ProfileFile.Read(path);
            var match = ProfileFile.Match(imported.Game, LibraryGames.Select(row => row.Game));
            Import = new(imported, LibraryGames.FirstOrDefault(row => row.Game == match), this);
        }
        catch (ProfileFormatException error) { ShowNotice(error.ReasonKey, error.Field); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Services.DiagnosticTrace.Operation("gamingboost.import", error, "profile not read");
            ShowNotice("GamingBoost.Import.Error.Unreadable");
        }
    }

    private bool CanConfirmImport => Import?.Target is not null;

    [RelayCommand(CanExecute = nameof(CanConfirmImport))]
    private void ConfirmImport()
    {
        if (Import is not { Target: { } target } preview) return;
        Import = null;
        ProfilesForAll = false;
        SelectedGame = LibraryGames.FirstOrDefault(row => row.Game == target.Game) ?? SelectedGame;
        AddProfile(target.Game, preview.Imported.Profile with { Name = UniqueProfileName(target.Game, preview.Name) });
        ShowNotice("GamingBoost.Import.Done", target.Name);
    }

    [RelayCommand]
    private void CancelImport() => Import = null;
}
