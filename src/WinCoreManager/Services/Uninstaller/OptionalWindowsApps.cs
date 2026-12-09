using System.IO;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services.Startup;

namespace WinCoreManager.Services.Uninstaller;

internal sealed record OptionalAppDefinition(string Family, string Name, bool Suggested, string? StoreId = null,
    bool Review = false, bool RequiresInboxEvidence = false)
{
    internal bool CanSuggest => Suggested && !Review;
    internal string Key => Family.Split('_')[0];
    internal string DisplayName => LocalizedName ?? Name;
    internal string? LocalizedName => LocalizationService.Resources.GetString($"Optional.Name.{Key}", LocalizationService.Current.Culture);
    internal string Impact => LocalizationService.Source($"Optional.Impact.{Key}");
    internal Uri? StorePage => StoreId is null ? null : new($"https://apps.microsoft.com/detail/{StoreId}");
}

internal enum OptionalAppState { Available, NotInstalled, Unverified, Protected, Ambiguous }
public enum WindowsAppScope { CurrentUser, AllUsers, Provisioning }
internal sealed record OptionalApp(OptionalAppDefinition Definition, OptionalAppState State, InstalledProgram? Program);
internal sealed record OptionalPackage(string Family, string FullName, string Publisher, string Version, bool Eligible,
    bool IsMain = true, string? Protection = null, string? InstallLocation = null, bool Current = true,
    bool Registered = true, string[]? Provisioned = null, bool Inbox = false, bool AllUsersKnown = false,
    string? AllUsersProtection = null, string? IconIdentity = null)
{
    // Filled from the manifest on the display path only; never read from the inventory script output.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? DisplayName { get; init; }
    public string? BackgroundRuntime { get; init; }
}

public sealed record WindowsAppRow(string Family, string FullName, string Name, string Publisher, string Version,
    bool CanRemove, string? ProtectionReason, string? InstallLocation = null, bool IsMain = true,
    bool Current = true, bool Registered = true, bool Provisioned = false,
    bool CanRemoveAllUsers = false, bool CanRemoveProvisioning = false)
{
    internal string[] RegisteredNames { get; init; } = [];
    internal string[] ProvisionedNames { get; init; } = [];
    internal string? IconIdentity { get; init; }

    internal bool IsInScope(WindowsAppScope scope) => scope switch
    {
        WindowsAppScope.AllUsers => Registered,
        WindowsAppScope.Provisioning => Provisioned,
        _ => Current,
    };

    internal bool CanRemoveIn(WindowsAppScope scope) => scope switch
    {
        WindowsAppScope.AllUsers => CanRemoveAllUsers,
        WindowsAppScope.Provisioning => CanRemoveProvisioning,
        _ => CanRemove,
    };

    public override string ToString() => Name;
}

internal static class OptionalWindowsApps
{
    private const string Microsoft = "_8wekyb3d8bbwe";
    internal static readonly OptionalAppDefinition OneDrive = new("Win32.OneDrive", "Microsoft OneDrive", false);

    internal static IReadOnlyList<OptionalAppDefinition> Catalog { get; } =
    [
        new("Microsoft.MicrosoftOfficeHub" + Microsoft, "Microsoft 365 Copilot (hub)", true),
        new("Microsoft.GetHelp" + Microsoft, "Get Help", true),
        new("Microsoft.BingNews" + Microsoft, "Microsoft News", true),
        new("Microsoft.BingWeather" + Microsoft, "MSN Weather", true),
        new("Microsoft.WindowsFeedbackHub" + Microsoft, "Feedback Hub", true),
        new("Microsoft.MicrosoftSolitaireCollection" + Microsoft, "Microsoft Solitaire Collection", true),
        new("Clipchamp.Clipchamp_yxz26nhyzhsrt", "Clipchamp", true, "9P1J8S7CCWWT", Review: true),
        new("Microsoft.Todos" + Microsoft, "Microsoft To Do", true, "9NBLGGH5R558", Review: true),
        new("Microsoft.WindowsMaps" + Microsoft, "Windows Maps", true, Review: true),
        new("Microsoft.Getstarted" + Microsoft, "Get Started", true),
        new("Microsoft.MSPaint" + Microsoft, "Paint 3D", true, Review: true),
        new("Microsoft.Microsoft3DViewer" + Microsoft, "3D Viewer", true),
        new("Microsoft.SkypeApp_kzf8qxf38zg5c", "Skype", true),
        new("Microsoft.Copilot" + Microsoft, "Microsoft Copilot", true),
        new("Microsoft.PowerAutomateDesktop" + Microsoft, "Power Automate", false),
        new("Microsoft.YourPhone" + Microsoft, "Phone Link", false, "9NMPJ99VJBWV"),
        new("Microsoft.ZuneMusic" + Microsoft, "Media Player", false),
        new("Microsoft.WindowsSoundRecorder" + Microsoft, "Sound Recorder", false),
        new("Microsoft.ScreenSketch" + Microsoft, "Snipping Tool", false, "9MZ95KL8MR0L"),
        new("Microsoft.WindowsCamera" + Microsoft, "Windows Camera", false, "9WZDNCRFJBBG"),
        new("Microsoft.Windows.Photos" + Microsoft, "Microsoft Photos", false),
        new("Microsoft.Paint" + Microsoft, "Paint", false, "9PCFS5B6T72H"),
        new("Microsoft.WindowsAlarms" + Microsoft, "Windows Clock", false, "9WZDNCRFJ3PR"),
        new("Microsoft.OutlookForWindows" + Microsoft, "Outlook for Windows", false, RequiresInboxEvidence: true),
        new("MicrosoftTeams" + Microsoft, "Microsoft Teams (personal)", false),
        new("Microsoft.MicrosoftStickyNotes" + Microsoft, "Microsoft Sticky Notes", false, "9NBLGGH4QGHW"),
        new("Microsoft.GamingApp" + Microsoft, "Xbox", false, "9MV0B5HZVK9Z"),
        new("Microsoft.WindowsCalculator" + Microsoft, "Calculator", false, "9WZDNCRFHVN5"),
        new("Microsoft.WindowsNotepad" + Microsoft, "Notepad", false, "9MSMLRH6LZF3"),
        new("MicrosoftCorporationII.QuickAssist" + Microsoft, "Quick Assist", false, "9P7BP5VNWKX5"),
        new("Microsoft.ZuneVideo" + Microsoft, "Movies & TV", false),
        new("Microsoft.WindowsCommunicationsApps" + Microsoft, "Mail and Calendar", false),
        new("Microsoft.XboxApp" + Microsoft, "Xbox Console Companion", false),
        new("Microsoft.People" + Microsoft, "People", false),
    ];

