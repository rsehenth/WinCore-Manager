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
        var services = App.Services;
        var model = new ResidueScanViewModel(program, [], services.GetRequiredService<IResidueAnalysisService>(),
            services.GetRequiredService<ResidueCleanupPlanner>(), services.GetRequiredService<ResidueCleanupExecutor>(),
            services.GetRequiredService<IResidueQuarantineService>());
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
