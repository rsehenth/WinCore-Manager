using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;

namespace WinCoreManager.ViewModels;

public enum WindowsSettingsSection { Overview, System, Privacy, Services, Security, History }

// Sections that combine both view models; distinct types so each gets its own view.
public sealed record WindowsSettingsOverview(WindowsSettingsViewModel Host);
public sealed record WindowsSettingsSecurity(WindowsSettingsViewModel Host);

/// <summary>
/// Single sidebar module for the former Tweaks and Privacy pages. Each keeps its own view model, services,
/// backups and history identifiers; this only routes the sections and their read lifecycle.
/// </summary>
public sealed partial class WindowsSettingsViewModel : ViewModelBase
{
    // Tab indexes of the hosted privacy view.
    private const int SecurityTab = 0, ServicesTab = 3, HistoryTab = 4;
    private int _privacyTab = 1;
    private bool _active;
    private bool _privacyShown;

    public WindowsSettingsViewModel(TweaksViewModel tweaks, PrivacyViewModel? privacy)
    {
        Tweaks = tweaks;
        Privacy = privacy;
        Overview = new(this);
        Security = new(this);
        Title = LocalizationService.Source("WindowsSettings.Title");
        if (privacy is null) return;
        privacy.Presentation.PropertyChanged += OnPrivacyViewChanged;
        tweaks.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TweaksViewModel.IsChanging) && !tweaks.IsChanging) _ = privacy.ReloadHistoryAsync();
        };
    }

    public TweaksViewModel Tweaks { get; }
    public PrivacyViewModel? Privacy { get; }
    public WindowsSettingsOverview Overview { get; }
    public WindowsSettingsSecurity Security { get; }
    public bool IsHistory => Section == WindowsSettingsSection.History;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SectionIndex), nameof(Content), nameof(IsHistory))]
    private WindowsSettingsSection _section;

    public int SectionIndex
    {
        get => (int)Section;
        set { if (value >= 0) Section = (WindowsSettingsSection)value; }
    }

    public object Content => Section switch
    {
        WindowsSettingsSection.Overview => Overview,
        WindowsSettingsSection.System => Tweaks,
        WindowsSettingsSection.Security => Security,
        _ => Privacy?.Presentation ?? (object)Overview,
    };

    [RelayCommand]
    private void OpenSection(WindowsSettingsSection section) => Section = section;

    partial void OnSectionChanged(WindowsSettingsSection value)
    {
        int? tab = value switch
        {
            WindowsSettingsSection.Privacy => _privacyTab,
            WindowsSettingsSection.Services => ServicesTab,
            WindowsSettingsSection.Security => SecurityTab,
            WindowsSettingsSection.History => HistoryTab,
            _ => null,
        };
        if (Privacy is { } privacy && tab is { } index) privacy.Presentation.SelectedTab = index;
        if (_active) Activate();
    }

    // A finding (or any other link inside the privacy view) moves the module to the matching section.
    private void OnPrivacyViewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PrivacyPresentation.SelectedTab) || sender is not PrivacyPresentation view) return;
        if (view.SelectedTab is 1 or 2) _privacyTab = view.SelectedTab;
        Section = view.SelectedTab switch
        {
            SecurityTab => WindowsSettingsSection.Security,
            ServicesTab => WindowsSettingsSection.Services,
            HistoryTab => WindowsSettingsSection.History,
            _ => WindowsSettingsSection.Privacy,
        };
    }

    /// <summary>Starts only what the current section shows; finished reads are reused.</summary>
    internal void Activate()
    {
        _active = true;
        if (Section is WindowsSettingsSection.System or WindowsSettingsSection.Security or WindowsSettingsSection.History)
            _ = Tweaks.OpenAsync();
        else Tweaks.SuspendQueries();
        // Opened once on entry: moving between privacy sections must not start another read.
        if (Section == WindowsSettingsSection.System) LeavePrivacy();
        else if (!_privacyShown && Privacy is { } privacy)
        {
            _privacyShown = true;
            privacy.Open();
        }
    }

    internal void Deactivate()
    {
        _active = false;
        Tweaks.SuspendQueries();
        LeavePrivacy();
    }

    private void LeavePrivacy()
    {
        _privacyShown = false;
        Privacy?.Leave();
    }

    /// <summary>Window minimized or hidden while the module is the current page.</summary>
    internal void SetVisible(bool visible)
    {
        if (visible) Activate();
        else
        {
            Tweaks.SuspendQueries();
            if (Privacy?.Page.TracksSession == true) LeavePrivacy();
        }
    }
}
