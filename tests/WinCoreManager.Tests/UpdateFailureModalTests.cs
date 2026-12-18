using WinCoreManager.Localization;
using WinCoreManager.Models;
using WinCoreManager.Services;
using WinCoreManager.ViewModels;

namespace WinCoreManager.Tests;

public sealed partial class UpdateFailureModalTests
{
    private static UpdatePackageResult Attempt(uint code) => new(
        "Stirling PDF", "StirlingTools.StirlingPDF", "Falha",
        "Authorization: Bearer private-token",
        "C:\\Users\\fixture\\log.txt\nhttps://example.test/?token=private\npassword=private",
        "3.6.0", "3.6.1", unchecked((int)code)) { IsFailure = true };

    [Theory]
    [InlineData("pt-BR", "O WinGet não encontrou um instalador aplicável ao sistema atual.", "Copiar detalhes")]
    [InlineData("en-US", "WinGet found no installer applicable to this system.", "Copy details")]
    [InlineData("es-ES", "WinGet no encontró un instalador aplicable al sistema actual.", "Copiar detalles")]
    public Task Diagnosis_and_copy_use_localized_safe_fields(string language, string reason, string copyLabel) =>
        WpfTestThread.Run(() =>
        {
            LocalizationService.Current.Apply(language);
            string? clipboard = null;
            var model = new UpdateFailureViewModel(Attempt(0x8A150010), value => clipboard = value);
            Assert.Equal(reason, model.Reason);
            Assert.Equal(copyLabel, LocalizationService.Current["UpdatesDiagnostics.CopyDetails"]);
            Assert.Equal(LocalizationService.Current["UpdatesDiagnostics.Advice.NoInstaller"], model.Recommendation);

            model.CopyDetailsCommand.Execute(null);

            Assert.NotNull(clipboard);
            Assert.Contains("Stirling PDF", clipboard);
            Assert.Contains("StirlingTools.StirlingPDF", clipboard);
            Assert.Contains("3.6.0", clipboard);
            Assert.Contains("3.6.1", clipboard);
            Assert.Contains("0x8A150010", clipboard);
            Assert.Contains(reason, clipboard);
            Assert.DoesNotContain("private", clipboard);
            Assert.DoesNotContain("log.txt", clipboard);
            Assert.DoesNotContain("example.test", clipboard);
            Assert.Equal(LocalizationService.Current["UpdatesDiagnostics.DetailsCopied"], model.Feedback);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(0x8A150008u, "Download")]
    [InlineData(0x8A150107u, "Network")]
    [InlineData(0x8A150019u, "Permissions")]
    [InlineData(0x8A150101u, "Running")]
    [InlineData(0x8A150103u, "InUse")]
    [InlineData(0x8A150113u, "Compatibility")]
    [InlineData(0x8A150014u, "Unavailable")]
    [InlineData(0x8A150011u, "Hash")]
    [InlineData(0x8A15002Du, "Security")]
    [InlineData(0x800B0109u, "Security")]
    [InlineData(0x8A15010Au, "Restart")]
    [InlineData(0x8A150006u, "Installer")]
    [InlineData(0x8A15FFFFu, "Unknown")]
    [InlineData(5u, "Unknown")]
    [InlineData(0x8A150064u, "Unknown")]
    public Task Cause_tracks_the_documented_process_result(uint code, string category) => WpfTestThread.Run(() =>
    {
        var model = new UpdateFailureViewModel(Attempt(code));
        Assert.Equal(LocalizationService.Current[$"UpdatesDiagnostics.Reason.{category}"], model.Reason);
        Assert.Equal(LocalizationService.Current[$"UpdatesDiagnostics.Advice.{category}"], model.Recommendation);
        return Task.CompletedTask;
    });

    [Fact]
    public void Installer_code_is_explicit_and_keeps_its_own_namespace()
    {
        var run = new ProcessRunResult
        {
            ExitCode = unchecked((int)0x8A150006),
            Output = ["O instalador falhou com o código de saída: 0x8A150010"],
        };
        var installer = WinGetFailureDiagnostics.InstallerCode(run);
        Assert.Equal(unchecked((int)0x8A150010), installer);
        var model = new UpdateFailureViewModel(Attempt(0x8A150006) with { InstallerCode = installer });
        Assert.Equal(LocalizationService.Current["UpdatesDiagnostics.Reason.Installer"], model.Reason);
        Assert.Equal(2, model.TechnicalCodes.Split(Environment.NewLine).Length);
        Assert.Contains("0x8A150006", model.TechnicalCodes);
        Assert.Contains("0x8A150010", model.TechnicalCodes);
        Assert.Null(WinGetFailureDiagnostics.InstallerCode(new()
        {
            ExitCode = unchecked((int)0x8A150064), Output = run.Output,
        }));
        run.Errors.Add("Installer failed with exit code: 1603");
        Assert.Null(WinGetFailureDiagnostics.InstallerCode(run));
    }

    [Fact]
    public void History_and_attempt_outcomes_preserve_success_cancel_and_inconclusive()
    {
        foreach (var (run, expected) in new[]
        {
            (new ProcessRunResult(), WinGetAttemptStatus.Succeeded),
            (new ProcessRunResult { ExitCode = unchecked((int)0x8A150010) }, WinGetAttemptStatus.Failed),
            (new ProcessRunResult { ExitCode = unchecked((int)0x8A15010C) }, WinGetAttemptStatus.Cancelled),
            (new ProcessRunResult { HasExitCode = false }, WinGetAttemptStatus.Inconclusive),
            (new ProcessRunResult { ExitCode = unchecked((int)0x8A150109) }, WinGetAttemptStatus.Inconclusive),
        })
            Assert.Equal(expected, WinGetAttemptDecision.Evaluate(run, null, "3.6.1", false).Status);

        foreach (var status in new[] { HistoryStatus.Success, HistoryStatus.Failure, HistoryStatus.Cancelled, HistoryStatus.Interrupted })
        {
            var attempt = UpdatesViewModel.FromHistory(new HistoryRecord
            {
                Type = HistoryType.Update, Target = "Stirling PDF", Status = status,
                Details = "StirlingTools.StirlingPDF — origem: winget\nTargetVersion: 3.6.1",
                VersionFrom = "3.6.0", ExitCode = unchecked((int)0x8A150010),
            });
            Assert.Equal(status == HistoryStatus.Failure, attempt.IsFailure);
            Assert.Equal("3.6.1", attempt.TargetVersion);
        }
    }
}