    internal static OptionalAppDefinition? Find(string family) =>
        Catalog.FirstOrDefault(item => item.Family.Equals(family, StringComparison.OrdinalIgnoreCase));

    private static bool IsListed(OptionalPackage package) => package.IsMain &&
        (package.Current || package.Registered || package.Provisioned is { Length: > 0 }) &&
        MatchesFullName(package.Family, package.FullName) &&
        Find(package.Family) is { } definition && (!definition.RequiresInboxEvidence || package.Inbox);

    internal static string? ProtectionReason(OptionalPackage package)
    {
        if (!string.IsNullOrEmpty(package.Protection)) return package.Protection;
        if (!package.IsMain) return "NonMain";
        if (!package.Eligible) return "NonRemovable";
        if (Find(package.Family) is not { } definition || (definition.RequiresInboxEvidence && !package.Inbox))
            return "OutsideCatalog";
        return MatchesFullName(package.Family, package.FullName) ? null : "Identity";
    }

    internal static IReadOnlyList<WindowsAppRow> Describe(IReadOnlyList<OptionalPackage> packages)
    {
        return packages.Where(IsListed).GroupBy(package => package.Family, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var package = group.OrderByDescending(item => item.Current).ThenByDescending(item => item.Registered)
                    .ThenByDescending(item => Version.Parse(item.FullName.Split('_')[1])).First();
                var current = group.Where(item => item.Current).ToArray();
                var registered = group.Where(item => item.Registered).ToArray();
                var reason = current.Select(ProtectionReason).FirstOrDefault(value => value is not null)
                    ?? ProtectionReason(package);
                if (current.Select(item => item.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any())
                    reason ??= "Ambiguous";
                var provisioned = group.SelectMany(item => item.Provisioned ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var definition = Find(package.Family)!;
                return new WindowsAppRow(package.Family, package.FullName, definition.LocalizedName ?? package.DisplayName ?? definition.Name,
                    package.Publisher, package.Version, current.Length > 0 && reason is null, reason, package.InstallLocation,
                    Current: current.Length > 0, Registered: registered.Length > 0, Provisioned: provisioned.Length > 0,
                    CanRemoveAllUsers: registered.Length > 0 && registered.All(item => item.AllUsersKnown &&
                        item.AllUsersProtection is null && ProtectionReason(item) is null),
                    CanRemoveProvisioning: provisioned.Length > 0 && group.All(item => item.AllUsersKnown &&
                        item.AllUsersProtection is null && ProtectionReason(item) is null))
                {
                    RegisteredNames = registered.Select(item => item.FullName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    ProvisionedNames = provisioned,
                    IconIdentity = package.IconIdentity,
                };
            }).OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static IReadOnlyList<OptionalPackage> WithManifestNames(IReadOnlyList<OptionalPackage> packages,
        Func<string?, string, string?>? read = null) =>
        packages.Select(package => IsListed(package) && Find(package.Family)?.LocalizedName is null
            ? package with { DisplayName = (read ?? PackagedProgramName.Read)(package.InstallLocation, package.FullName) }
            : package).ToArray();

    internal static bool IsApprovedTarget(InstalledProgram program) =>
        program is { Kind: ProgramKind.StoreApp, IsSystemComponent: false, IsProtected: false, IsUpdate: false } &&
        program.OptionalPackageFamily is { } family && program.OptionalPackageFullName is { } full &&
        Catalog.Any(item => item.Family.Equals(family, StringComparison.OrdinalIgnoreCase)) && MatchesFullName(family, full);

    internal static bool MatchesFullName(string family, string full)
        => MatchesPackageIdentity(family, full, allowBundle: false);

    internal static bool MatchesPackageIdentity(string family, string full, bool allowBundle)
    {
        var parts = full.Split('_');
        return full.Length <= 255 && parts.Length == 5 && (parts[3].Length == 0 || allowBundle && parts[2] == "neutral" && parts[3] == "~") &&
            parts[2] is "x64" or "x86" or "arm64" or "arm" or "neutral" &&
            parts[1].All(ch => char.IsAsciiDigit(ch) || ch == '.') &&
            Version.TryParse(parts[1], out var version) && version.Revision >= 0 &&
            parts[0].All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-') &&
            parts[4].All(char.IsAsciiLetterOrDigit) &&
            $"{parts[0]}_{parts[4]}".Equals(family, StringComparison.OrdinalIgnoreCase);
    }

    internal static IReadOnlyList<OptionalApp> Classify(IReadOnlyList<OptionalPackage>? packages,
        IReadOnlyList<InstalledProgram>? programs, IUninstallPlanner planner)
    {
        var rows = Catalog.Select(def =>
        {
            if (packages is null) return new OptionalApp(def, OptionalAppState.Unverified, null);
            var matches = packages.Where(p => p.IsMain && p.Family.Equals(def.Family, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length == 0) return new(def, OptionalAppState.NotInstalled, null);
            if (matches is not [var item]) return new(def, OptionalAppState.Ambiguous, null);

            var program = new InstalledProgram
            {
                Name = def.DisplayName, Publisher = item.Publisher, DisplayVersion = item.Version,
                InstallLocation = item.InstallLocation ?? string.Empty,
                Kind = ProgramKind.StoreApp, Origin = item.FullName, IsProtected = ProtectionReason(item) is not null,
                OptionalPackageFamily = item.Family, OptionalPackageFullName = item.FullName
            };
            return new(def, IsApprovedTarget(program) ? OptionalAppState.Available : OptionalAppState.Protected, program);
        }).ToList();

        if (programs is null) rows.Add(new(OneDrive, OptionalAppState.Unverified, null));
        else
        {
            var matches = programs.Where(IsOneDrive).GroupBy(p => p.RegistryPath, StringComparer.OrdinalIgnoreCase)
                .SelectMany(group => group.DistinctBy(p => (p.UninstallString, p.DisplayVersion))).ToArray();
            if (matches is [var program])
                rows.Add(new(OneDrive, IsSignedOneDrivePlan(planner.CreatePlan(program, silentPreferred: false))
                    ? OptionalAppState.Available : OptionalAppState.Protected, program));
            else
                rows.Add(new(OneDrive, matches.Length == 0 ? OptionalAppState.NotInstalled : OptionalAppState.Ambiguous, null));
        }
        return rows;
    }

    internal static bool IsOneDrive(InstalledProgram program) =>
        program.RegistryKeyName.Equals("OneDriveSetup.exe", StringComparison.OrdinalIgnoreCase) &&
        program.Name.Equals("Microsoft OneDrive", StringComparison.OrdinalIgnoreCase) &&
        program.Publisher.Equals("Microsoft Corporation", StringComparison.OrdinalIgnoreCase) &&
        UninstallCommandSplitter.TrySeparate(program.UninstallString, out var command) &&
        Path.GetFileName(command.FileName).Equals("OneDriveSetup.exe", StringComparison.OrdinalIgnoreCase) &&
        (command.Arguments.Equals("/uninstall", StringComparison.OrdinalIgnoreCase) ||
         MachineUninstallPolicy.IsMachine(program) && command.Arguments.Equals("/uninstall /allusers", StringComparison.OrdinalIgnoreCase));

    private static bool IsSignedOneDrivePlan(UninstallPlan plan) => plan.IsExecutable &&
        plan.Method == UninstallMethod.Executable && StartupSignature.VerifiedPublisher(plan.ExecutablePath) == "Microsoft Corporation";
}

internal sealed class OptionalAppInventory(IProgramInventoryService inventory, IUninstallPlanner planner)
{
    internal async Task<IReadOnlyList<OptionalApp>> ReadOneDriveAsync(CancellationToken token)
    {
        IReadOnlyList<InstalledProgram>? programs;
        try { programs = await inventory.GetInstalledProgramsAsync(token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException)
        { programs = null; }
        return OptionalWindowsApps.Classify(null, programs, planner).Where(row => row.Definition == OptionalWindowsApps.OneDrive).ToArray();
}
}
