using WinCoreManager.Localization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Views;

public partial class ResidueScanWindow : Window
{
    private readonly ResidueScanViewModel _viewModel;
    private bool _recoveryOnly;

    internal ResidueScanWindow(ResidueScanViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        MaxWidth = SystemParameters.WorkArea.Width;
        MaxHeight = SystemParameters.WorkArea.Height;
        SourceInitialized += (_, _) => Helpers.WindowEffects.Apply(this);
        DataContext = viewModel;
        ResultDetails.DataContext = null;
        Loaded += OnLoaded;
        Closing += OnClosing;
        _viewModel.ConfirmAdditionalConsent = row => LocalizedDialog.Confirm(this,
            LocalizationService.Current["Uninstaller.Ownership.ConfirmTitle"],
            LocalizationService.Current.Format("Uninstaller.Ownership.ConfirmBody", row.Location, row.ConsentExplanation), symbol: "attention");
        _viewModel.ConfirmFolderEligibleConsent = (folder, eligibleCount, blockedCount, hasInconclusive) =>
        {
            var loc = LocalizationService.Current;
            var body = loc.Format(
                hasInconclusive ? "Uninstaller.Review.ConfirmFolderEligibleBodyInconclusive" : "Uninstaller.Review.ConfirmFolderEligibleBody",
                folder, eligibleCount, blockedCount);
            if (_viewModel.FindFolderRow(folder) is { } folderRow)
            {
                if (folderRow.HasIncompleteContent)
                    body += "\n\n" + loc["Uninstaller.Review.FolderIncompleteConfirmNote"];
                if (folderRow.BlockingItems.Count > 0)
                    body += "\n\n" + loc["Uninstaller.Review.FolderBlockerSummaryConfirm"] + "\n" +
                        string.Join("\n", folderRow.BlockingItems);
            }
            return LocalizedDialog.Confirm(this, loc["Uninstaller.Review.ConfirmFolderEligibleTitle"], body, symbol: "folder+inspect");
        };
        _viewModel.ConfirmManualFolderReview = row =>
        {
            var loc = LocalizationService.Current;
            var stillBlocked = row.ContainedWindowsBlockedCount + row.ContainedCriticalBlockedCount;
            var unlockable = Math.Max(1, row.ContainedWinCoreBlockedCount + row.ContainedManualCount);
            var body = loc.Format("Uninstaller.Review.ManualFolderReviewBody", row.Item.Location, unlockable, stillBlocked);
            if (row.HasIncompleteContent)
                body += "\n\n" + loc["Uninstaller.Review.FolderIncompleteConfirmNote"];
            return LocalizedDialog.Confirm(this, loc["Uninstaller.Review.ManualFolderReviewTitle"], body, symbol: "attention");
        };
        Closed += (_, _) =>
        {
            _viewModel.ConfirmAdditionalConsent = null;
            _viewModel.ConfirmFolderEligibleConsent = null;
            _viewModel.ConfirmManualFolderReview = null;
            _viewModel.ClearSelectionCommand.Execute(null);
        };
    }

