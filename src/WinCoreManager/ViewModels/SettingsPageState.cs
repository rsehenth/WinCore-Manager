using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Services;

namespace WinCoreManager.ViewModels;

public sealed partial class SettingsPageState : ObservableObject
{
    private Action<string?>? _saveMode;

    public bool Advanced
    {
        get => ModeIndex == 1;
        set { if (value) ModeIndex = 1; }
    }
    public bool Basic
    {
        get => ModeIndex == 0;
        set { if (value) ModeIndex = 0; }
    }
    public bool TracksSession { get; private set; }
    internal void EnableSession() => TracksSession = true;
    public string ModeDescription => LocalizationService.Source(Advanced ? "SettingsPage.AdvancedDescription" : "SettingsPage.BasicDescription");
    public SettingsLoadProgress Load { get; } = new();
    public IAsyncRelayCommand RefreshCommand { get; }
    public ICommand? CancelCommand { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Advanced), nameof(Basic), nameof(ModeDescription))]
    private int _modeIndex;

    [ObservableProperty] private bool _showSelector;
    [ObservableProperty] private string _preferenceError = "";
    [ObservableProperty] private bool _stale;
    [ObservableProperty] private bool _writing;

    internal SettingsPageState(IAsyncRelayCommand refresh) => RefreshCommand = refresh;

    internal void Configure(string? mode, Action<string?> saveMode)
    {
        ModeIndex = mode == "Advanced" ? 1 : 0;
        _saveMode = saveMode;
        ShowSelector = true;
        EnableSession();
    }

    partial void OnModeIndexChanged(int value)
    {
        try
        {
            _saveMode?.Invoke(value == 1 ? "Advanced" : "Basic");
            PreferenceError = "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticTrace.Operation("settings.mode", error, "display preference could not be saved");
            PreferenceError = LocalizationService.Source("SettingsPage.PreferenceError");
        }
    }
}

// One unit per independent operation in the fixed plan. Background details have their own status.
public sealed partial class SettingsLoadProgress : ObservableObject
{
    public string Heading { get; init; } = LocalizationService.Source("SettingsPage.Loading");
    public string? Description { get; init; }
    [ObservableProperty] private bool _indeterminate;
    [ObservableProperty] private bool _running;
    [ObservableProperty] private int _percent;
    [ObservableProperty] private string _steps = "";
    [ObservableProperty] private string _activity = "";
    [ObservableProperty] private bool _partial;
    // Replaced, never mutated: one flag per unit of work in the fixed plan, in plan order.
    [ObservableProperty] private bool[] _stepStates = [];
    [ObservableProperty] private int _unavailable;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRead))]
    private DateTimeOffset? _readAt;

    private int _generation;

    public bool HasRead => ReadAt.HasValue;

    internal async Task RunAsync((string Key, Func<Task<bool?>> Read)[] plan, CancellationToken token)
    {
        var generation = ++_generation;
        var done = new bool[plan.Length];
        var completed = 0;
        var unavailable = 0;
        Percent = 0;
        Partial = false;
        Unavailable = 0;
        StepStates = new bool[plan.Length];
        Running = true;
        Update();
        try
        {
            await Task.WhenAll(plan.Select((phase, index) => ReadAsync(phase.Read, index)));
            if (generation == _generation && !token.IsCancellationRequested && completed == plan.Length)
                ReadAt = DateTimeOffset.Now;
        }
        finally
        {
            if (generation == _generation) Running = false;
        }

        async Task ReadAsync(Func<Task<bool?>> read, int index)
        {
            if (generation != _generation || token.IsCancellationRequested) return;
            var result = await read();
            if (generation != _generation || token.IsCancellationRequested || result is null) return;
            done[index] = true;
            completed++;
            if (result == false) unavailable++;
            Partial = unavailable != 0;
            Unavailable = unavailable;
            Update();
        }

        void Update()
        {
            if (generation != _generation) return;
            Activity = completed == plan.Length ? "" :
                LocalizationService.Source(plan[Array.IndexOf(done, false)].Key);
            Steps = LocalizationService.Source("SettingsPage.Steps", completed, plan.Length);
            Percent = 100 * completed / plan.Length;
            StepStates = (bool[])done.Clone();
        }
    }
}
