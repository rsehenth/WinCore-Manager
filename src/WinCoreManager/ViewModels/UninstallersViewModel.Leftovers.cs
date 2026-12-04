using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.Services.Uninstaller;

namespace WinCoreManager.ViewModels;

public sealed record UninstallLogEntry(string Text, bool IsTechnical);

public sealed class PostUninstallResultRow : ObservableObject
{
    private PostUninstallReview _review;
    internal PostUninstallResultRow(PostUninstallReview review)
    {
        _review = review;
        PropertyChangedEventManager.AddHandler(LocalizationService.Current, OnLanguageChanged, nameof(LocalizationService.Culture));
    }
    internal PostUninstallReview Review => _review;
    public string Status => _review.Status;
    public bool CanReview => _review.Items.Count > 0;

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(Status));

    internal void Update(PostUninstallReview review)
    {
        _review = review;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(CanReview));
    }
}

public partial class UninstallersViewModel
{
    public ObservableCollection<PostUninstallResultRow> PostUninstallResults { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CancelButtonText))]
    private bool _isAnalyzingPostUninstall;

    internal Action<PostUninstallReview>? ShowPostUninstallReview { get; set; }

    private async Task<IReadOnlyList<PostUninstallTarget>> CaptureResidueTargetsAsync(
        IReadOnlyList<InstalledProgram> programs, CancellationToken token)
    {
        var inventory = Rows.Select(row => row.Program).ToArray();
        var targets = _residues is IPostUninstallResidues scanner
            ? await scanner.CaptureAsync(programs, token)
            : programs.Select(program => new PostUninstallTarget(program)).ToArray();
        return targets.Select(target => target with { InventoryBeforeUninstall = inventory }).ToArray();
    }

    private async Task AnalyzeCompletedUninstallsAsync(UninstallBatchReport report,
        IReadOnlyList<PostUninstallTarget> targets, CancellationToken token)
    {
        var interrupted = report.Results.Any(result => result.Outcome == UninstallOutcome.Interrupted);
        foreach (var result in report.Results)
        {
            if (result.Program.Kind == ProgramKind.StoreApp ||
                result.Outcome is not (UninstallOutcome.Success or UninstallOutcome.SuccessRebootRequired or UninstallOutcome.Interrupted))
                continue;

            var target = targets.First(entry => ReferenceEquals(entry.Program, result.Program));
            var limitation = result.Outcome == UninstallOutcome.SuccessRebootRequired ||
                result.ExitCode is { } code && WingetExitCodes.RequiresReboot(code) ? "Uninstaller.Residue.Reboot"
                : interrupted ? "Uninstaller.Residue.Observation"
                : token.IsCancellationRequested ? "Uninstaller.Residue.Canceled" : null;
            var review = limitation is not null ? new PostUninstallReview(target, [], limitation)
                : await InspectPostUninstallAsync(target, token);
            PostUninstallResults.Add(new PostUninstallResultRow(review));
            AppendLog(review.Status);
        }
    }

    private async Task<PostUninstallReview> InspectPostUninstallAsync(PostUninstallTarget target, CancellationToken token)
    {
        IsAnalyzingPostUninstall = true;
        CurrentOperation = LocalizationService.Source("Uninstaller.Residue.Analyzing", target.Program.Name);
        try
        {
            return _residues is IPostUninstallResidues scanner
                ? await scanner.ScanAsync(target, _inventory, token)
                : new(target, [], "Uninstaller.Residue.Metadata");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(target, [], "Uninstaller.Residue.Canceled");
        }
        finally { IsAnalyzingPostUninstall = false; }
    }

    private bool CanReviewPostUninstallResidues(PostUninstallResultRow? row) => row?.CanReview == true && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanReviewPostUninstallResidues))]
    private async Task ReviewPostUninstallResiduesAsync(PostUninstallResultRow? row)
    {
        if (!CanReviewPostUninstallResidues(row) || ShowPostUninstallReview is not { } show || row is null) return;
        using var cancellation = new CancellationTokenSource();
        _uninstallCts = cancellation;
        IsUninstalling = true;
        PostUninstallReview current;
        try { current = row.Review.Intersect(await InspectPostUninstallAsync(row.Review.Target, cancellation.Token)); }
        finally
        {
            _uninstallCts = null;
            IsUninstalling = false;
            CurrentOperation = string.Empty;
        }

        if (cancellation.IsCancellationRequested)
        {
            AppendLog(current.Status);
            return;
        }
        if (current.Items.Count == 0)
        {
            current = current with { Limitation = current.Limitation ?? "Uninstaller.Residue.Changed" };
            row.Update(current);
            AppendLog(current.Status);
            return;
        }

        row.Update(current);
        show(current);

        _uninstallCts = cancellation;
        IsUninstalling = true;
        try
        {
            var remaining = await InspectPostUninstallAsync(current.Target, cancellation.Token);
            if (cancellation.IsCancellationRequested) return;
            remaining = current.Intersect(remaining);
            if (remaining.Items.Count == 0)
                remaining = remaining with { Limitation = remaining.Limitation ?? "Uninstaller.Residue.Changed" };
            row.Update(remaining);
        }
        finally
        {
            _uninstallCts = null;
            IsUninstalling = false;
            CurrentOperation = string.Empty;
        }
    }

    internal async Task<PostUninstallReview> RevalidatePostUninstallAsync(PostUninstallTarget target, CancellationToken token) =>
        _residues is IPostUninstallResidues scanner
            ? await scanner.ScanAsync(target, _inventory, token)
            : new(target, [], "Uninstaller.Residue.Metadata");
}