    // Fechar durante a limpeza apenas solicita o cancelamento; o item em andamento termina e é registrado.
    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_viewModel.IsCleaning)
        {
            e.Cancel = true;
            _viewModel.CancelCommand.Execute(null);
        }
        else if (_viewModel.RestoreCommand.IsRunning)
        {
            e.Cancel = true;
        }
    }

    /// <summary>
    /// Abre a análise de resíduos para um programa (pós-desinstalação ou informado manualmente).
    /// Modal: impede limpeza e desinstalação simultâneas.
    /// </summary>
    public static void Show(Window owner, InstalledProgram program, IReadOnlyList<InstalledProgram> allPrograms)
    {
        ShowModel(owner, CreateModel(program, allPrograms));
    }

    internal static void ShowIdentitySnapshot(Window owner, ResidueIdentitySnapshot snapshot, string? limitation = null)
    {
        var program = new InstalledProgram { Name = snapshot.Name, DisplayVersion = snapshot.DisplayVersion ?? "",
            Publisher = snapshot.Publisher ?? "" };
        var target = new PostUninstallTarget(program) { IdentitySnapshot = snapshot };
        var review = new PostUninstallReview(target, [], limitation ?? "Uninstaller.Residue.SavedIdentity")
        {
            NonEligibleItems = snapshot.Observations
                .Where(item => item.IsDirectory.HasValue || item.Kind is ResidueIdentityKind.RegistryKey or ResidueIdentityKind.RegistryValue)
                .DistinctBy(item => (item.Location.ToUpperInvariant(), item.Kind, item.Is64BitView, item.ValueName?.ToUpperInvariant()))
                .Select(item => new ResidueItem
                {
                    Id = Guid.NewGuid(),
                    Category = item.Kind switch
                    {
                        ResidueIdentityKind.Directory => ResidueCategory.Folder,
                        ResidueIdentityKind.RegistryKey => ResidueCategory.RegistryKey,
                        ResidueIdentityKind.RegistryValue => ResidueCategory.RegistryValue,
                        _ => ResidueCategory.File,
                    },
                    Location = item.Location,
                    Confidence = ResidueConfidence.Low,
                    Is64BitView = item.Is64BitView,
                    ValueName = item.ValueName,
                    Justifications = [LocalizationService.Source("Uninstaller.Residue.SavedObservation")],
                }).ToArray(),
        };
        var viewModel = CreateModel(program, []);
        viewModel.InitializePostUninstallReview(review, _ => Task.FromResult(review), reserve: null);
        ShowModel(owner, viewModel);
    }

    internal static PostUninstallCleanupOutcome ShowPostUninstall(Window owner, PostUninstallReview review, UninstallersViewModel uninstaller)
    {
        if (review.Items.Count == 0 && review.NonEligibleItems.Count == 0 && review.Investigation is null && review.RegistryInvestigation is null)
            return new PostUninstallCleanupOutcome();
        var viewModel = CreateModel(review.Target.Program, []);
        viewModel.InitializePostUninstallReview(review,
            token => uninstaller.RevalidatePostUninstallAsync(review.Target, token), uninstaller.TryReservePackageChange);
        viewModel.RescanInvestigation = uninstaller.RescanPostUninstallAsync;
        try { ShowModel(owner, viewModel); }
        finally { review.Target.RegistryPruning.Clear(); }
        return viewModel.GetSessionOutcome();
    }

    internal static PostUninstallCleanupOutcome ShowPostUninstallBatch(Window owner,
        IReadOnlyList<PostUninstallReview> reviews, UninstallersViewModel uninstaller)
    {
        if (reviews.Count == 0 || reviews.All(r => r.Items.Count == 0 && r.NonEligibleItems.Count == 0 && r.Investigation is null && r.RegistryInvestigation is null))
            return new PostUninstallCleanupOutcome();
        if (reviews.Count == 1)
            return ShowPostUninstall(owner, reviews[0], uninstaller);
        var viewModel = CreateModel(reviews[0].Target.Program, []);
        viewModel.InitializePostUninstallBatchReview(reviews,
            (target, token) => uninstaller.RevalidatePostUninstallAsync(target, token), uninstaller.TryReservePackageChange);
        viewModel.RescanInvestigation = uninstaller.RescanPostUninstallAsync;
        try { ShowModel(owner, viewModel); }
        finally
        {
            foreach (var review in reviews) review.Target.RegistryPruning.Clear();
        }
        return viewModel.GetSessionOutcome();
    }

    private static ResidueScanViewModel CreateModel(InstalledProgram program, IReadOnlyList<InstalledProgram> allPrograms) =>
        new(
            program,
            allPrograms,
            App.Services.GetRequiredService<IResidueAnalysisService>(),
            App.Services.GetRequiredService<ResidueCleanupPlanner>(),
            App.Services.GetRequiredService<ResidueCleanupExecutor>(),
            App.Services.GetRequiredService<IResidueQuarantineService>(),
            pathRules: App.Services.GetRequiredService<ResiduePathRules>(),
            recycleRemover: App.Services.GetRequiredService<IResidueRecycleRemover>())
        {
            SelectiveExecution = App.Services.GetRequiredService<SelectiveResidueExecution>(),
            Sounds = App.Services.GetRequiredService<Services.Sounds.ISoundService>(),
            Notifications = App.Services.GetService<Services.Notifications.IOperationNotificationService>(),
        };

    internal static void ShowSelectiveRecovery(Window owner, string name, TryReserveOperation? reserve)
    {
        var model = CreateModel(new InstalledProgram { Name = name }, []);
        model.ReserveRecovery = reserve;
        var window = new ResidueScanWindow(model) { Owner = owner, _recoveryOnly = true };
        window.ResultTabs.Visibility = Visibility.Collapsed;
        window.QuarantinePanel.IsExpanded = true;
        window.Title = LocalizationService.Source("History.RecoverResidues");
        window.ShowDialog();
    }

    private static void ShowModel(Window owner, ResidueScanViewModel viewModel)
    {
        var window = new ResidueScanWindow(viewModel)
        {
            Owner = owner,
        };
        if (viewModel.IsPostUninstallReview)
        {
            window.MaxWidth = window.Width = Math.Min(window.MaxWidth, owner.ActualWidth);
            window.MinHeight = Math.Min(window.MinHeight, owner.ActualHeight);
            window.MaxHeight = window.Height = Math.Min(window.MaxHeight, owner.ActualHeight);
        }
        viewModel.ConfirmHandler = request => Task.FromResult(ShowConfirmation(window, request));
        viewModel.AskOverwriteHandler = entry => Task.FromResult(AskOverwrite(window, entry));
        viewModel.OpenLocationHandler = path => Task.FromResult(AskOpenLocation(window, path));
        window.ShowDialog();
    }

    /// <summary>Oferta de remoção manual: abre o local no Explorador quando a remoção não foi possível.</summary>
    private static bool AskOpenLocation(Window owner, string path) =>
        LocalizedDialog.Confirm(owner,
            LocalizationService.Source("Message.Supervised.OpenLocationTitle"),
            LocalizationService.Source("Message.Supervised.OpenLocationMessage0", path), symbol: "external")
        && App.Services.GetRequiredService<IExternalNavigation>().OpenFileLocation(path);

    private static bool ShowConfirmation(Window owner, ResidueCleanupConfirmationRequest request) =>
        ResidueCleanupConfirmDialog.Show(owner, request);

    private static bool AskOverwrite(Window owner, QuarantineEntry entry) => LocalizedDialog.Confirm(owner,
        LocalizationService.Source("Message.RestoreFromQuarantine"),
        LocalizationService.Source("Message.AnItemAlreadyExistsAtTheOriginalLocation2", entry.OriginalPath), symbol: "archive+restore");

    private void OnResultTabChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, ResultTabs) || _viewModel is null) return;
        _viewModel.ShowRegistryTab(ResultTabs.SelectedIndex == 1);
        UpdateResultDetails();
    }

    private void OnResultSelected(object sender, SelectionChangedEventArgs e)
    {
        UpdateResultDetails();
        if (sender is DataGrid grid && _viewModel is not null)
        {
            _viewModel.SelectedResidueRow = grid.SelectedItem as ResidueItemRow;
        }
    }

    private void OnFileRowDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Headers, scroll bars and two quick clicks on a selection checkbox also raise this event.
        if (e.OriginalSource is DependencyObject source && !IsInCheckBox(source) &&
            ItemsControl.ContainerFromElement(FileResults, source) is DataGridRow { Item: ResidueItemRow { CanShowChildren: true } folder } &&
            _viewModel.ShowFolderContentsCommand.CanExecute(folder))
        {
            _viewModel.ShowFolderContentsCommand.Execute(folder);
        }
    }

    private static bool IsInCheckBox(DependencyObject? element)
    {
        while (element is System.Windows.Media.Visual and not DataGridCell)
        {
            if (element is CheckBox) return true;
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    private void UpdateResultDetails()
    {
        if (ResultDetails is null || ResultTabs is null) return;
        var grid = ResultTabs.SelectedIndex == 1 ? RegistryResults : FileResults;
        ResultDetails.DataContext = grid?.SelectedItem as ResidueItemRow;
        ResultDetails.IsExpanded = ResultDetails.DataContext is not null;
        ResultDetails.Visibility = ResultDetails.IsExpanded ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyResiduePath(object sender, RoutedEventArgs e)
    {
        if (ResultDetails.DataContext is not ResidueItemRow row) return;
        CopyPath(row.Item.Location);
    }

    private void CopyPhysicalRegistryPath(object sender, RoutedEventArgs e)
    {
        if (ResultDetails.DataContext is ResidueItemRow { Item.RegistryInvestigation: { } finding })
            CopyPath(finding.DisplayPhysical());
    }

    private void CopyPath(string path)
    {
        try { Clipboard.SetText(path); }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            LocalizedDialog.Inform(this, LocalizationService.Source("Uninstaller.Review.CopyPath"),
                LocalizationService.Source("Uninstaller.Review.CopyFailed"), symbol: "failure");
        }
    }

    private void OpenResidueLocation(object sender, RoutedEventArgs e)
    {
        if (ResultDetails.DataContext is not ResidueItemRow row || row.Item.IsRegistry) return;
        var navigation = App.Services.GetRequiredService<IExternalNavigation>();
        var opened = row.Item.Category == ResidueCategory.Folder
            ? navigation.OpenFolder(row.Item.Location)
            : navigation.OpenFileLocation(row.Item.Location);
        if (!opened)
            LocalizedDialog.Inform(this, LocalizationService.Source("Uninstaller.Review.OpenLocation"),
                LocalizationService.Source("Uninstaller.Review.OpenFailed"), symbol: "failure");
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var showProgram = _viewModel.ShowProgramColumn ? Visibility.Visible : Visibility.Collapsed;
        FileProgramColumn.Visibility = showProgram;
        RegistryProgramColumn.Visibility = showProgram;
        if (_viewModel.IsPostUninstallReview && _viewModel.FileCount == 0 && _viewModel.RegistryCount > 0)
            ResultTabs.SelectedIndex = 1;
        _viewModel.ShowRegistryTab(ResultTabs.SelectedIndex == 1);
        _viewModel.AttachFilter(System.Windows.Data.CollectionViewSource.GetDefaultView(_viewModel.Rows));
        if (_viewModel.IsPostUninstallReview)
        {
            var grid = ResultTabs.SelectedIndex == 1 ? RegistryResults : FileResults;
            if (grid.SelectedItem is null && grid.Items.Count > 0)
                grid.SelectedIndex = 0;
        }
        await _viewModel.LoadRecoveryAsync();
        if (IsLoaded && !_viewModel.IsPostUninstallReview && !_recoveryOnly)
            _viewModel.ScanCommand.Execute(null);
    }
}
