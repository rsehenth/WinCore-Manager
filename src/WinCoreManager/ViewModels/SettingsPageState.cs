using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;

namespace WinCoreManager.ViewModels;

public sealed partial class SettingsPageState : ObservableObject
{
    public bool TracksSession { get; private set; }
    internal void EnableSession() => TracksSession = true;
    public SettingsLoadProgress Load { get; } = new();
    public IAsyncRelayCommand RefreshCommand { get; }
    public ICommand? CancelCommand { get; set; }

    [ObservableProperty] private bool _stale;
    [ObservableProperty] private bool _writing;

    internal SettingsPageState(IAsyncRelayCommand refresh) => RefreshCommand = refresh;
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
