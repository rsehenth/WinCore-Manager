using WinCoreManager.Localization;
using System.Reflection;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.SelfUpdate;

namespace WinCoreManager.ViewModels;

public partial class AboutViewModel : ViewModelBase
{
    private readonly IExternalNavigation _external;

    public string AppName { get; }
    public string AppVersion { get; }
    public string Platform => $"Windows · {RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";
    public string RepositoryText => $"github.com/{GitHubReleases.OfficialRepository}";
    public int RecommendedAppCount => EssentialAppCatalog.Apps.Count;
    public string? BuildChannel => GitHubReleases.IsPublishedBuild ? LocalizationService.Source("About.Published")
        : AppVersion.Contains("-rc.", StringComparison.Ordinal) ? null : LocalizationService.Source("About.Development");
    public string AuthorName => "Lucas Sehnem";
    public string AuthorProfileText => "github.com/rsehenth";
    public string OfficialSiteUrl => WindowsExternalNavigation.OfficialSite.AbsoluteUri;
    [ObservableProperty] private string _linkMessage = "";

    public AboutViewModel(IExternalNavigation external)
    {
        _external = external;
        var assembly = typeof(AboutViewModel).Assembly;
        AppName = assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "WinCore Manager";
        AppVersion = GitHubReleases.InstalledVersion.ToString();
        Title = LocalizationService.Source("Message.About");
    }

    [RelayCommand]
    private void OpenFixMyPc() => Open(WindowsExternalNavigation.FixMyPc);

    [RelayCommand]
    private void OpenOfficialSite() => Open(WindowsExternalNavigation.OfficialSite);

    [RelayCommand]
    private void OpenAuthor() => Open(WindowsExternalNavigation.AuthorProfile);

    [RelayCommand]
    private void OpenRepository() => Open(new Uri("https://" + RepositoryText));

    private void Open(Uri destination)
    {
        LinkMessage = _external.OpenWeb(destination) ? "" : LocalizationService.Source("Message.CouldNotOpenTheDefaultBrowser");
    }
}
