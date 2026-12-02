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
}
