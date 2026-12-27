using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager;
using WinCoreManager.Models;
using WinCoreManager.Localization;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;
using WinCoreManager.Views;

namespace VisualHarness;

internal static partial class Program
{
    private static async Task CaptureRc27Ownership(MainWindow owner, string directory, string tag, double scale)
    {
        const string install = @"C:\Program Files (x86)\vMix";
        const string data = @"C:\ProgramData\vMix";
        const string vendor = @"HKEY_LOCAL_MACHINE\SOFTWARE\StudioCoast";
        var program = new InstalledProgram { Name = "vMix (fixture)" };
        var target = new PostUninstallTarget(program);
        var selectable = new[]
        {
            Item(ResidueCategory.File, install + @"\vMix64.exe", ResiduePolicyClass.Exclusive, ResiduePolicyReason.DirectOwnership),
            Item(ResidueCategory.File, install + @"\vMixEngine.dll", ResiduePolicyClass.Exclusive, ResiduePolicyReason.DirectOwnership),
            Item(ResidueCategory.File, data + @"\settings.xml", ResiduePolicyClass.AppData, ResiduePolicyReason.AppData),
            Item(ResidueCategory.File, data + @"\license.dat", ResiduePolicyClass.AppData, ResiduePolicyReason.AppData),
            Item(ResidueCategory.RegistryValue, vendor, ResiduePolicyClass.Review, ResiduePolicyReason.ExactReference, "InstallPath"),
            Item(ResidueCategory.RegistryValue, @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\Applications\vMix64.exe\shell\Open\command",
                ResiduePolicyClass.Review, ResiduePolicyReason.ExactReference, ""),
        };
        var review = new PostUninstallReview(target, selectable)
        {
            Investigation = new ResidueFileInvestigation([], [
                new("Uninstaller.Investigation.ProgramFilesX86", install, ResidueSourceState.Completed, 12, TimeSpan.Zero),
                new("Uninstaller.Investigation.ProgramData", data, ResidueSourceState.AccessDenied, 2, TimeSpan.Zero)], TimeSpan.Zero),
            NonEligibleItems =
            [
                Item(ResidueCategory.Folder, install, ResiduePolicyClass.Protected, ResiduePolicyReason.Mixed),
                Item(ResidueCategory.File, install + @"\drivers\video.sys", ResiduePolicyClass.Protected, ResiduePolicyReason.DriverUnknown),
                Item(ResidueCategory.File, data + @"\unknown.bin", ResiduePolicyClass.Inconclusive, ResiduePolicyReason.InsufficientEvidence),
                Item(ResidueCategory.RegistryKey, vendor, ResiduePolicyClass.Protected, ResiduePolicyReason.Shared),
            ],
        };
        var syntheticRules = new ResiduePathRules
        {
            WindowsDirectory = @"C:\Windows",
            ProgramFiles = @"C:\Program Files",
            ProgramFilesX86 = @"C:\Program Files (x86)",
            ProgramData = @"C:\ProgramData",
            UserProfile = @"C:\Users\Demo",
            AppDataRoaming = @"C:\Users\Demo\AppData\Roaming",
            AppDataLocal = @"C:\Users\Demo\AppData\Local",
            AppBaseDirectory = @"C:\Program Files\WinCoreManager",
        };
        var services = App.Services;
        var model = new ResidueScanViewModel(program, [], services.GetRequiredService<IResidueAnalysisService>(),
            services.GetRequiredService<ResidueCleanupPlanner>(), services.GetRequiredService<ResidueCleanupExecutor>(),
            services.GetRequiredService<IResidueQuarantineService>(), pathRules: syntheticRules)
        {
            RescanInvestigation = (_, _, _) => Task.FromResult(review),
        };
        model.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
        var window = new ResidueScanWindow(model)
        {
            Owner = owner,
            Width = Math.Min(1200, owner.ActualWidth),
            Height = Math.Min(780, owner.ActualHeight),
        };
        try
        {
            window.Show();
            await Settle(240);
            model.SelectEligible(true);
            if (model.QuarantineEntries.Count != 0)
                throw new InvalidOperationException("The capture must stay isolated from recovery data.");
            var shared = model.Rows.Single(row => row.Item.IsRegistry && row.Item.ValueName is null);
            var localizedReason = LocalizationService.Current["Uninstaller.Ownership.Reason.Shared"];
            if (shared.Justification != localizedReason)
                throw new InvalidOperationException("The shared Registry reason must use the active locale.");
            if (model.SelectedCount != 2 || model.ExecutableSelectionCount != 0)
                throw new InvalidOperationException("Bulk selection must include only the two class A fixture files.");
            ((DataGrid)window.FindName("FileResults")).SelectedItem = model.Rows.Single(row => row.Item.Location == install + @"\drivers\video.sys");
            await Settle(180);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-files.png"), scale);

            var folder = model.Rows.Single(row => row.Item.Location == install && row.Item.Category == ResidueCategory.Folder);
            model.ShowFolderContentsCommand.Execute(folder);
            if (!model.HasDirectoryFilter || !model.FilterRow(model.Rows.Single(row => row.Item.Location == install + @"\drivers\video.sys")))
                throw new InvalidOperationException("The mixed folder must expose its investigated protected child.");
            await Settle(180);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-mixed-partial.png"), scale);
            model.ClearFolderFilterCommand.Execute(null);

            var settings = model.Rows.Single(row => row.Item.Location == data + @"\settings.xml");
            var consentFrame = window.Dispatcher.InvokeAsync(async () =>
            {
                await Settle(180);
                var dialog = Application.Current.Windows.OfType<LocalizedDialog>().Single();
                try
                {
                    if (!dialog.Message.Contains(settings.Item.Policy!.Explanation, StringComparison.Ordinal))
                        throw new InvalidOperationException("The confirmation must show the localized data-loss warning.");
                    Shot((FrameworkElement)VisualTreeHelper.GetChild(dialog, 0), Path.Combine(directory, $"{tag}-consent.png"), scale);
                }
                finally
                {
                    dialog.DialogResult = true;
                }
            }, DispatcherPriority.ApplicationIdle).Task.Unwrap();
            settings.IsSelected = true;
            await consentFrame;
            if (!settings.Authorizes(settings.Item)) throw new InvalidOperationException("The confirmed data row was not selected.");
            settings.IsSelected = false;

            ((TabControl)window.FindName("ResultTabs")).SelectedIndex = 1;
            ((DataGrid)window.FindName("RegistryResults")).SelectedItem = model.Rows.Single(row => row.Item.ValueName == "");
            await Settle(180);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-registry.png"), scale);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task CaptureResidueAudit(MainWindow owner, string directory, string tag, double scale,
        bool fullFlow, bool runPerf)
    {
        const string root = @"C:\Users\Demo\AppData\Roaming\StudioFixture";
        const string cache = root + @"\Cache";
        const string logs = root + @"\Logs";
        const string buckets = cache + @"\Buckets";
        var program = new InstalledProgram
        {
            Name = "StudioFixture",
            DisplayVersion = "2.4.1",
            Publisher = "Fixture Labs",
            InstallLocation = @"C:\StudioFixture",
        };
        var snapshot = new ResidueIdentitySnapshot(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(),
            DateTimeOffset.UtcNow, "S-1-5-21-0-0-0-1000", program.Name, program.Publisher, program.DisplayVersion,
            false, Guid.Empty, 0,
            [new(ResidueIdentitySource.KnownDirectory, ResidueIdentityKind.Directory, root)],
            [new(ResidueIdentitySource.Tasks, ResidueIdentityIssue.Unavailable)]);
        var target = new PostUninstallTarget(program, program.InstallLocation) { IdentitySnapshot = snapshot };

        var selectable = new List<ResidueItem>();
        var bucketChildren = new List<string>();
        for (var i = 0; i < 40; i++)
        {
            var path = $@"{buckets}\entry_{i:D2}.bin";
            bucketChildren.Add(path);
            selectable.Add(SyntheticItem(ResidueCategory.File, path, buckets, [], ResiduePolicyClass.Inconclusive, ResiduePolicyReason.PlausibleAppData, 4096));
        }
        var cacheChildren = new List<string> { buckets };
        for (var i = 0; i < 8; i++)
        {
            var path = $@"{cache}\index_{i:D2}.db";
            cacheChildren.Add(path);
            selectable.Add(SyntheticItem(ResidueCategory.File, path, cache, [], ResiduePolicyClass.Inconclusive, ResiduePolicyReason.PlausibleAppData, 8192));
        }
        var logChildren = new List<string>();
        for (var i = 0; i < 20; i++)
        {
            var path = $@"{logs}\trace_{i:D2}.log";
            logChildren.Add(path);
            selectable.Add(SyntheticItem(ResidueCategory.File, path, logs, [], ResiduePolicyClass.Inconclusive, ResiduePolicyReason.PlausibleAppData, 2048));
        }
        var prefs = root + @"\preferences.json";
        selectable.Add(SyntheticItem(ResidueCategory.Folder, buckets, cache, bucketChildren, ResiduePolicyClass.Inconclusive, ResiduePolicyReason.PlausibleAppData, null));
        selectable.Add(SyntheticItem(ResidueCategory.Folder, cache, root, cacheChildren, ResiduePolicyClass.Inconclusive, ResiduePolicyReason.PlausibleAppData, null));
        selectable.Add(SyntheticItem(ResidueCategory.Folder, logs, root, logChildren, ResiduePolicyClass.Inconclusive, ResiduePolicyReason.PlausibleAppData, null));
        selectable.Add(SyntheticItem(ResidueCategory.File, prefs, root, [], ResiduePolicyClass.Inconclusive, ResiduePolicyReason.PlausibleAppData, 1024));

        var nonEligible = new List<ResidueItem>
        {
            SyntheticItem(ResidueCategory.Folder, root, null,
                [cache, logs, prefs, root + @"\avatar.png", root + @"\banner.jpg", root + @"\notes.txt", root + @"\config.bak", root + @"\LinkedMedia", root + @"\active-plugin.dll"],
                ResiduePolicyClass.Protected, ResiduePolicyReason.Mixed, null),
            SyntheticItem(ResidueCategory.File, root + @"\avatar.png", root, [], ResiduePolicyClass.Protected, ResiduePolicyReason.Personal, 18432),
            SyntheticItem(ResidueCategory.File, root + @"\banner.jpg", root, [], ResiduePolicyClass.Protected, ResiduePolicyReason.Personal, 65536),
            SyntheticItem(ResidueCategory.File, root + @"\notes.txt", root, [], ResiduePolicyClass.Protected, ResiduePolicyReason.Personal, 512),
            SyntheticItem(ResidueCategory.File, root + @"\config.bak", root, [], ResiduePolicyClass.Protected, ResiduePolicyReason.Personal, 2048),
            SyntheticItem(ResidueCategory.Folder, root + @"\LinkedMedia", root, [], ResiduePolicyClass.Protected, ResiduePolicyReason.Indirect, null, ResidueInspectionFlags.Indirect),
            SyntheticItem(ResidueCategory.File, root + @"\active-plugin.dll", root, [], ResiduePolicyClass.Unavailable, ResiduePolicyReason.InUse, null, ResidueInspectionFlags.InUse),
        };

        var review = new PostUninstallReview(target, selectable)
        {
            AbsenceVerified = true,
            NonEligibleItems = nonEligible,
            Investigation = new ResidueFileInvestigation([], [
                new("Uninstaller.Investigation.Installation", program.InstallLocation, ResidueSourceState.Completed, 2, TimeSpan.FromMilliseconds(3)),
                new("Uninstaller.Investigation.Snapshot", null, ResidueSourceState.Partial, 12, TimeSpan.FromMilliseconds(8)),
                new("Uninstaller.Investigation.Roaming", @"C:\Users\Demo\AppData\Roaming", ResidueSourceState.Completed, 79, TimeSpan.FromMilliseconds(18)),
            ], TimeSpan.FromMilliseconds(29)),
        };

        var syntheticRules = new ResiduePathRules
        {
            WindowsDirectory = @"C:\Windows",
            ProgramFiles = @"C:\Program Files",
            ProgramFilesX86 = @"C:\Program Files (x86)",
            ProgramData = @"C:\ProgramData",
            UserProfile = @"C:\Users\Demo",
            AppDataRoaming = @"C:\Users\Demo\AppData\Roaming",
            AppDataLocal = @"C:\Users\Demo\AppData\Local",
            AppBaseDirectory = @"C:\Program Files\WinCoreManager",
        };
        var services = App.Services;
        var model = new ResidueScanViewModel(program, [], services.GetRequiredService<IResidueAnalysisService>(),
            services.GetRequiredService<ResidueCleanupPlanner>(), services.GetRequiredService<ResidueCleanupExecutor>(),
            services.GetRequiredService<IResidueQuarantineService>(), pathRules: syntheticRules)
        {
            RescanInvestigation = (_, _, _) => Task.FromResult(review),
        };
        model.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
        var window = new ResidueScanWindow(model)
        {
            Owner = owner,
            Width = Math.Min(1160, owner.ActualWidth),
            Height = Math.Min(760, owner.ActualHeight),
        };
        try
        {
            window.Show();
            await Settle(300);
            Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-initial.png"), scale);

            if (fullFlow)
            {
                var rootRow = model.Rows.Single(r => r.Location == root);
                model.ShowFolderContentsCommand.Execute(rootRow);
                await Settle(220);
                Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-folder-contents.png"), scale);

                model.ReviewStatusFilterIndex = 2; // Protected and blocked
                await Settle(220);
                Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-blocked-filter.png"), scale);
                model.ReviewStatusFilterIndex = 0;
                model.ClearFolderFilterCommand.Execute(null);
                ((DataGrid)window.FindName("FileResults")).SelectedItem = rootRow;
                await Settle(180);

                var confirmTask = window.Dispatcher.InvokeAsync(async () =>
                {
                    await Settle(220);
                    var dialog = Application.Current.Windows.OfType<LocalizedDialog>().Single();
                    try
                    {
                        Shot((FrameworkElement)VisualTreeHelper.GetChild(dialog, 0), Path.Combine(directory, $"{tag}-confirm-folder.png"), scale);
                    }
                    finally
                    {
                        dialog.DialogResult = true;
                    }
                }, DispatcherPriority.ApplicationIdle).Task.Unwrap();
                model.SelectFolderEligibleCommand.Execute(rootRow);
                await confirmTask;
                await Settle(220);
                Shot((FrameworkElement)window.Content, Path.Combine(directory, $"{tag}-selected.png"), scale);

                var manualDialogTask = window.Dispatcher.InvokeAsync(async () =>
                {
                    await Settle(220);
                    var dialog = Application.Current.Windows.OfType<LocalizedDialog>().Single();
                    try
                    {
                        Shot((FrameworkElement)VisualTreeHelper.GetChild(dialog, 0), Path.Combine(directory, $"{tag}-manual-review-dialog.png"), scale);
                    }
                    finally
                    {
                        dialog.DialogResult = false;
                    }
                }, DispatcherPriority.ApplicationIdle).Task.Unwrap();
                await model.StartManualFolderReviewCommand.ExecuteAsync(rootRow);
                await manualDialogTask;
            }
        }
        finally
        {
            window.Close();
        }

        if (runPerf)
        {
            MeasureLargeFolderPerformance(directory);
        }
    }

    private static void MeasureLargeFolderPerformance(string directory)
    {
        var tempRoot = Path.Combine(@"D:\Testes\Temp\WinCoreManager", "residue-perf-" + Guid.NewGuid().ToString("N"));
        try
        {
            var roaming = Directory.CreateDirectory(Path.Combine(tempRoot, "Users", "Demo", "AppData", "Roaming")).FullName;
            var local = Directory.CreateDirectory(Path.Combine(tempRoot, "Users", "Demo", "AppData", "Local")).FullName;
            var appDir = Directory.CreateDirectory(Path.Combine(roaming, "LargeFixtureApp")).FullName;
            const int subfolderCount = 25;
            const int filesPerFolder = 100; // 2,500 files + 25 subfolders + 5 protected leaves + 1 root = 2,531 items
            for (var d = 0; d < subfolderCount; d++)
            {
                var sub = Directory.CreateDirectory(Path.Combine(appDir, $"chunk_{d:D2}")).FullName;
                for (var f = 0; f < filesPerFolder; f++)
                    File.WriteAllText(Path.Combine(sub, $"item_{f:D3}.bin"), "x");
            }
            for (var p = 0; p < 5; p++)
                File.WriteAllText(Path.Combine(appDir, $"keep_{p}.pdf"), "personal");

            var rules = new ResiduePathRules
            {
                WindowsDirectory = Path.Combine(tempRoot, "Windows"),
                ProgramFiles = Path.Combine(tempRoot, "Program Files"),
                ProgramFilesX86 = Path.Combine(tempRoot, "Program Files (x86)"),
                ProgramData = Path.Combine(tempRoot, "ProgramData"),
                UserProfile = Path.Combine(tempRoot, "Users", "Demo"),
                AppDataRoaming = roaming,
                AppDataLocal = local,
                AppBaseDirectory = Path.Combine(tempRoot, "WinCore"),
            };
            var prog = new InstalledProgram
            {
                Name = "LargeFixtureApp",
                Publisher = "PerfLabs",
                DisplayVersion = "1.0",
                RegistryPath = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\LargeFixtureApp",
                RegistryKeyName = "LargeFixtureApp",
                Is64Bit = true,
            };
            using var dirHandle = ResidueFileGuard.OpenCleanupFile(appDir, deleting: false);
            var dirId = ResidueFileGuard.ReadCleanupDirectoryIdentity(dirHandle, appDir);
            var snapshot = new ResidueIdentitySnapshot(ResidueIdentitySnapshot.CurrentVersion, Guid.NewGuid(),
                DateTimeOffset.UtcNow, WinCoreManager.Services.WindowsSessionCapabilities.CurrentUserSid(),
                prog.Name, prog.Publisher, "1.0", false, Guid.Empty, 0,
                [new(ResidueIdentitySource.KnownDirectory, ResidueIdentityKind.Directory, appDir) { DirectoryIdentity = dirId }], []);
            var target = new PostUninstallTarget(prog) { IdentitySnapshot = snapshot };

            var swScan = System.Diagnostics.Stopwatch.StartNew();
            var investigation = new ResidueFileInvestigator(rules, []).Scan(target, [], null, default);
            swScan.Stop();

            var swPolicy = System.Diagnostics.Stopwatch.StartNew();
            var policy = new ResidueOwnershipPolicy(target, rules, investigation, snapshot.OwnerSid,
                absenceVerified: true, installedOrOtherVersion: false, DateTimeOffset.UtcNow);
            var decisions = policy.ClassifyFiles(null, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            var items = investigation.Candidates.Select(c => c.ToReviewItem(policy: decisions[c.Path])).ToArray();
            swPolicy.Stop();

            var review = new PostUninstallReview(target, items.Where(i => i.Policy?.CanSelect == true).ToArray())
            {
                AbsenceVerified = true,
                Investigation = investigation,
                NonEligibleItems = items.Where(i => i.Policy?.CanSelect != true).ToArray(),
            };
            var services = App.Services;
            var vm = new ResidueScanViewModel(prog, [], services.GetRequiredService<IResidueAnalysisService>(),
                services.GetRequiredService<ResidueCleanupPlanner>(), services.GetRequiredService<ResidueCleanupExecutor>(),
                services.GetRequiredService<IResidueQuarantineService>())
            {
                ConfirmFolderEligibleConsent = (_, _, _, _) => true,
            };
            var swVm = System.Diagnostics.Stopwatch.StartNew();
            vm.InitializePostUninstallReview(review, _ => Task.FromResult(review), null);
            swVm.Stop();

            var rootRow = vm.Rows.Single(r => r.Location.Equals(appDir, StringComparison.OrdinalIgnoreCase));
            var swFilter = System.Diagnostics.Stopwatch.StartNew();
            vm.ReviewStatusFilterIndex = 2;
            var blockedShown = vm.Rows.Count(r => vm.FilterRow(r));
            vm.ReviewStatusFilterIndex = 0;
            swFilter.Stop();

            var swSelect = System.Diagnostics.Stopwatch.StartNew();
            vm.SelectFolderEligibleCommand.Execute(rootRow);
            swSelect.Stop();

            var metrics = new
            {
                totalItems = items.Length,
                eligibleItems = review.Items.Count,
                blockedItems = review.NonEligibleItems.Count,
                blockedShownInFilter = blockedShown,
                selectedContained = rootRow.ContainedSelectedCount,
                scanMs = Math.Round(swScan.Elapsed.TotalMilliseconds, 1),
                policyMs = Math.Round(swPolicy.Elapsed.TotalMilliseconds, 1),
                viewModelInitAndRegroupMs = Math.Round(swVm.Elapsed.TotalMilliseconds, 1),
                filterBlockedMs = Math.Round(swFilter.Elapsed.TotalMilliseconds, 1),
                selectFolderEligibleMs = Math.Round(swSelect.Elapsed.TotalMilliseconds, 1),
            };
            File.WriteAllText(Path.Combine(directory, "perf-metrics.json"),
                System.Text.Json.JsonSerializer.Serialize(metrics, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static ResidueItem SyntheticItem(ResidueCategory category, string location, string? parent,
        IReadOnlyList<string> children, ResiduePolicyClass classification, ResiduePolicyReason reason, long? length,
        ResidueInspectionFlags flags = ResidueInspectionFlags.None)
    {
        var selectable = classification is ResiduePolicyClass.Exclusive or ResiduePolicyClass.AppData or ResiduePolicyClass.Review ||
            classification == ResiduePolicyClass.Inconclusive && reason is ResiduePolicyReason.PlausibleAppData or ResiduePolicyReason.PlausibleName;
        var identity = classification == ResiduePolicyClass.Exclusive ? ResidueConfidence.High : ResidueConfidence.Low;
        var risk = classification switch
        {
            ResiduePolicyClass.Exclusive => ResidueRemovalRisk.Routine,
            ResiduePolicyClass.Review => ResidueRemovalRisk.Integration,
            ResiduePolicyClass.AppData or ResiduePolicyClass.Inconclusive when selectable => ResidueRemovalRisk.DataLoss,
            _ => ResidueRemovalRisk.Blocked,
        };
        var policy = new ResiduePolicyDecision(classification, identity,
            classification is ResiduePolicyClass.Exclusive or ResiduePolicyClass.AppData or ResiduePolicyClass.Review
                ? ResidueOwnership.Exclusive : ResidueOwnership.Unknown,
            risk, reason, selectable ? ResidueOwnershipPolicy.Stamp(new { location, classification, reason }) : null,
            DateTimeOffset.UtcNow.AddHours(1));
        var evidence = new ResidueCandidateEvidence(location, category,
            category == ResidueCategory.Folder ? ResidueContentKind.Directory : ResidueContentKind.Unknown,
            "StudioFixture", Guid.Empty, null, parent, children,
            [new("Uninstaller.Investigation.Snapshot", ResidueDiscoveryBasis.HistoricalPath, location)],
            flags, length, null, null,
            category == ResidueCategory.Folder ? new CleanupDirectoryIdentity(1, (ulong)Math.Abs(location.GetHashCode()) + 1, 1, 1) : null, null);
        return evidence.ToReviewItem(policy: policy);
    }

    private static ResidueItem Item(ResidueCategory category, string location, ResiduePolicyClass classification,
        ResiduePolicyReason reason, string? valueName = null)
    {
        var selectable = classification is ResiduePolicyClass.Exclusive or ResiduePolicyClass.AppData or ResiduePolicyClass.Review;
        var identity = selectable ? ResidueConfidence.High : ResidueConfidence.Low;
        var risk = classification switch
        {
            ResiduePolicyClass.Exclusive => ResidueRemovalRisk.Routine,
            ResiduePolicyClass.Review => ResidueRemovalRisk.Integration,
            ResiduePolicyClass.AppData => ResidueRemovalRisk.DataLoss,
            _ => ResidueRemovalRisk.Blocked,
        };
        return new ResidueItem
        {
            Id = Guid.NewGuid(), Location = location, Category = category, Confidence = identity,
            ValueName = valueName, ValueType = valueName is null ? null : "REG_SZ",
            Investigation = category is ResidueCategory.File or ResidueCategory.Folder
                ? new ResidueCandidateEvidence(location, category,
                    category == ResidueCategory.Folder ? ResidueContentKind.Directory : location.EndsWith("settings.xml", StringComparison.OrdinalIgnoreCase)
                        ? ResidueContentKind.Configuration : location.EndsWith("license.dat", StringComparison.OrdinalIgnoreCase)
                            ? ResidueContentKind.License : ResidueContentKind.Unknown,
                    "vMix", Guid.Empty, null, null, [], [], ResidueInspectionFlags.None,
                    category == ResidueCategory.File ? 2048 : null, null, null, null, null) : null,
            RegistryInvestigation = category == ResidueCategory.RegistryValue
                ? new RegistryInvestigationFinding(new(true, null, RegistryInvestigationView.Registry64),
                    RegistryInvestigationSource.Software, location["HKEY_LOCAL_MACHINE\\".Length..],
                    @"\REGISTRY\MACHINE\" + location["HKEY_LOCAL_MACHINE\\".Length..], 0,
                    valueName, "REG_SZ", null, [RegistryAssociationBasis.Directory], null) : null,
            Policy = new(classification, identity, selectable ? ResidueOwnership.Exclusive : ResidueOwnership.Unknown,
                risk, reason, selectable ? ResidueOwnershipPolicy.Stamp(new { location, valueName, classification }) : null,
                DateTimeOffset.UtcNow.AddHours(1)),
        };
    }
}
