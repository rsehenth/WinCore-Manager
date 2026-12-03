using System.IO;

namespace WinCoreManager.Tests;

public sealed class FatalErrorDialogTests
{
    [Fact]
    public void A_failure_that_repeats_while_the_error_dialog_is_open_shows_one_dialog_and_closes_the_app()
    {
        var shown = 0;
        var original = App.FatalDialog;
        // DFC-01: the dialog's modal loop re-runs the failed layout pass, which throws into the same handler again.
        // Each nested dialog kept the previous frames on the stack until the process ended with 0xC00000FD.
        App.FatalDialog = _ =>
        {
            if (++shown < 5) Assert.False(App.ShowFatalError("dispatcher", new FileNotFoundException()));
        };
        try
        {
            Assert.True(App.ShowFatalError("dispatcher", new FileNotFoundException()));
        }
        finally { App.FatalDialog = original; }

        Assert.Equal(1, shown);
    }

    [Fact]
    public void A_single_failure_shows_one_dialog_and_keeps_the_app_open()
    {
        var shown = 0;
        var original = App.FatalDialog;
        App.FatalDialog = _ => shown++;
        try
        {
            Assert.False(App.ShowFatalError("dispatcher", new FileNotFoundException()));
            Assert.False(App.ShowFatalError("dispatcher", new FileNotFoundException()));
        }
        finally { App.FatalDialog = original; }

        Assert.Equal(2, shown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_fatal_error_is_recorded_under_the_data_directory_of_the_running_mode(bool portable)
    {
        var root = Path.Combine(Path.GetTempPath(), "wincore-fatal-" + Guid.NewGuid().ToString("N"));
        var executable = Path.Combine(root, "app");
        var local = Path.Combine(root, "local");
        Directory.CreateDirectory(executable);
        if (portable) File.WriteAllText(Path.Combine(executable, "settings.json"), """{"PortableMode":true}""");
        var original = App.FatalDialog;
        string? dialogText = null;
        App.FatalDialog = text => dialogText = text;
        try
        {
            var settings = new WinCoreManager.Services.SettingsService(executable, local);
            // Same derivation as App.StartInterface.
            WinCoreManager.Services.DiagnosticTrace.ConfigureCrashDirectory(Path.Combine(settings.DataDirectory, "Diagnostics"));

            Assert.False(App.ShowFatalError("dispatcher", new FileNotFoundException()));

            var expected = Path.Combine(portable ? Path.Combine(executable, "Data") : local, "Diagnostics", "unhandled-errors.log");
            var log = File.ReadAllText(expected);
            Assert.Contains("source=dispatcher", log, StringComparison.Ordinal);
            Assert.Contains("origin=pathless-default", log, StringComparison.Ordinal);
            Assert.Contains("file=<none>", log, StringComparison.Ordinal);
            Assert.NotNull(dialogText);
        }
        finally
        {
            App.FatalDialog = original;
            WinCoreManager.Services.DiagnosticTrace.ConfigureCrashDirectory(null);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
