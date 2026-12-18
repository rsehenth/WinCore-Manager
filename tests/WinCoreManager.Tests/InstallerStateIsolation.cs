using System.Runtime.CompilerServices;
using WinCoreManager.Services;

namespace WinCoreManager.Tests;

// The suite must not depend on whether Windows Installer happens to be busy on this machine: a real
// installation legitimately holds the update queue, which failed unrelated WinGet tests on CI.
internal static class InstallerStateIsolation
{
    internal static readonly string MutexName = @"Local\WinCoreTests_MSIExecute_" + Guid.NewGuid().ToString("N");

    [ModuleInitializer]
    internal static void Apply() => WinGetNative.InstallerMutexName = MutexName;
}

public sealed partial class DualDistributionTests
{
    [Fact]
    public void Suite_reads_a_private_installer_mutex_and_the_app_default_is_unchanged()
    {
        Assert.Equal(@"Global\_MSIExecute", WinGetNative.WindowsInstallerMutex);
        Assert.Equal(InstallerStateIsolation.MutexName, WinGetNative.InstallerMutexName);
        Assert.False(WinGetNative.WindowsInstallerBusy());
    }
}
